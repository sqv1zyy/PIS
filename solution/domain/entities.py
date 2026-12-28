from __future__ import annotations

from dataclasses import dataclass, field
from datetime import date, datetime, timedelta
from typing import FrozenSet, List, Optional

from solution.domain.enums import (
    ApplicationStatus,
    DocumentType,
    PaymentStatus,
    Role,
    TypoRequestStatus,
)


@dataclass(frozen=True)
class PatentRulesConfig:
    eligible_citizenships: FrozenSet[str]
    submission_deadline_days: int
    pickup_deadline_days: int
    ndfl_monthly_rate: float
    max_paid_months: int
    required_doc_types: FrozenSet[DocumentType]


@dataclass
class Division:
    id: int
    division_type: str
    name: str
    address: str
    serviced_territory: str
    serviced_cities: str = ""
    serviced_districts: str = ""
    patent_series: str = "72"
    patent_territory: str = ""

    def serves_address(self, stay_address: str) -> bool:
        normalized_address = stay_address.strip().lower()
        if not normalized_address:
            return False
        cities = [c.strip().lower() for c in self.serviced_cities.split(",") if c.strip()]
        if not cities:
            return False
        city_match = any(city in normalized_address for city in cities)
        if not city_match:
            return False
        if "район" in normalized_address or " р-н" in normalized_address:
            districts = [d.strip().lower() for d in self.serviced_districts.split(",") if d.strip()]
            if districts and not any(district in normalized_address for district in districts):
                return False
        return True


@dataclass
class User:
    id: Optional[int]
    phone: str
    role: Role
    division_id: Optional[int]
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
    registered_at: datetime

    def is_eligible_for_patent(self, config: PatentRulesConfig) -> bool:
        if self.citizenship not in config.eligible_citizenships:
            return False
        if self.is_hqs or self.is_hqs_family:
            return False
        if self.is_resettlement or self.is_resettlement_family:
            return False
        return True

    def is_entry_within_30_days(self, current_date: date, config: PatentRulesConfig) -> bool:
        return current_date <= self.entry_date + timedelta(days=config.submission_deadline_days)

    def belongs_to_division(self, division_id: int) -> bool:
        return self.division_id is not None and self.division_id == division_id


@dataclass
class Session:
    token_hash: str
    user_id: int
    role: Role
    expires_at: datetime

    def is_valid(self, now: datetime) -> bool:
        return now < self.expires_at


@dataclass
class SmsConfirmation:
    id: Optional[int]
    user_id: Optional[int]
    phone: str
    code: str
    is_confirmed: bool
    created_at: datetime
    expires_at: datetime
    confirmed_at: Optional[datetime] = None

    def verify(self, code: str, now: datetime) -> bool:
        if self.is_confirmed or now > self.expires_at:
            return False
        if self.code != code:
            return False
        self.is_confirmed = True
        self.confirmed_at = now
        return True

    def attach_to_user(self, user_id: int) -> None:
        self.user_id = user_id


@dataclass
class InitiateNdflPaymentCommand:
    paid_months_count: int
    amount: Optional[float] = None


@dataclass
class PaymentSessionInfo:
    external_tx_id: str
    payment_url: str


@dataclass
class GatewayReceiptResult:
    is_paid: bool
    receipt_number: str = ""
    receipt_file_url: str = ""
    receipt_content: bytes = b""
    paid_at: Optional[datetime] = None
    error_message: str = ""


@dataclass
class NewDocument:
    doc_type: DocumentType
    file_name: str
    content: bytes = b""


@dataclass
class SubmitApplicationCommand:
    payment_id: int
    division_id: int
    entry_date: date
    stay_address: str
    passport_series: str
    passport_number: str
    documents: List[NewDocument] = field(default_factory=list)


@dataclass
class SubmitRevisionCommand:
    application_id: int
    revision_request_id: int
    updated_division_id: int
    updated_entry_date: date
    updated_stay_address: str
    updated_passport_series: str
    updated_passport_number: str
    applicant_comment: str = ""
    new_documents: List[NewDocument] = field(default_factory=list)


@dataclass
class ReportTypoCommand:
    patent_id: int
    field_name: str
    expected_value: str
    typo_description: str


@dataclass
class DeadlineInfo:
    due_date: date
    is_overdue: bool


@dataclass
class EligibilityResult:
    is_applicable: bool
    refusal_reason: str = ""


@dataclass
class SaveResult:
    is_success: bool
    application_id: Optional[int] = None
    patent_id: Optional[int] = None
    error_message: str = ""


