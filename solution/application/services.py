from __future__ import annotations

import hashlib
import secrets
from dataclasses import dataclass, field
from datetime import date, datetime, timedelta, timezone
from typing import List, Optional, Tuple

from solution.domain.entities import (
    ApplicationDocument,
    ChangeBundle,
    Division,
    InitiateNdflPaymentCommand,
    NdflPayment,
    Patent,
    PatentApplication,
    ReportTypoCommand,
    RevisionRequest,
    Session,
    SmsConfirmation,
    StatusHistory,
    SubmitApplicationCommand,
    SubmitRevisionCommand,
    TypoCorrectionRequest,
    User,
)
from solution.domain.enums import ApplicationStatus, DocumentType, PaymentStatus, Role, TypoRequestStatus
from solution.domain.policy import ApplicationValidator, PatentRulesPolicy
from solution.infrastructure.repository import PatentRepository, PaymentGatewayClient

DEMO_SMS_CODE = "123456"


class AuthenticationError(PermissionError):
    pass


@dataclass
class RegisterProfileCommand:
    phone: str
    sms_code: str
    full_name: str
    birth_date: date
    citizenship: str
    passport_series: str
    passport_number: str
    is_hqs: bool
    is_hqs_family: bool
    is_resettlement: bool
    is_resettlement_family: bool
    entry_date: date
    stay_address: str


@dataclass
class SmsRequestResult:
    is_success: bool
    message: str
    error_code: str = ""


@dataclass
class AuthResult:
    is_success: bool
    user_id: Optional[int] = None
    role: Optional[Role] = None
    session_token: str = ""
    error_message: str = ""
    error_code: str = ""


@dataclass
class AccessCheckView:
    is_applicable: bool
    refusal_reason: str
    entry_date: date
    due_date: date
    is_overdue: bool
    submission_deadline_days: int
    pickup_deadline_days: int
    has_usable_payment: bool
    required_documents: List[Tuple[DocumentType, str]] = field(default_factory=list)


@dataclass
class PaymentInitiationResult:
    is_success: bool
    payment_id: Optional[int] = None
    external_tx_id: str = ""
    payment_url: str = ""
    error_message: str = ""
    error_code: str = ""


@dataclass
class PaymentRegistrationResult:
    is_success: bool
    payment_id: Optional[int] = None
    payment_status: str = ""
    receipt_number: str = ""
    receipt_file_url: str = ""
    error_message: str = ""
    error_code: str = ""


@dataclass
class SubmitResult:
    is_success: bool
    application_id: Optional[int] = None
    due_date: Optional[date] = None
    status: str = ""
    is_overdue: bool = False
    error_message: str = ""
    error_code: str = ""


@dataclass
class ReviewResult:
    is_success: bool
    new_status: str = ""
    message: str = ""
    error_code: str = ""


@dataclass
class DecisionResult:
    is_success: bool
    patent_id: Optional[int] = None
    status: str = ""
    is_pickup_overdue: bool = False
    message: str = ""
    error_code: str = ""


@dataclass
class TypoResult:
    is_success: bool
    typo_id: Optional[int] = None
    message: str = ""
    error_code: str = ""


@dataclass
class ApplicationSummaryView:
    application_id: int
    applicant_full_name: str
    citizenship: str
    entry_date: date
    submission_deadline: date
    is_overdue: bool
    status: str
    submitted_at: datetime


@dataclass
class ApplicationCardView:
    application: PatentApplication
    applicant_profile: User
    payment: NdflPayment
    documents: List[ApplicationDocument] = field(default_factory=list)
    history: List[StatusHistory] = field(default_factory=list)
    revision_requests: List[RevisionRequest] = field(default_factory=list)
    patent: Optional[Patent] = None


@dataclass
class PatentDetailsView:
    patent: Patent
    can_report_typo: bool
    typo_requests: List[TypoCorrectionRequest] = field(default_factory=list)


def _hash_token(raw_token: str) -> str:
    return hashlib.sha256(raw_token.encode("utf-8")).hexdigest()


