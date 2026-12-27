from __future__ import annotations

from typing import List, Optional

from solution.application.controllers import PatentController
from solution.application.services import (
    PaymentInitiationResult,
    PaymentRegistrationResult,
    SubmitResult,
)
from solution.domain.entities import (
    InitiateNdflPaymentCommand,
    RevisionRequest,
    SubmitApplicationCommand,
    SubmitRevisionCommand,
)


class PatentApplicationForm:
    def __init__(self, controller: PatentController):
        self.controller = controller
        self.command: Optional[SubmitApplicationCommand] = None
        self.last_result: Optional[SubmitResult] = None
        self.validation_errors: List[str] = []

    def initiate_ndfl_payment(
        self,
        session_token: str,
        command: InitiateNdflPaymentCommand,
    ) -> PaymentInitiationResult:
        return self.controller.initiate_ndfl_payment(session_token, command)

    def confirm_ndfl_payment(
        self,
        session_token: str,
        payment_id: int,
    ) -> PaymentRegistrationResult:
        return self.controller.confirm_ndfl_payment(session_token, payment_id)

    def load_revision_request(self, session_token: str, app_id: int) -> Optional[RevisionRequest]:
        return self.controller.get_open_revision_request(session_token, app_id)

    def submit_application(
        self,
        session_token: str,
        command: SubmitApplicationCommand,
    ) -> SubmitResult:
        self.command = command
        result = self.controller.submit_application(session_token, command)
        if result.is_success:
            self.show_submission_result(result)
        else:
            self.show_validation_errors([result.error_message] if result.error_message else [])
        return result

    def submit_revision(
        self,
        session_token: str,
        command: SubmitRevisionCommand,
    ) -> SubmitResult:
        result = self.controller.submit_revision(session_token, command)
        if result.is_success:
            self.show_submission_result(result)
        else:
            self.show_validation_errors([result.error_message] if result.error_message else [])
        return result

    def show_submission_result(self, result: SubmitResult) -> None:
        self.last_result = result
        self.validation_errors = []

    def show_validation_errors(self, errors: List[str]) -> None:
        self.validation_errors = [e for e in errors if e]
        self.last_result = None