@dataclass
class NdflPayment:
    id: Optional[int]
    applicant_id: int
    amount: float
    paid_months_count: int
    external_tx_id: str
    receipt_number: str
    receipt_file_url: str
    payment_status: PaymentStatus
    payment_date: Optional[datetime]
    active_application_id: Optional[int] = None
    receipt_content: bytes = b""

    @classmethod
    def create_pending(
        cls,
        applicant_id: int,
        amount: float,
        paid_months_count: int,
    ) -> "NdflPayment":
        return cls(
            id=None,
            applicant_id=applicant_id,
            amount=amount,
            paid_months_count=paid_months_count,
            external_tx_id="",
            receipt_number="",
            receipt_file_url="",
            payment_status=PaymentStatus.PENDING,
            payment_date=None,
            active_application_id=None,
            receipt_content=b"",
        )

    def attach_external_tx(self, external_tx_id: str) -> None:
        self.external_tx_id = external_tx_id.strip()

    def mark_confirmed(
        self,
        receipt_number: str,
        receipt_file_url: str,
        payment_date: datetime,
        receipt_content: bytes = b"",
    ) -> None:
        if self.payment_status == PaymentStatus.CONFIRMED:
            return
        self.receipt_number = receipt_number.strip()
        self.receipt_file_url = receipt_file_url.strip()
        self.payment_date = payment_date
        self.receipt_content = receipt_content
        self.payment_status = PaymentStatus.CONFIRMED

    def mark_failed(self) -> None:
        if self.payment_status == PaymentStatus.CONFIRMED:
            return
        self.payment_status = PaymentStatus.FAILED

    def is_available_for_application(self, applicant_id: int) -> bool:
        return (
            self.applicant_id == applicant_id
            and self.payment_status == PaymentStatus.CONFIRMED
            and self.active_application_id is None
        )

    def bind_to_application(self, application_id: int) -> None:
        if self.active_application_id is not None and self.active_application_id != application_id:
            raise ValueError("Платеж НДФЛ уже используется другим заявлением.")
        self.active_application_id = application_id

    def release_lock_on_reject(self, application_id: int) -> None:
        if self.active_application_id == application_id:
            self.active_application_id = None


@dataclass
class ApplicationDocument:
    id: Optional[int]
    application_id: Optional[int]
    revision_request_id: Optional[int]
    doc_type: DocumentType
    file_name: str
    file_url: str
    is_verified: bool
    uploaded_at: datetime
    file_content: bytes = b""

    def mark_verified(self, verified: bool) -> None:
        self.is_verified = bool(verified)


@dataclass
class RevisionRequest:
    id: Optional[int]
    application_id: int
    officer_id: int
    required_changes: str
    is_resolved: bool
    requested_at: datetime
    resolved_at: Optional[datetime] = None

    def mark_resolved(self, now: datetime) -> None:
        self.is_resolved = True
        self.resolved_at = now


@dataclass
class StatusHistory:
    id: Optional[int]
    application_id: Optional[int]
    initiator_id: int
    previous_status: Optional[ApplicationStatus]
    new_status: ApplicationStatus
    comment: str
    changed_at: datetime


@dataclass
class Patent:
    id: Optional[int]
    application_id: int
    applicant_id: int
    issued_officer_id: int
    series: str
    number: str
    full_name: str
    birth_date: date
    citizenship: str
    passport_data: str
    territory: str
    issue_date: date
    pickup_deadline: date
    picked_up_at: Optional[datetime] = None
    is_verified_by_applicant: bool = False
    is_data_correct: bool = False

    def record_pickup(
        self,
        officer_id: int,
        verified: bool,
        is_correct: bool,
        now: datetime,
    ) -> bool:
        if self.picked_up_at is not None:
            raise ValueError("Патент уже был выдан ранее.")
        if not verified:
            raise ValueError("Выдача возможна только после сверки данных заявителем.")
        self.issued_officer_id = officer_id
        self.picked_up_at = now
        self.is_verified_by_applicant = True
        self.is_data_correct = bool(is_correct)
        return now.date() > self.pickup_deadline

    def apply_typo_correction(self, field_name: str, expected_value: str) -> None:
        cleaned = expected_value.strip()
        if field_name == "full_name":
            self.full_name = cleaned
        elif field_name == "birth_date":
            self.birth_date = date.fromisoformat(cleaned)
        elif field_name == "citizenship":
            self.citizenship = cleaned
        elif field_name == "passport_data":
            self.passport_data = cleaned
        elif field_name == "territory":
            self.territory = cleaned
        else:
            raise ValueError(f"Неизвестное поле патента: {field_name}")


