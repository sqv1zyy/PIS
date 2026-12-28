from dataclasses import dataclass, field
from datetime import date, timedelta
from typing import List

from solution.domain.entities import (
    DeadlineInfo,
    Division,
    EligibilityResult,
    InitiateNdflPaymentCommand,
    PatentRulesConfig,
    SubmitApplicationCommand,
    SubmitRevisionCommand,
    User,
)


@dataclass
class ValidationResult:
    is_valid: bool
    field_errors: List[str] = field(default_factory=list)


class PatentRulesPolicy:
    def __init__(self, config: PatentRulesConfig):
        self.config = config

    def check_eligibility(self, profile: User) -> EligibilityResult:
        if profile.is_eligible_for_patent(self.config):
            return EligibilityResult(is_applicable=True)
        countries = ", ".join(sorted(self.config.eligible_citizenships))
        return EligibilityResult(
            is_applicable=False,
            refusal_reason=(
                f"Услуга оформления патента по п. 6.1 применяется только к гражданам: {countries}, "
                "без статуса ВКС, членов семей ВКС, участников программы переселения и членов их семей."
            ),
        )

    def calculate_ndfl_amount(self, paid_months_count: int) -> float:
        return round(self.config.ndfl_monthly_rate * paid_months_count, 2)

    def calculate_deadline(self, entry_date: date, current_date: date) -> DeadlineInfo:
        due_date = entry_date + timedelta(days=self.config.submission_deadline_days)
        return DeadlineInfo(due_date=due_date, is_overdue=current_date > due_date)

    def calculate_patent_pickup_deadline(self, entry_date: date) -> date:
        return entry_date + timedelta(days=self.config.pickup_deadline_days)


class ApplicationValidator:
    def __init__(self, config: PatentRulesConfig):
        self.config = config

    def validate_payment_initiation(self, command: InitiateNdflPaymentCommand) -> ValidationResult:
        errors: List[str] = []
        if command.paid_months_count < 1 or command.paid_months_count > self.config.max_paid_months:
            errors.append(
                f"Количество оплаченных месяцев должно быть от 1 до {self.config.max_paid_months}."
            )
        if self.config.ndfl_monthly_rate <= 0:
            errors.append("Тариф аванса НДФЛ не настроен в конфигурации.")
        return ValidationResult(is_valid=not errors, field_errors=errors)

    def validate(self, command: SubmitApplicationCommand, division: Division) -> ValidationResult:
        errors: List[str] = []
        if command.payment_id <= 0:
            errors.append("Выберите подтвержденный авансовый платеж НДФЛ.")
        if not command.stay_address.strip():
            errors.append("Укажите адрес пребывания в РФ.")
        elif not division.serves_address(command.stay_address):
            errors.append("Выбранное подразделение не обслуживает указанный адрес пребывания.")
        if not command.passport_series.strip() or not command.passport_number.strip():
            errors.append("Укажите серию и номер паспорта.")

        provided_types = {
            doc.doc_type
            for doc in command.documents
            if doc.file_name.strip() and len(doc.content) > 0
        }
        missing = [
            doc_type.value
            for doc_type in sorted(self.config.required_doc_types, key=lambda x: x.value)
            if doc_type not in provided_types
        ]
        if missing:
            errors.append("Отсутствуют обязательные документы: " + ", ".join(missing) + ".")

        return ValidationResult(is_valid=not errors, field_errors=errors)

    @staticmethod
    def validate_revision(command: SubmitRevisionCommand, division: Division) -> ValidationResult:
        errors: List[str] = []
        if not command.updated_stay_address.strip():
            errors.append("Адрес пребывания не может быть пустым.")
        elif not division.serves_address(command.updated_stay_address):
            errors.append("Выбранное подразделение не обслуживает указанный адрес пребывания.")
        if not command.updated_passport_series.strip() or not command.updated_passport_number.strip():
            errors.append("Серия и номер паспорта обязательны.")
        for doc in command.new_documents:
            if not doc.file_name.strip() or len(doc.content) == 0:
                errors.append("Загружаемый при доработке документ не должен быть пустым.")
                break
        return ValidationResult(is_valid=not errors, field_errors=errors)
