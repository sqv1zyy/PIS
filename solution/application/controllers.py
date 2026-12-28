from __future__ import annotations

from datetime import date
from typing import Any, Dict, List, Optional

from solution.application.services import (
    AccessCheckView,
    ApplicationCardView,
    ApplicationSummaryView,
    AuthenticationError,
    AuthResult,
    AuthService,
    DecisionResult,
    PatentApplicationService,
    PatentDetailsView,
    PatentOfficerService,
    PaymentInitiationResult,
    PaymentRegistrationResult,
    RegisterProfileCommand,
    ReviewResult,
    SmsRequestResult,
    SubmitResult,
    TypoResult,
)
from solution.domain.entities import (
    Division,
    InitiateNdflPaymentCommand,
    NdflPayment,
    Patent,
    ReportTypoCommand,
    RevisionRequest,
    StatusHistory,
    SubmitApplicationCommand,
    SubmitRevisionCommand,
    TypoCorrectionRequest,
)
from solution.infrastructure.repository import PatentRepository


class AuthController:
    def __init__(self, auth_service: AuthService):
        self.auth_service = auth_service

    def request_sms_code(self, phone: str) -> SmsRequestResult:
        return self.auth_service.request_sms_code(phone)

    def register(self, command: RegisterProfileCommand) -> AuthResult:
        return self.auth_service.register(command)

    def login(self, phone: str, sms_code: str) -> AuthResult:
        return self.auth_service.login(phone, sms_code)

    def logout(self, session_token: str) -> None:
        self.auth_service.logout(session_token)