@dataclass
class TypoCorrectionRequest:
    id: Optional[int]
    patent_id: int
    applicant_id: int
    officer_id: Optional[int]
    field_name: str
    current_value: str
    expected_value: str
    typo_description: str
    status: TypoRequestStatus
    officer_response: str
    created_at: datetime
    resolved_at: Optional[datetime] = None

    def resolve(self, officer_id: int, approved: bool, response_text: str, now: datetime) -> None:
        if self.status != TypoRequestStatus.NEW:
            raise ValueError("Обращение об опечатке уже рассмотрено.")
        self.officer_id = officer_id
        self.status = TypoRequestStatus.APPROVED if approved else TypoRequestStatus.REJECTED
        self.officer_response = response_text
        self.resolved_at = now


@dataclass
class ChangeBundle:
    application: "PatentApplication"
    updated_payment: Optional[NdflPayment] = None
    documents: List[ApplicationDocument] = field(default_factory=list)
    history_record: Optional[StatusHistory] = None
    revision_request: Optional[RevisionRequest] = None
    generated_patent: Optional[Patent] = None
    expected_status: Optional[ApplicationStatus] = None
    expected_officer_id: Optional[int] = None


@dataclass
class PatentApplication:
    id: Optional[int]
    applicant_id: int
    officer_id: Optional[int]
    ndfl_payment_id: int
    division_id: int
    division_type: str
    division_address: str
    entry_date: date
    stay_address: str
    passport_series: str
    passport_number: str
    submission_deadline: date
    current_status: ApplicationStatus
    is_overdue: bool
    decision_comment: str
    submitted_at: datetime
    updated_at: datetime

    @classmethod
    def create_submitted(
        cls,
        applicant_id: int,
        command: SubmitApplicationCommand,
        division: Division,
        ndfl_payment: NdflPayment,
        deadline_info: DeadlineInfo,
        now: datetime,
    ) -> ChangeBundle:
        comment = "Заявление подано заявителем и поставлено в очередь подразделения."
        if deadline_info.is_overdue:
            comment += " Зафиксировано нарушение срока подачи (п. 6.2)."

        app = cls(
            id=None,
            applicant_id=applicant_id,
            officer_id=None,
            ndfl_payment_id=ndfl_payment.id if ndfl_payment.id is not None else 0,
            division_id=division.id,
            division_type=division.division_type,
            division_address=division.address,
            entry_date=command.entry_date,
            stay_address=command.stay_address.strip(),
            passport_series=command.passport_series.strip(),
            passport_number=command.passport_number.strip(),
            submission_deadline=deadline_info.due_date,
            current_status=ApplicationStatus.SUBMITTED,
            is_overdue=deadline_info.is_overdue,
            decision_comment="",
            submitted_at=now,
            updated_at=now,
        )
        docs = [
            ApplicationDocument(
                id=None,
                application_id=None,
                revision_request_id=None,
                doc_type=doc.doc_type,
                file_name=doc.file_name,
                file_url="",
                is_verified=False,
                uploaded_at=now,
                file_content=doc.content if isinstance(doc.content, bytes) else doc.content.encode("utf-8"),
            )
            for doc in command.documents
        ]
        history = StatusHistory(
            id=None,
            application_id=None,
            initiator_id=applicant_id,
            previous_status=None,
            new_status=ApplicationStatus.SUBMITTED,
            comment=comment,
            changed_at=now,
        )
        return ChangeBundle(
            application=app,
            updated_payment=ndfl_payment,
            documents=docs,
            history_record=history,
        )

    def _require_assigned_officer(self, officer_id: int) -> None:
        if self.officer_id is None or self.officer_id != officer_id:
            raise ValueError("Решение может принять только назначенный инспектор.")

    def start_review(self, officer_id: int, now: datetime) -> ChangeBundle:
        if self.current_status != ApplicationStatus.SUBMITTED:
            raise ValueError("Взять на проверку можно только заявление в статусе SUBMITTED.")
        prev = self.current_status
        self.officer_id = officer_id
        self.current_status = ApplicationStatus.UNDER_REVIEW
        self.updated_at = now
        history = StatusHistory(
            id=None,
            application_id=self.id,
            initiator_id=officer_id,
            previous_status=prev,
            new_status=ApplicationStatus.UNDER_REVIEW,
            comment="Инспектор принял заявление к рассмотрению.",
            changed_at=now,
        )
        return ChangeBundle(
            application=self,
            history_record=history,
            expected_status=prev,
        )

    def request_revision(self, officer_id: int, instructions: str, now: datetime) -> ChangeBundle:
        if self.current_status != ApplicationStatus.UNDER_REVIEW:
            raise ValueError("Запросить доработку можно только на этапе рассмотрения.")
        self._require_assigned_officer(officer_id)
        prev = self.current_status
        self.current_status = ApplicationStatus.NEEDS_REVISION
        self.decision_comment = instructions.strip()
        self.updated_at = now
        rev = RevisionRequest(
            id=None,
            application_id=self.id if self.id is not None else 0,
            officer_id=officer_id,
            required_changes=instructions.strip(),
            is_resolved=False,
            requested_at=now,
        )
        history = StatusHistory(
            id=None,
            application_id=self.id,
            initiator_id=officer_id,
            previous_status=prev,
            new_status=ApplicationStatus.NEEDS_REVISION,
            comment=f"Запрошена доработка: {instructions.strip()}",
            changed_at=now,
        )
        return ChangeBundle(
            application=self,
            history_record=history,
            revision_request=rev,
            expected_status=prev,
            expected_officer_id=officer_id,
        )

    def resubmit_with_revision(
        self,
        revision_request: RevisionRequest,
        command: SubmitRevisionCommand,
        division: Division,
        deadline_info: DeadlineInfo,
        now: datetime,
    ) -> ChangeBundle:
        if self.current_status != ApplicationStatus.NEEDS_REVISION:
            raise ValueError("Повторная подача доступна только для заявлений в статусе NEEDS_REVISION.")
        prev = self.current_status
        self.officer_id = None
        self.division_id = division.id
        self.division_type = division.division_type
        self.division_address = division.address
        self.entry_date = command.updated_entry_date
        self.stay_address = command.updated_stay_address.strip()
        self.passport_series = command.updated_passport_series.strip()
        self.passport_number = command.updated_passport_number.strip()
        self.submission_deadline = deadline_info.due_date
        self.is_overdue = deadline_info.is_overdue
        self.current_status = ApplicationStatus.SUBMITTED
        self.updated_at = now

        revision_request.mark_resolved(now)
        docs = [
            ApplicationDocument(
                id=None,
                application_id=self.id,
                revision_request_id=revision_request.id,
                doc_type=doc.doc_type,
                file_name=doc.file_name,
                file_url="",
                is_verified=False,
                uploaded_at=now,
                file_content=doc.content if isinstance(doc.content, bytes) else doc.content.encode("utf-8"),
            )
            for doc in command.new_documents
        ]
        note = command.applicant_comment.strip() or "Обновлены анкетные данные и приложены исправленные документы."
        history = StatusHistory(
            id=None,
            application_id=self.id,
            initiator_id=self.applicant_id,
            previous_status=prev,
            new_status=ApplicationStatus.SUBMITTED,
            comment=f"Повторная подача после доработки: {note}",
            changed_at=now,
        )
        return ChangeBundle(
            application=self,
            documents=docs,
            history_record=history,
            revision_request=revision_request,
            expected_status=prev,
        )

    def approve(self, officer_id: int, patent: Patent, now: datetime) -> ChangeBundle:
        if self.current_status != ApplicationStatus.UNDER_REVIEW:
            raise ValueError("Одобрить можно только заявление в статусе UNDER_REVIEW.")
        self._require_assigned_officer(officer_id)
        prev = self.current_status
        self.current_status = ApplicationStatus.APPROVED
        self.decision_comment = f"Одобрено. Оформлен патент {patent.series} {patent.number}."
        self.updated_at = now
        history = StatusHistory(
            id=None,
            application_id=self.id,
            initiator_id=officer_id,
            previous_status=prev,
            new_status=ApplicationStatus.APPROVED,
            comment=self.decision_comment,
            changed_at=now,
        )
        return ChangeBundle(
            application=self,
            history_record=history,
            generated_patent=patent,
            expected_status=prev,
            expected_officer_id=officer_id,
        )

    def reject(self, officer_id: int, reason: str, ndfl_payment: NdflPayment, now: datetime) -> ChangeBundle:
        if self.current_status != ApplicationStatus.UNDER_REVIEW:
            raise ValueError("Отклонить можно только заявление в статусе UNDER_REVIEW.")
        self._require_assigned_officer(officer_id)
        prev = self.current_status
        self.current_status = ApplicationStatus.REJECTED
        self.decision_comment = reason.strip()
        self.updated_at = now
        if self.id is not None:
            ndfl_payment.release_lock_on_reject(self.id)
        history = StatusHistory(
            id=None,
            application_id=self.id,
            initiator_id=officer_id,
            previous_status=prev,
            new_status=ApplicationStatus.REJECTED,
            comment=f"Отказано: {reason.strip()}. Блокировка платежа снята для повторной подачи.",
            changed_at=now,
        )
        return ChangeBundle(
            application=self,
            updated_payment=ndfl_payment,
            history_record=history,
            expected_status=prev,
            expected_officer_id=officer_id,
        )