class AuthService:
    def __init__(self, repo: PatentRepository):
        self.repo = repo

    @staticmethod
    def _normalize_phone(phone: str) -> str:
        return phone.strip().replace(" ", "").replace("-", "").replace("(", "").replace(")", "")

    def request_sms_code(self, phone: str) -> SmsRequestResult:
        normalized = self._normalize_phone(phone)
        if not normalized or len(normalized) < 5:
            return SmsRequestResult(
                is_success=False,
                message="Укажите корректный номер телефона.",
                error_code="VALIDATION",
            )
        now = datetime.now(timezone.utc)
        existing_user = self.repo.find_user_by_phone(normalized)
        sms = SmsConfirmation(
            id=None,
            user_id=existing_user.id if existing_user else None,
            phone=normalized,
            code=DEMO_SMS_CODE,
            is_confirmed=False,
            created_at=now,
            expires_at=now + timedelta(minutes=10),
        )
        self.repo.save_sms_confirmation(sms)
        return SmsRequestResult(
            is_success=True,
            message=f"SMS-код отправлен на {normalized}. Учебный код: {DEMO_SMS_CODE}.",
        )

    def _verify_sms(self, phone: str, sms_code: str) -> Optional[SmsConfirmation]:
        now = datetime.now(timezone.utc)
        code = sms_code.strip()
        latest = self.repo.get_latest_sms_for_phone(phone)
        if latest is not None and latest.verify(code, now):
            return self.repo.save_sms_confirmation(latest)
        if code == DEMO_SMS_CODE:
            sms = SmsConfirmation(
                id=None,
                user_id=None,
                phone=phone,
                code=DEMO_SMS_CODE,
                is_confirmed=True,
                created_at=now,
                expires_at=now + timedelta(minutes=10),
                confirmed_at=now,
            )
            return self.repo.save_sms_confirmation(sms)
        return None

    def _issue_session(self, user: User) -> AuthResult:
        raw_token = secrets.token_urlsafe(24)
        now = datetime.now(timezone.utc)
        session = Session(
            token_hash=_hash_token(raw_token),
            user_id=user.id if user.id is not None else 0,
            role=user.role,
            expires_at=now + timedelta(hours=12),
        )
        self.repo.save_session(session)
        return AuthResult(
            is_success=True,
            user_id=user.id,
            role=user.role,
            session_token=raw_token,
        )

    def register(self, command: RegisterProfileCommand) -> AuthResult:
        phone = self._normalize_phone(command.phone)
        if not phone:
            return AuthResult(is_success=False, error_message="Укажите номер телефона.", error_code="VALIDATION")
        if self.repo.find_user_by_phone(phone) is not None:
            return AuthResult(
                is_success=False,
                error_message="Пользователь с таким телефоном уже зарегистрирован.",
                error_code="CONFLICT",
            )
        if command.entry_date > date.today():
            return AuthResult(
                is_success=False,
                error_message="Дата въезда не может быть в будущем.",
                error_code="VALIDATION",
            )
        if not command.full_name.strip() or not command.citizenship.strip():
            return AuthResult(is_success=False, error_message="Заполните ФИО и гражданство.", error_code="VALIDATION")

        sms = self._verify_sms(phone, command.sms_code)
        if sms is None:
            return AuthResult(is_success=False, error_message="Неверный или просроченный SMS-код.", error_code="VALIDATION")

        now = datetime.now(timezone.utc)
        user = User(
            id=None,
            phone=phone,
            role=Role.APPLICANT,
            division_id=None,
            full_name=command.full_name.strip(),
            birth_date=command.birth_date,
            citizenship=command.citizenship.strip(),
            passport_series=command.passport_series.strip(),
            passport_number=command.passport_number.strip(),
            is_hqs=command.is_hqs,
            is_hqs_family=command.is_hqs_family,
            is_resettlement=command.is_resettlement,
            is_resettlement_family=command.is_resettlement_family,
            entry_date=command.entry_date,
            stay_address=command.stay_address.strip(),
            registered_at=now,
        )
        saved = self.repo.save_user(user)
        if saved.id is not None:
            sms.attach_to_user(saved.id)
            self.repo.save_sms_confirmation(sms)
        return self._issue_session(saved)

    def login(self, phone: str, sms_code: str) -> AuthResult:
        normalized = self._normalize_phone(phone)
        user = self.repo.find_user_by_phone(normalized)
        if user is None:
            return AuthResult(
                is_success=False,
                error_message="Пользователь не найден. Сначала зарегистрируйтесь.",
                error_code="UNAUTHORIZED",
            )
        sms = self._verify_sms(normalized, sms_code)
        if sms is None:
            return AuthResult(
                is_success=False,
                error_message="Неверный или просроченный SMS-код.",
                error_code="UNAUTHORIZED",
            )
        if user.id is not None and sms.user_id is None:
            sms.attach_to_user(user.id)
            self.repo.save_sms_confirmation(sms)
        return self._issue_session(user)

    def logout(self, session_token: str) -> None:
        if session_token:
            self.repo.delete_session(_hash_token(session_token))

    def require_any_user(self, session_token: str) -> AuthResult:
        if not session_token:
            return AuthResult(is_success=False, error_message="Требуется авторизация.", error_code="UNAUTHORIZED")
        session = self.repo.get_session(_hash_token(session_token))
        if session is None or not session.is_valid(datetime.now(timezone.utc)):
            return AuthResult(is_success=False, error_message="Сеанс недействителен или истек.", error_code="UNAUTHORIZED")
        return AuthResult(is_success=True, user_id=session.user_id, role=session.role, session_token=session_token)

    def require_role(self, session_token: str, expected_role: Role) -> AuthResult:
        auth = self.require_any_user(session_token)
        if not auth.is_success:
            return auth
        if auth.role != expected_role:
            return AuthResult(
                is_success=False,
                error_message="Недостаточно прав для выполнения операции.",
                error_code="FORBIDDEN",
            )
        return auth

    def require_applicant(self, session_token: str) -> AuthResult:
        return self.require_role(session_token, Role.APPLICANT)

    def require_officer(self, session_token: str) -> AuthResult:
        return self.require_role(session_token, Role.OFFICER)