class PatentController:
    def __init__(
        self,
        auth_service: AuthService,
        app_service: PatentApplicationService,
        repo: PatentRepository,
    ):
        self.auth_service = auth_service
        self.app_service = app_service
        self.repo = repo

    def _raise_auth(self, auth: AuthResult) -> None:
        if auth.error_code == "UNAUTHORIZED":
            raise AuthenticationError(auth.error_message)
        raise PermissionError(auth.error_message)

    def get_access_check(self, session_token: str) -> AccessCheckView:
        auth = self.auth_service.require_applicant(session_token)
        if not auth.is_success or auth.user_id is None:
            self._raise_auth(auth)
        return self.app_service.get_access_check(auth.user_id)

    def list_divisions(self) -> List[Division]:
        return self.repo.list_divisions()

    def list_divisions_by_stay_address(self, session_token: str, stay_address: str) -> List[Division]:
        auth = self.auth_service.require_applicant(session_token)
        if not auth.is_success or auth.user_id is None:
            self._raise_auth(auth)
        return self.repo.find_divisions_by_territory(stay_address)

    def initiate_ndfl_payment(
        self,
        session_token: str,
        command: InitiateNdflPaymentCommand,
    ) -> PaymentInitiationResult:
        auth = self.auth_service.require_applicant(session_token)
        if not auth.is_success or auth.user_id is None:
            return PaymentInitiationResult(
                is_success=False,
                error_message=auth.error_message,
                error_code=auth.error_code or "UNAUTHORIZED",
            )
        return self.app_service.initiate_ndfl_payment(auth.user_id, command)

    def confirm_ndfl_payment(
        self,
        session_token: str,
        payment_id: int,
    ) -> PaymentRegistrationResult:
        auth = self.auth_service.require_applicant(session_token)
        if not auth.is_success or auth.user_id is None:
            return PaymentRegistrationResult(
                is_success=False,
                error_message=auth.error_message,
                error_code=auth.error_code or "UNAUTHORIZED",
            )
        return self.app_service.confirm_ndfl_payment(auth.user_id, payment_id)

    def get_applicant_payments(self, session_token: str) -> List[NdflPayment]:
        auth = self.auth_service.require_applicant(session_token)
        if not auth.is_success or auth.user_id is None:
            self._raise_auth(auth)
        return self.repo.get_payments_by_applicant_id(auth.user_id)

    def submit_application(
        self,
        session_token: str,
        command: SubmitApplicationCommand,
        current_date: Optional[date] = None,
    ) -> SubmitResult:
        auth = self.auth_service.require_applicant(session_token)
        if not auth.is_success or auth.user_id is None:
            return SubmitResult(
                is_success=False,
                error_message=auth.error_message,
                error_code=auth.error_code or "UNAUTHORIZED",
            )
        return self.app_service.submit(auth.user_id, command, current_date=current_date)

    def get_open_revision_request(self, session_token: str, app_id: int) -> Optional[RevisionRequest]:
        auth = self.auth_service.require_applicant(session_token)
        if not auth.is_success or auth.user_id is None:
            self._raise_auth(auth)
        app = self.repo.get_by_id(app_id)
        if app is None or app.applicant_id != auth.user_id:
            raise PermissionError("Заявление не найдено или недоступно.")
        return self.repo.get_open_revision_request(app_id)

    def submit_revision(
        self,
        session_token: str,
        command: SubmitRevisionCommand,
        current_date: Optional[date] = None,
    ) -> SubmitResult:
        auth = self.auth_service.require_applicant(session_token)
        if not auth.is_success or auth.user_id is None:
            return SubmitResult(
                is_success=False,
                error_message=auth.error_message,
                error_code=auth.error_code or "UNAUTHORIZED",
            )
        return self.app_service.submit_revision(auth.user_id, command, current_date=current_date)

    def get_applicant_applications(self, session_token: str) -> List[Dict[str, Any]]:
        auth = self.auth_service.require_applicant(session_token)
        if not auth.is_success or auth.user_id is None:
            self._raise_auth(auth)
        apps = self.repo.get_applications_by_applicant_id(auth.user_id)
        items: List[Dict[str, Any]] = []
        for app in apps:
            items.append(
                {
                    "application": app,
                    "documents": self.repo.get_documents_by_app_id(app.id),
                    "history": self.repo.get_history_by_app_id(app.id),
                    "revision_requests": self.repo.get_revision_requests_by_app_id(app.id),
                    "patent": self.repo.get_patent_by_application_id(app.id),
                }
            )
        return items

    def get_application_history(self, session_token: str, app_id: int) -> List[StatusHistory]:
        auth = self.auth_service.require_applicant(session_token)
        if not auth.is_success or auth.user_id is None:
            self._raise_auth(auth)
        app = self.repo.get_by_id(app_id)
        if app is None or app.applicant_id != auth.user_id:
            raise PermissionError("Заявление не найдено или недоступно.")
        return self.repo.get_history_by_app_id(app_id)

    def get_applicant_patents(self, session_token: str) -> List[Patent]:
        auth = self.auth_service.require_applicant(session_token)
        if not auth.is_success or auth.user_id is None:
            self._raise_auth(auth)
        return self.repo.get_patents_by_applicant_id(auth.user_id)

    def get_patent_details(self, session_token: str, patent_id: int) -> PatentDetailsView:
        auth = self.auth_service.require_applicant(session_token)
        if not auth.is_success or auth.user_id is None:
            self._raise_auth(auth)
        patent = self.repo.get_patent_by_id(patent_id)
        if patent is None or patent.applicant_id != auth.user_id:
            raise PermissionError("Патент не найден или недоступен.")
        typos = self.repo.get_typos_by_patent_id(patent_id)
        return PatentDetailsView(patent=patent, can_report_typo=True, typo_requests=typos)

    def report_typo(self, session_token: str, command: ReportTypoCommand) -> TypoResult:
        auth = self.auth_service.require_applicant(session_token)
        if not auth.is_success or auth.user_id is None:
            return TypoResult(
                is_success=False,
                message=auth.error_message,
                error_code=auth.error_code or "UNAUTHORIZED",
            )
        return self.app_service.report_typo(auth.user_id, command)


