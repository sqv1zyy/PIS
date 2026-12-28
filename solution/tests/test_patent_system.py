from __future__ import annotations

import sys
import tempfile
import unittest
from datetime import date, datetime, timedelta, timezone
from pathlib import Path

ROOT_DIR = Path(__file__).resolve().parents[2]
if str(ROOT_DIR) not in sys.path:
    sys.path.insert(0, str(ROOT_DIR))

from solution.application.services import RegisterProfileCommand
from solution.domain.entities import (
    InitiateNdflPaymentCommand,
    NewDocument,
    ReportTypoCommand,
    SubmitApplicationCommand,
    SubmitRevisionCommand,
)
from solution.domain.enums import ApplicationStatus, DocumentType, PaymentStatus, TypoRequestStatus
from solution.infrastructure.migrations import run_migrations
from solution.web.server import PatentAppContext


def _make_full_documents() -> list[NewDocument]:
    return [
        NewDocument(DocumentType.PASSPORT_TRANSLATION, "passport_trans.pdf", b"%PDF-1.4 passport translation"),
        NewDocument(DocumentType.MIGRATION_CARD, "migration_card.pdf", b"%PDF-1.4 migration card"),
        NewDocument(DocumentType.MEDICAL_CERTIFICATE, "medical.pdf", b"%PDF-1.4 medical certificate"),
        NewDocument(DocumentType.LANGUAGE_CERTIFICATE, "language.pdf", b"%PDF-1.4 language certificate"),
        NewDocument(DocumentType.NDFL_RECEIPT, "ndfl_receipt.pdf", b"%PDF-1.4 ndfl receipt"),
    ]


