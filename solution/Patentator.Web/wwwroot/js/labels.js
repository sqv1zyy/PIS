const APPLICATION_STATUS_LABELS = {
  SUBMITTED: "Подано",
  UNDER_REVIEW: "На рассмотрении",
  NEEDS_REVISION: "Требуется доработка",
  APPROVED: "Одобрено",
  REJECTED: "Отказано",
};

const PAYMENT_STATUS_LABELS = {
  PENDING: "Ожидает оплаты",
  CONFIRMED: "Подтверждён",
  FAILED: "Отклонён",
};

const TYPO_STATUS_LABELS = {
  NEW: "Новое",
  APPROVED: "Одобрено",
  REJECTED: "Отклонено",
};

const DOC_TYPE_LABELS = {
  PASSPORT_TRANSLATION: "Нотариальный перевод паспорта",
  MIGRATION_CARD: "Миграционная карта",
  MEDICAL_CERTIFICATE: "Медицинская справка",
  LANGUAGE_CERTIFICATE: "Сертификат о знании русского языка",
  NDFL_RECEIPT: "Квитанция об уплате аванса НДФЛ",
};

const TYPO_FIELD_LABELS = {
  full_name: "ФИО",
  birth_date: "Дата рождения",
  citizenship: "Гражданство",
  passport_data: "Паспортные данные",
  territory: "Территория действия",
};

export function translateStatus(status, kind = "application") {
  if (!status) return "";
  if (kind === "payment") return PAYMENT_STATUS_LABELS[status] || status;
  if (kind === "typo") return TYPO_STATUS_LABELS[status] || status;
  return (
    APPLICATION_STATUS_LABELS[status] ||
    PAYMENT_STATUS_LABELS[status] ||
    TYPO_STATUS_LABELS[status] ||
    status
  );
}

export function translateDocType(docType) {
  return DOC_TYPE_LABELS[docType] || docType || "";
}

export function translateTypoField(fieldName) {
  return TYPO_FIELD_LABELS[fieldName] || fieldName || "";
}

export function formatDateTimeRu(isoValue) {
  if (!isoValue) return "";
  const dt = new Date(isoValue);
  if (Number.isNaN(dt.getTime())) return String(isoValue);
  return dt.toLocaleString("ru-RU", {
    day: "2-digit",
    month: "2-digit",
    year: "numeric",
    hour: "2-digit",
    minute: "2-digit",
  });
}

export function formatDateRu(dateValue) {
  if (!dateValue) return "";
  const parts = String(dateValue).split("-");
  if (parts.length === 3) {
    return `${parts[2]}.${parts[1]}.${parts[0]}`;
  }
  return String(dateValue);
}