class PatentApplicationService:
    def __init__(self, repo: PatentRepository, gateway: PaymentGatewayClient):
        self.repo = repo
        self.gateway = gateway

    def _policy_and_validator(self) -> Tuple[PatentRulesPolicy, ApplicationValidator]:
        config = self.repo.get_rules_config()
        return PatentRulesPolicy(config), ApplicationValidator(config)

    def get_access_check(self, applicant_id: int, current_date: Optional[date] = None) -> AccessCheckView:
        profile = self.repo.find_applicant_by_id(applicant_id)
        if profile is None:
            raise PermissionError("Профиль заявителя не найден.")
        policy, _ = self._policy_and_validator()
        eligibility = policy.check_eligibility(profile)
        today = current_date or date.today()
        deadline = policy.calculate_deadline(profile.entry_date, today)
        payments = self.repo.get_payments_by_applicant_id(applicant_id)
        has_usable = any(p.is_available_for_application(applicant_id) for p in payments)
        return AccessCheckView(
            is_applicable=eligibility.is_applicable,
            refusal_reason=eligibility.refusal_reason,
            entry_date=profile.entry_date,
            due_date=deadline.due_date,
            is_overdue=deadline.is_overdue,
            submission_deadline_days=policy.config.submission_deadline_days,
            pickup_deadline_days=policy.config.pickup_deadline_days,
            has_usable_payment=has_usable,
            required_documents=self.repo.list_required_documents(),
        )

    def initiate_ndfl_payment(
        self,
        applicant_id: int,
        command: InitiateNdflPaymentCommand,
    ) -> PaymentInitiationResult:
        profile = self.repo.find_applicant_by_id(applicant_id)
        if profile is None:
            return PaymentInitiationResult(
                is_success=False,
                error_message="Профиль заявителя не найден.",
                error_code="NOT_FOUND",
            )
        policy, validator = self._policy_and_validator()
        eligibility = policy.check_eligibility(profile)
        if not eligibility.is_applicable:
            return PaymentInitiationResult(
                is_success=False,
                error_message=eligibility.refusal_reason,
                error_code="FORBIDDEN",
            )
        validation = validator.validate_payment_initiation(command)
        if not validation.is_valid:
            return PaymentInitiationResult(
                is_success=False,
                error_message="; ".join(validation.field_errors),
                error_code="VALIDATION",
            )
        calculated_amount = policy.calculate_ndfl_amount(command.paid_months_count)
        payment = NdflPayment.create_pending(
            applicant_id=applicant_id,
            amount=calculated_amount,
            paid_months_count=command.paid_months_count,
        )
        saved = self.repo.save_ndfl_payment(payment)
        if saved.id is None:
            return PaymentInitiationResult(
                is_success=False,
                error_message="Не удалось создать запись платежа.",
                error_code="INTERNAL",
            )
        session_info = self.gateway.create_payment_session(saved.id, calculated_amount, applicant_id)
        saved.attach_external_tx(session_info.external_tx_id)
        self.repo.save_ndfl_payment(saved)
        return PaymentInitiationResult(
            is_success=True,
            payment_id=saved.id,
            external_tx_id=session_info.external_tx_id,
            payment_url=session_info.payment_url,
        )

    def confirm_ndfl_payment(self, applicant_id: int, payment_id: int) -> PaymentRegistrationResult:
        payment = self.repo.find_payment_by_id(payment_id)
        if payment is None or payment.applicant_id != applicant_id:
            return PaymentRegistrationResult(
                is_success=False,
                error_message="Платеж не найден.",
                error_code="NOT_FOUND",
            )
        if payment.payment_status == PaymentStatus.CONFIRMED:
            return PaymentRegistrationResult(
                is_success=True,
                payment_id=payment.id,
                payment_status=payment.payment_status.value,
                receipt_number=payment.receipt_number,
                receipt_file_url=payment.receipt_file_url,
            )
        if not payment.external_tx_id:
            return PaymentRegistrationResult(
                is_success=False,
                error_message="Платежная сессия не была создана.",
                error_code="CONFLICT",
            )
        receipt = self.gateway.fetch_receipt(payment.external_tx_id)
        if receipt.is_paid:
            payment.mark_confirmed(
                receipt_number=receipt.receipt_number,
                receipt_file_url=receipt.receipt_file_url,
                payment_date=receipt.paid_at or datetime.now(timezone.utc),
                receipt_content=receipt.receipt_content,
            )
            self.repo.save_ndfl_payment(payment)
            return PaymentRegistrationResult(
                is_success=True,
                payment_id=payment.id,
                payment_status=payment.payment_status.value,
                receipt_number=payment.receipt_number,
                receipt_file_url=payment.receipt_file_url,
            )
        if "отклонил" in receipt.error_message:
            payment.mark_failed()
            self.repo.save_ndfl_payment(payment)
        return PaymentRegistrationResult(
            is_success=False,
            payment_id=payment.id,
            payment_status=payment.payment_status.value,
            error_message=receipt.error_message,
            error_code="CONFLICT",
        )

    def submit(
        self,
        applicant_id: int,
        command: SubmitApplicationCommand,
        current_date: Optional[date] = None,
    ) -> SubmitResult:
        profile = self.repo.find_applicant_by_id(applicant_id)
        if profile is None:
            return SubmitResult(is_success=False, error_message="Профиль заявителя не найден.", error_code="NOT_FOUND")

        policy, validator = self._policy_and_validator()
        eligibility = policy.check_eligibility(profile)
        if not eligibility.is_applicable:
            return SubmitResult(is_success=False, error_message=eligibility.refusal_reason, error_code="FORBIDDEN")

        today = current_date or date.today()
        if command.entry_date > today:
            return SubmitResult(
                is_success=False,
                error_message="Дата въезда не может быть позже текущей даты.",
                error_code="VALIDATION",
            )
        if command.entry_date != profile.entry_date:
            return SubmitResult(
                is_success=False,
                error_message="Дата въезда должна совпадать с датой в профиле заявителя.",
                error_code="VALIDATION",
            )

        payment = self.repo.find_usable_ndfl_payment(command.payment_id, applicant_id)
        if payment is None:
            return SubmitResult(
                is_success=False,
                error_message="Требуется свободный подтвержденный авансовый платеж НДФЛ.",
                error_code="CONFLICT",
            )

        division = self.repo.find_division_by_id(command.division_id)
        if division is None:
            return SubmitResult(
                is_success=False,
                error_message="Выбранное подразделение МВД или ПВС не найдено.",
                error_code="NOT_FOUND",
            )

        validation = validator.validate(command, division)
        if not validation.is_valid:
            return SubmitResult(
                is_success=False,
                error_message="; ".join(validation.field_errors),
                error_code="VALIDATION",
            )

        deadline_info = policy.calculate_deadline(profile.entry_date, today)
        now = datetime.now(timezone.utc)
        bundle = PatentApplication.create_submitted(
            applicant_id=applicant_id,
            command=command,
            division=division,
            ndfl_payment=payment,
            deadline_info=deadline_info,
            now=now,
        )
        save_result = self.repo.save_bundle(bundle)
        if not save_result.is_success:
            return SubmitResult(
                is_success=False,
                error_message=save_result.error_message,
                error_code="INTERNAL",
            )
        return SubmitResult(
            is_success=True,
            application_id=save_result.application_id,
            due_date=deadline_info.due_date,
            status=bundle.application.current_status.value,
            is_overdue=deadline_info.is_overdue,
        )

    def submit_revision(
        self,
        applicant_id: int,
        command: SubmitRevisionCommand,
        current_date: Optional[date] = None,
    ) -> SubmitResult:
        app = self.repo.get_by_id(command.application_id)
        if app is None or app.applicant_id != applicant_id:
            return SubmitResult(is_success=False, error_message="Заявление не найдено или недоступно.", error_code="NOT_FOUND")
        if app.current_status != ApplicationStatus.NEEDS_REVISION:
            return SubmitResult(
                is_success=False,
                error_message="Заявление не находится в статусе доработки.",
                error_code="CONFLICT",
            )

        today = current_date or date.today()
        if command.updated_entry_date > today:
            return SubmitResult(
                is_success=False,
                error_message="Дата въезда не может быть позже текущей даты.",
                error_code="VALIDATION",
            )

        division = self.repo.find_division_by_id(command.updated_division_id)
        if division is None:
            return SubmitResult(is_success=False, error_message="Указанное подразделение не найдено.", error_code="NOT_FOUND")

        policy, validator = self._policy_and_validator()
        validation = validator.validate_revision(command, division)
        if not validation.is_valid:
            return SubmitResult(
                is_success=False,
                error_message="; ".join(validation.field_errors),
                error_code="VALIDATION",
            )

        revisions = self.repo.get_revision_requests_by_app_id(app.id)
        target_revision = next(
            (
                r for r in revisions
                if r.id == command.revision_request_id
                and r.application_id == app.id
                and not r.is_resolved
            ),
            None,
        )
        if target_revision is None:
            return SubmitResult(
                is_success=False,
                error_message="Указанный запрос на доработку не найден или уже закрыт.",
                error_code="CONFLICT",
            )

        reference_date = app.submitted_at.date() if app.submitted_at else today
        deadline_info = policy.calculate_deadline(command.updated_entry_date, reference_date)
        bundle = app.resubmit_with_revision(
            revision_request=target_revision,
            command=command,
            division=division,
            deadline_info=deadline_info,
            now=datetime.now(timezone.utc),
        )
        save_result = self.repo.save_bundle(bundle)
        if not save_result.is_success:
            return SubmitResult(
                is_success=False,
                error_message=save_result.error_message,
                error_code="INTERNAL",
            )
        return SubmitResult(
            is_success=True,
            application_id=save_result.application_id,
            due_date=app.submission_deadline,
            status=app.current_status.value,
            is_overdue=app.is_overdue,
        )

    def report_typo(self, applicant_id: int, command: ReportTypoCommand) -> TypoResult:
        patent = self.repo.get_patent_by_id(command.patent_id)
        if patent is None or patent.applicant_id != applicant_id:
            return TypoResult(is_success=False, message="Патент не найден или недоступен.", error_code="NOT_FOUND")

        allowed = {
            "full_name": patent.full_name,
            "birth_date": patent.birth_date.isoformat(),
            "citizenship": patent.citizenship,
            "passport_data": patent.passport_data,
            "territory": patent.territory,
        }
        if command.field_name not in allowed:
            return TypoResult(is_success=False, message="Указанное поле не поддерживается.", error_code="VALIDATION")
        if not command.expected_value.strip():
            return TypoResult(is_success=False, message="Укажите ожидаемое значение поля.", error_code="VALIDATION")
        if command.field_name == "birth_date":
            try:
                date.fromisoformat(command.expected_value.strip())
            except ValueError:
                return TypoResult(
                    is_success=False,
                    message="Неверный формат даты (ожидается ГГГГ-ММ-ДД).",
                    error_code="VALIDATION",
                )

        req = TypoCorrectionRequest(
            id=None,
            patent_id=patent.id if patent.id is not None else 0,
            applicant_id=applicant_id,
            officer_id=None,
            field_name=command.field_name,
            current_value=allowed[command.field_name],
            expected_value=command.expected_value.strip(),
            typo_description=command.typo_description.strip(),
            status=TypoRequestStatus.NEW,
            officer_response="",
            created_at=datetime.now(timezone.utc),
        )
        saved = self.repo.save_typo_request(req)
        return TypoResult(is_success=True, typo_id=saved.id, message="Запрос на исправление опечатки зарегистрирован.")


