namespace Patentator.Domain.Enums;

public enum Role
{
    APPLICANT,
    OFFICER
}

public enum PaymentStatus
{
    PENDING,
    CONFIRMED,
    FAILED
}

public enum ApplicationStatus
{
    SUBMITTED,
    UNDER_REVIEW,
    NEEDS_REVISION,
    APPROVED,
    REJECTED
}

public enum DocumentType
{
    PASSPORT_TRANSLATION,
    MIGRATION_CARD,
    MEDICAL_CERTIFICATE,
    LANGUAGE_CERTIFICATE,
    NDFL_RECEIPT
}

public enum TypoRequestStatus
{
    NEW,
    APPROVED,
    REJECTED
}