class OfficerController:
    def __init__(
        self,
        auth_service: AuthService,
        officer_service: PatentOfficerService,
        repo: PatentRepository,
    ):
        self.auth_service = auth_service
        self.officer_service = officer_service
        self.repo = repo

    def _raise_auth(self, auth: AuthResult) -> None:
        if auth.error_code == "UNAUTHORIZED":
            raise AuthenticationError(auth.error_message)
        raise PermissionError(auth.error_message)

    def list_pending_applications(self, session_token: str) -> List[ApplicationSummaryView]:
        auth = self.auth_service.require_officer(session_token)
        if not auth.is_success or auth.user_id is None:
            self._raise_auth(auth)
        return self.officer_service.get_pending_queue(auth.user_id)

    def get_application_card(self, session_token: str, app_id: int) -> ApplicationCardView:
        auth = self.auth_service.require_officer(session_token)
        if not auth.is_success or auth.user_id is None:
            self._raise_auth(auth)
        card = self.officer_service.get_application_details(auth.user_id, app_id)
        if card is None:
            raise PermissionError("Заявление не найдено в вашем подразделении.")
        return card

    def start_review(self, session_token: str, app_id: int) -> ReviewResult:
        auth = self.auth_service.require_officer(session_token)
        if not auth.is_success or auth.user_id is None:
            return ReviewResult(
                is_success=False,
                message=auth.error_message,
                error_code=auth.error_code or "UNAUTHORIZED",
            )
        return self.officer_service.start_review(auth.user_id, app_id)

    def set_document_verification(self, session_token: str, doc_id: int, is_verified: bool) -> ReviewResult:
        auth = self.auth_service.require_officer(session_token)
        if not auth.is_success or auth.user_id is None:
            return ReviewResult(
                is_success=False,
                message=auth.error_message,
                error_code=auth.error_code or "UNAUTHORIZED",
            )
        return self.officer_service.set_document_verification(auth.user_id, doc_id, is_verified)

    def request_revision(self, session_token: str, app_id: int, instructions: str) -> ReviewResult:
        auth = self.auth_service.require_officer(session_token)
        if not auth.is_success or auth.user_id is None:
            return ReviewResult(
                is_success=False,
                message=auth.error_message,
                error_code=auth.error_code or "UNAUTHORIZED",
            )
        return self.officer_service.request_revision(auth.user_id, app_id, instructions)

    def approve_application(
        self,
        session_token: str,
        app_id: int,
        current_date: Optional[date] = None,
    ) -> DecisionResult:
        auth = self.auth_service.require_officer(session_token)
        if not auth.is_success or auth.user_id is None:
            return DecisionResult(
                is_success=False,
                message=auth.error_message,
                error_code=auth.error_code or "UNAUTHORIZED",
            )
        return self.officer_service.approve(auth.user_id, app_id, current_date=current_date)

    def reject_application(self, session_token: str, app_id: int, reason: str) -> DecisionResult:
        auth = self.auth_service.require_officer(session_token)
        if not auth.is_success or auth.user_id is None:
            return DecisionResult(
                is_success=False,
                message=auth.error_message,
                error_code=auth.error_code or "UNAUTHORIZED",
            )
        return self.officer_service.reject(auth.user_id, app_id, reason)

    def record_patent_pickup(
        self,
        session_token: str,
        patent_id: int,
        is_verified_by_applicant: bool,
        is_data_correct: bool,
    ) -> DecisionResult:
        auth = self.auth_service.require_officer(session_token)
        if not auth.is_success or auth.user_id is None:
            return DecisionResult(
                is_success=False,
                message=auth.error_message,
                error_code=auth.error_code or "UNAUTHORIZED",
            )
        return self.officer_service.record_patent_pickup(
            auth.user_id, patent_id, is_verified_by_applicant, is_data_correct
        )

    def list_division_typos(self, session_token: str) -> List[TypoCorrectionRequest]:
        auth = self.auth_service.require_officer(session_token)
        if not auth.is_success or auth.user_id is None:
            self._raise_auth(auth)
        officer = self.repo.find_officer_by_id(auth.user_id)
        if officer is None or officer.division_id is None:
            raise PermissionError("Инспектор не привязан к подразделению.")
        return self.repo.get_open_typos_by_division(officer.division_id)

    def resolve_typo_request(
        self,
        session_token: str,
        typo_id: int,
        is_approved: bool,
        comment: str,
    ) -> TypoResult:
        auth = self.auth_service.require_officer(session_token)
        if not auth.is_success or auth.user_id is None:
            return TypoResult(
                is_success=False,
                message=auth.error_message,
                error_code=auth.error_code or "UNAUTHORIZED",
            )
        return self.officer_service.resolve_typo(auth.user_id, typo_id, is_approved, comment)