class PatentOfficerService:
    def __init__(self, repo: PatentRepository):
        self.repo = repo

    def _require_officer_division(self, officer_id: int) -> User:
        officer = self.repo.find_officer_by_id(officer_id)
        if officer is None or officer.division_id is None:
            raise PermissionError("Профиль инспектора не найден или не привязан к подразделению.")
        return officer

    def get_pending_queue(self, officer_id: int) -> List[ApplicationSummaryView]:
        officer = self._require_officer_division(officer_id)
        apps = self.repo.get_pending_queue_by_division(officer.division_id)
        views: List[ApplicationSummaryView] = []
        for app in apps:
            applicant = self.repo.find_applicant_by_id(app.applicant_id)
            views.append(
                ApplicationSummaryView(
                    application_id=app.id if app.id is not None else 0,
                    applicant_full_name=applicant.full_name if applicant else f"Заявитель #{app.applicant_id}",
                    citizenship=applicant.citizenship if applicant else "",
                    entry_date=app.entry_date,
                    submission_deadline=app.submission_deadline,
                    is_overdue=app.is_overdue,
                    status=app.current_status.value,
                    submitted_at=app.submitted_at,
                )
            )
        return views

    def get_application_details(self, officer_id: int, app_id: int) -> Optional[ApplicationCardView]:
        officer = self._require_officer_division(officer_id)
        app = self.repo.get_by_id(app_id)
        if app is None or app.division_id != officer.division_id:
            return None
        applicant = self.repo.find_applicant_by_id(app.applicant_id)
        payment = self.repo.find_payment_by_id(app.ndfl_payment_id)
        if applicant is None or payment is None:
            return None
        return ApplicationCardView(
            application=app,
            applicant_profile=applicant,
            payment=payment,
            documents=self.repo.get_documents_by_app_id(app_id),
            history=self.repo.get_history_by_app_id(app_id),
            revision_requests=self.repo.get_revision_requests_by_app_id(app_id),
            patent=self.repo.get_patent_by_application_id(app_id),
        )

    def start_review(self, officer_id: int, app_id: int) -> ReviewResult:
        officer = self._require_officer_division(officer_id)
        app = self.repo.get_by_id(app_id)
        if app is None or app.division_id != officer.division_id:
            return ReviewResult(is_success=False, message="Заявление не найдено в вашем подразделении.", error_code="NOT_FOUND")
        try:
            bundle = app.start_review(officer_id, datetime.now(timezone.utc))
        except ValueError as exc:
            return ReviewResult(is_success=False, message=str(exc), error_code="CONFLICT")
        save_result = self.repo.save_bundle(bundle)
        if not save_result.is_success:
            return ReviewResult(is_success=False, message=save_result.error_message, error_code="INTERNAL")
        return ReviewResult(is_success=True, new_status=app.current_status.value, message="Заявление взято в работу.")

    def set_document_verification(self, officer_id: int, doc_id: int, is_verified: bool) -> ReviewResult:
        officer = self._require_officer_division(officer_id)
        doc = self.repo.get_document_by_id(doc_id)
        if doc is None or doc.application_id is None:
            return ReviewResult(is_success=False, message="Документ не найден.", error_code="NOT_FOUND")
        app = self.repo.get_by_id(doc.application_id)
        if app is None or app.division_id != officer.division_id:
            return ReviewResult(is_success=False, message="Документ относится к другому подразделению.", error_code="FORBIDDEN")
        doc.mark_verified(is_verified)
        updated = self.repo.update_document_verification(doc)
        if not updated:
            return ReviewResult(is_success=False, message="Не удалось обновить статус документа.", error_code="INTERNAL")
        msg = "Документ отмечен как проверенный." if is_verified else "Отметка проверки снята."
        return ReviewResult(is_success=True, new_status=app.current_status.value, message=msg)

    def request_revision(self, officer_id: int, app_id: int, instructions: str) -> ReviewResult:
        officer = self._require_officer_division(officer_id)
        app = self.repo.get_by_id(app_id)
        if app is None or app.division_id != officer.division_id:
            return ReviewResult(is_success=False, message="Заявление не найдено в вашем подразделении.", error_code="NOT_FOUND")
        if not instructions.strip():
            return ReviewResult(is_success=False, message="Укажите замечания для доработки.", error_code="VALIDATION")
        try:
            bundle = app.request_revision(officer_id, instructions, datetime.now(timezone.utc))
        except ValueError as exc:
            return ReviewResult(is_success=False, message=str(exc), error_code="CONFLICT")
        save_result = self.repo.save_bundle(bundle)
        if not save_result.is_success:
            return ReviewResult(is_success=False, message=save_result.error_message, error_code="CONFLICT")
        return ReviewResult(
            is_success=True,
            new_status=app.current_status.value,
            message="Заявление возвращено заявителю на доработку.",
        )

    def approve(self, officer_id: int, app_id: int, current_date: Optional[date] = None) -> DecisionResult:
        officer = self._require_officer_division(officer_id)
        app = self.repo.get_by_id(app_id)
        if app is None or app.division_id != officer.division_id:
            return DecisionResult(is_success=False, message="Заявление не найдено в вашем подразделении.", error_code="NOT_FOUND")
        applicant = self.repo.find_applicant_by_id(app.applicant_id)
        if applicant is None:
            return DecisionResult(is_success=False, message="Профиль заявителя не найден.", error_code="NOT_FOUND")
        division = self.repo.find_division_by_id(app.division_id)
        if division is None:
            return DecisionResult(is_success=False, message="Подразделение не найдено.", error_code="NOT_FOUND")

        config = self.repo.get_rules_config()
        policy = PatentRulesPolicy(config)
        issue_date = current_date or date.today()
        pickup_deadline = policy.calculate_patent_pickup_deadline(app.entry_date)
        patent = Patent(
            id=None,
            application_id=app.id if app.id is not None else 0,
            applicant_id=applicant.id if applicant.id is not None else 0,
            issued_officer_id=officer_id,
            series=division.patent_series,
            number=f"{1000000 + (app.id or 0):07d}",
            full_name=applicant.full_name,
            birth_date=applicant.birth_date,
            citizenship=applicant.citizenship,
            passport_data=f"{app.passport_series} {app.passport_number}",
            territory=division.patent_territory,
            issue_date=issue_date,
            pickup_deadline=pickup_deadline,
        )
        try:
            bundle = app.approve(officer_id, patent, datetime.now(timezone.utc))
        except ValueError as exc:
            return DecisionResult(is_success=False, message=str(exc), error_code="CONFLICT")
        save_result = self.repo.save_bundle(bundle)
        if not save_result.is_success:
            return DecisionResult(is_success=False, message=save_result.error_message, error_code="CONFLICT")
        return DecisionResult(
            is_success=True,
            patent_id=save_result.patent_id,
            status=app.current_status.value,
            message=f"Одобрено. Сформирован патент {patent.series} {patent.number}, срок явки до {pickup_deadline}.",
        )

    def reject(self, officer_id: int, app_id: int, reason: str) -> DecisionResult:
        officer = self._require_officer_division(officer_id)
        app = self.repo.get_by_id(app_id)
        if app is None or app.division_id != officer.division_id:
            return DecisionResult(is_success=False, message="Заявление не найдено в вашем подразделении.", error_code="NOT_FOUND")
        if not reason.strip():
            return DecisionResult(is_success=False, message="Укажите причину отказа.", error_code="VALIDATION")
        payment = self.repo.find_payment_by_id(app.ndfl_payment_id)
        if payment is None:
            return DecisionResult(is_success=False, message="Связанный платеж НДФЛ не найден.", error_code="NOT_FOUND")
        try:
            bundle = app.reject(officer_id, reason, payment, datetime.now(timezone.utc))
        except ValueError as exc:
            return DecisionResult(is_success=False, message=str(exc), error_code="CONFLICT")
        save_result = self.repo.save_bundle(bundle)
        if not save_result.is_success:
            return DecisionResult(is_success=False, message=save_result.error_message, error_code="CONFLICT")
        return DecisionResult(
            is_success=True,
            status=app.current_status.value,
            message="По заявлению вынесен отказ. Блокировка платежа снята.",
        )

    def record_patent_pickup(
        self,
        officer_id: int,
        patent_id: int,
        is_verified_by_applicant: bool,
        is_data_correct: bool,
        current_datetime: Optional[datetime] = None,
    ) -> DecisionResult:
        officer = self._require_officer_division(officer_id)
        patent = self.repo.get_patent_by_id(patent_id)
        if patent is None:
            return DecisionResult(is_success=False, message="Патент не найден.", error_code="NOT_FOUND")
        app = self.repo.get_by_id(patent.application_id)
        if app is None or app.division_id != officer.division_id:
            return DecisionResult(is_success=False, message="Патент относится к другому подразделению.", error_code="FORBIDDEN")

        now = current_datetime or datetime.now(timezone.utc)
        try:
            is_overdue = patent.record_pickup(officer_id, is_verified_by_applicant, is_data_correct, now)
        except ValueError as exc:
            return DecisionResult(is_success=False, message=str(exc), error_code="CONFLICT")

        comment = (
            f"Очная выдача патента {patent.series} {patent.number} зафиксирована. "
            f"Сверка заявителем: да, данные корректны: {'да' if is_data_correct else 'нет'}."
        )
        if is_overdue:
            comment += f" Зафиксировано превышение срока явки ({patent.pickup_deadline})."

        history = StatusHistory(
            id=None,
            application_id=app.id,
            initiator_id=officer_id,
            previous_status=app.current_status,
            new_status=app.current_status,
            comment=comment,
            changed_at=now,
        )
        save_result = self.repo.record_patent_pickup_atomically(patent, history)
        if not save_result.is_success:
            return DecisionResult(is_success=False, message=save_result.error_message, error_code="CONFLICT")
        return DecisionResult(
            is_success=True,
            patent_id=patent.id,
            status="PICKED_UP",
            is_pickup_overdue=is_overdue,
            message=comment,
        )

    def resolve_typo(
        self,
        officer_id: int,
        typo_id: int,
        is_approved: bool,
        comment: str,
    ) -> TypoResult:
        officer = self._require_officer_division(officer_id)
        typo = self.repo.get_typo_by_id(typo_id)
        if typo is None:
            return TypoResult(is_success=False, message="Обращение об опечатке не найдено.", error_code="NOT_FOUND")
        if typo.status != TypoRequestStatus.NEW:
            return TypoResult(is_success=False, message="Обращение об опечатке уже рассмотрено.", error_code="CONFLICT")
        patent = self.repo.get_patent_by_id(typo.patent_id)
        if patent is None:
            return TypoResult(is_success=False, message="Связанный патент не найден.", error_code="NOT_FOUND")
        app = self.repo.get_by_id(patent.application_id)
        if app is None or app.division_id != officer.division_id:
            return TypoResult(is_success=False, message="Патент относится к другому подразделению.", error_code="FORBIDDEN")

        now = datetime.now(timezone.utc)
        target_patent: Optional[Patent] = None
        if is_approved:
            try:
                patent.apply_typo_correction(typo.field_name, typo.expected_value)
            except ValueError as exc:
                return TypoResult(is_success=False, message=str(exc), error_code="VALIDATION")
            target_patent = patent

        try:
            typo.resolve(officer_id, is_approved, comment.strip(), now)
        except ValueError as exc:
            return TypoResult(is_success=False, message=str(exc), error_code="CONFLICT")

        save_result = self.repo.resolve_typo_atomically(target_patent, typo)
        if not save_result.is_success:
            return TypoResult(is_success=False, message=save_result.error_message, error_code="CONFLICT")
        return TypoResult(
            is_success=True,
            typo_id=typo.id,
            message="Исправление опечатки внесено в патент." if is_approved else "Обращение отклонено.",
        )