class PatentSystemWorkflowTests(unittest.TestCase):
    def setUp(self) -> None:
        self.tmp = tempfile.TemporaryDirectory()
        self.db_path = Path(self.tmp.name) / "test_patentator.db"
        run_migrations(self.db_path)
        self.ctx = PatentAppContext(self.db_path)

    def tearDown(self) -> None:
        self.ctx.repo.close()
        self.tmp.cleanup()

    def _register_applicant(
        self,
        phone: str = "+79991112233",
        citizenship: str = "Узбекистан",
        is_hqs: bool = False,
        is_hqs_family: bool = False,
        is_resettlement: bool = False,
        is_resettlement_family: bool = False,
        days_ago: int = 10,
        stay_address: str = "г. Тюмень, ул. Ленина, д. 1",
    ) -> str:
        sms = self.ctx.auth_controller.request_sms_code(phone)
        self.assertTrue(sms.is_success)
        res = self.ctx.auth_controller.register(
            RegisterProfileCommand(
                phone=phone,
                sms_code="123456",
                full_name="Рахимов Алишер Закирович",
                birth_date=date(1995, 5, 10),
                citizenship=citizenship,
                passport_series="FA",
                passport_number="1234567",
                is_hqs=is_hqs,
                is_hqs_family=is_hqs_family,
                is_resettlement=is_resettlement,
                is_resettlement_family=is_resettlement_family,
                entry_date=date.today() - timedelta(days=days_ago),
                stay_address=stay_address,
            )
        )
        self.assertTrue(res.is_success, res.error_message)
        latest_sms = self.ctx.repo.get_latest_sms_for_phone(phone)
        self.assertIsNotNone(latest_sms)
        self.assertEqual(latest_sms.user_id, res.user_id)
        self.assertIsNotNone(latest_sms.confirmed_at)
        return res.session_token

    def _login_officer(self, phone: str = "+79001110001") -> str:
        res = self.ctx.auth_controller.login(phone, "123456")
        self.assertTrue(res.is_success, res.error_message)
        return res.session_token

    def _pay_ndfl(self, app_token: str, paid_months_count: int = 1) -> int:
        init_res = self.ctx.application_form.initiate_ndfl_payment(
            app_token,
            InitiateNdflPaymentCommand(paid_months_count=paid_months_count, amount=1.0),
        )
        self.assertTrue(init_res.is_success, init_res.error_message)
        self.assertTrue(self.ctx.gateway.complete_session(init_res.external_tx_id, approved=True))
        conf_res = self.ctx.application_form.confirm_ndfl_payment(app_token, init_res.payment_id)
        self.assertTrue(conf_res.is_success, conf_res.error_message)
        self.assertEqual(conf_res.payment_status, PaymentStatus.CONFIRMED.value)
        stored = self.ctx.repo.find_payment_by_id(init_res.payment_id, include_receipt_content=True)
        self.assertIsNotNone(stored)
        self.assertEqual(stored.amount, 6500.0 * paid_months_count)
        self.assertTrue(len(stored.receipt_content) > 0)
        self.assertIsNotNone(self.ctx.repo.find_payment_by_receipt_number(stored.receipt_number))
        self.assertIsNotNone(self.ctx.repo.find_payment_by_external_tx_id(stored.external_tx_id))
        return init_res.payment_id

    def test_full_cycle_with_revision_pickup_and_typo(self) -> None:
        entry_dt = date.today() - timedelta(days=10)
        app_token = self._register_applicant(days_ago=10)
        off_token = self._login_officer("+79001110001")
        other_off_token = self._login_officer("+79001110002")

        payment_id = self._pay_ndfl(app_token)

        div1 = self.ctx.repo.find_division_by_id(1)
        self.assertIsNotNone(div1)
        self.assertFalse(div1.serves_address("Москва, Центральный район"))
        self.assertTrue(div1.serves_address("г. Тюмень, Центральный район, ул. Ленина, д. 1"))

        bad_div = self.ctx.application_form.submit_application(
            app_token,
            SubmitApplicationCommand(
                payment_id=payment_id,
                division_id=1,
                entry_date=entry_dt,
                stay_address="г. Екатеринбург, ул. Мира, д. 5",
                passport_series="FA",
                passport_number="1234567",
                documents=_make_full_documents(),
            ),
        )
        self.assertFalse(bad_div.is_success)

        sub_res = self.ctx.application_form.submit_application(
            app_token,
            SubmitApplicationCommand(
                payment_id=payment_id,
                division_id=1,
                entry_date=entry_dt,
                stay_address="г. Тюмень, ул. Ленина, д. 1",
                passport_series="FA",
                passport_number="1234567",
                documents=_make_full_documents(),
            ),
        )
        self.assertTrue(sub_res.is_success, sub_res.error_message)
        self.assertFalse(sub_res.is_overdue)
        app_id = sub_res.application_id

        self.assertEqual(len(self.ctx.officer_controller.list_pending_applications(off_token)), 1)
        self.assertEqual(len(self.ctx.officer_controller.list_pending_applications(other_off_token)), 0)

        reconfirm = self.ctx.application_form.confirm_ndfl_payment(app_token, payment_id)
        self.assertTrue(reconfirm.is_success)
        bound_payment = self.ctx.repo.find_payment_by_id(payment_id)
        self.assertEqual(bound_payment.active_application_id, app_id)

        self.assertTrue(self.ctx.officer_controller.start_review(off_token, app_id).is_success)
        self.assertFalse(self.ctx.officer_controller.approve_application(other_off_token, app_id).is_success)
        self.assertFalse(self.ctx.officer_controller.reject_application(other_off_token, app_id, "Чужая заявка").is_success)
        docs = self.ctx.repo.get_documents_by_app_id(app_id)
        ver_res = self.ctx.officer_controller.set_document_verification(off_token, docs[0].id, True)
        self.assertTrue(ver_res.is_success)
        self.assertTrue(self.ctx.repo.get_document_by_id(docs[0].id).is_verified)

        rev_req = self.ctx.officer_controller.request_revision(
            off_token, app_id, "Приложите обновленную медсправку и перевод"
        )
        self.assertTrue(rev_req.is_success)

        open_rev = self.ctx.application_form.load_revision_request(app_token, app_id)
        self.assertIsNotNone(open_rev)

        wrong_rev = self.ctx.application_form.submit_revision(
            app_token,
            SubmitRevisionCommand(
                application_id=app_id,
                revision_request_id=open_rev.id + 999,
                updated_division_id=1,
                updated_entry_date=entry_dt,
                updated_stay_address="г. Тюмень, ул. Республики, д. 25",
                updated_passport_series="FA",
                updated_passport_number="7654321",
            ),
        )
        self.assertFalse(wrong_rev.is_success)

        resub = self.ctx.application_form.submit_revision(
            app_token,
            SubmitRevisionCommand(
                application_id=app_id,
                revision_request_id=open_rev.id,
                updated_division_id=2,
                updated_entry_date=entry_dt,
                updated_stay_address="г. Тобольск, ул. Мира, д. 5",
                updated_passport_series="FA",
                updated_passport_number="7654321",
                applicant_comment="Исправил документы и адрес",
                new_documents=[
                    NewDocument(DocumentType.PASSPORT_TRANSLATION, "passport_hd.pdf", b"%PDF-1.4 hd"),
                    NewDocument(DocumentType.MEDICAL_CERTIFICATE, "med_new.pdf", b"%PDF-1.4 med"),
                ],
            ),
        )
        self.assertTrue(resub.is_success, resub.error_message)
        updated_app = self.ctx.repo.get_by_id(app_id)
        self.assertEqual(updated_app.current_status, ApplicationStatus.SUBMITTED)
        self.assertIsNone(updated_app.officer_id)
        self.assertEqual(len(self.ctx.repo.get_documents_by_app_id(app_id)), 7)

        self.assertTrue(self.ctx.officer_controller.start_review(other_off_token, app_id).is_success)
        approve_res = self.ctx.officer_controller.approve_application(other_off_token, app_id)
        self.assertTrue(approve_res.is_success, approve_res.message)
        patent_id = approve_res.patent_id
        self.assertIsNotNone(patent_id)

        unverified_pickup = self.ctx.officer_controller.record_patent_pickup(other_off_token, patent_id, False, True)
        self.assertFalse(unverified_pickup.is_success)

        pickup_res = self.ctx.officer_controller.record_patent_pickup(other_off_token, patent_id, True, False)
        self.assertTrue(pickup_res.is_success, pickup_res.message)

        repeat_pickup = self.ctx.officer_controller.record_patent_pickup(other_off_token, patent_id, True, True)
        self.assertFalse(repeat_pickup.is_success)

        typo_res = self.ctx.patent_controller.report_typo(
            app_token,
            ReportTypoCommand(
                patent_id=patent_id,
                field_name="full_name",
                expected_value="Рахимов Алишер Закирович (испр.)",
                typo_description="Уточнение написания",
            ),
        )
        self.assertTrue(typo_res.is_success)
        self.assertEqual(len(self.ctx.officer_controller.list_division_typos(other_off_token)), 1)

        resolve_res = self.ctx.officer_controller.resolve_typo_request(
            other_off_token, typo_res.typo_id, True, "Исправлено"
        )
        self.assertTrue(resolve_res.is_success)
        self.assertEqual(len(self.ctx.officer_controller.list_division_typos(other_off_token)), 0)

        resolve_again = self.ctx.officer_controller.resolve_typo_request(
            other_off_token, typo_res.typo_id, False, "Повторно"
        )
        self.assertFalse(resolve_again.is_success)
        self.assertEqual(self.ctx.repo.get_patent_by_id(patent_id).full_name, "Рахимов Алишер Закирович (испр.)")
        self.assertEqual(self.ctx.repo.get_typo_by_id(typo_res.typo_id).status, TypoRequestStatus.APPROVED)

    def test_payment_reuse_after_reject_and_overdue_flag(self) -> None:
        app_token = self._register_applicant(phone="+79990001122", days_ago=40)
        off_token = self._login_officer("+79001110001")
        entry_dt = date.today() - timedelta(days=40)
        payment_id = self._pay_ndfl(app_token)

        sub1 = self.ctx.application_form.submit_application(
            app_token,
            SubmitApplicationCommand(
                payment_id=payment_id,
                division_id=1,
                entry_date=entry_dt,
                stay_address="г. Тюмень, ул. Республики, д. 1",
                passport_series="AA",
                passport_number="111",
                documents=_make_full_documents(),
            ),
        )
        self.assertTrue(sub1.is_success)
        self.assertTrue(sub1.is_overdue)

        self.assertTrue(self.ctx.officer_controller.start_review(off_token, sub1.application_id).is_success)
        self.assertTrue(self.ctx.officer_controller.reject_application(off_token, sub1.application_id, "Брак скана").is_success)

        sub2 = self.ctx.application_form.submit_application(
            app_token,
            SubmitApplicationCommand(
                payment_id=payment_id,
                division_id=1,
                entry_date=entry_dt,
                stay_address="г. Тюмень, ул. Республики, д. 1",
                passport_series="AA",
                passport_number="111",
                documents=_make_full_documents(),
            ),
        )
        self.assertTrue(sub2.is_success, sub2.error_message)

    def test_eligibility_exclusions(self) -> None:
        t1 = self._register_applicant(phone="+79995556601", is_hqs=True)
        t2 = self._register_applicant(phone="+79995556602", is_hqs_family=True)
        t3 = self._register_applicant(phone="+79995556603", is_resettlement=True)
        t4 = self._register_applicant(phone="+79995556604", is_resettlement_family=True)
        for token in (t1, t2, t3, t4):
            res = self.ctx.application_form.initiate_ndfl_payment(
                token, InitiateNdflPaymentCommand(paid_months_count=1)
            )
            self.assertFalse(res.is_success)

    def test_optimistic_status_lock_and_strict_bool(self) -> None:
        from solution.web.server import _require_bool
        with self.assertRaises(ValueError):
            _require_bool({"is_approved": "false"}, "is_approved")
        with self.assertRaises(ValueError):
            _require_bool({}, "is_approved")
        self.assertFalse(_require_bool({"is_approved": False}, "is_approved"))
        self.assertTrue(_require_bool({"is_approved": True}, "is_approved"))

        app_token = self._register_applicant(phone="+79994443322")
        off_token = self._login_officer("+79001110001")
        entry_dt = date.today() - timedelta(days=10)
        payment_id = self._pay_ndfl(app_token)
        sub = self.ctx.application_form.submit_application(
            app_token,
            SubmitApplicationCommand(
                payment_id=payment_id,
                division_id=1,
                entry_date=entry_dt,
                stay_address="г. Тюмень, ул. Республики, д. 1",
                passport_series="FA",
                passport_number="1234567",
                documents=_make_full_documents(),
            ),
        )
        self.assertTrue(sub.is_success)
        app_id = sub.application_id
        self.assertTrue(self.ctx.officer_controller.start_review(off_token, app_id).is_success)

        officer = self.ctx.repo.find_user_by_phone("+79001110001")
        stale_app = self.ctx.repo.get_by_id(app_id)
        self.assertTrue(self.ctx.officer_controller.reject_application(off_token, app_id, "Отказ").is_success)
        stale_bundle = stale_app.request_revision(officer.id, "Устаревшее", datetime.now(timezone.utc))
        save_res = self.ctx.repo.save_bundle(stale_bundle)
        self.assertFalse(save_res.is_success)


if __name__ == "__main__":
    unittest.main()
