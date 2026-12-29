using Patentator.Domain.Enums;

namespace Patentator.Domain.Models;

public sealed record PatentRulesConfig(
    IReadOnlySet<string> EligibleCitizenships,
    int SubmissionDeadlineDays,
    int PickupDeadlineDays,
    decimal NdflMonthlyRate,
    int MaxPaidMonths,
    IReadOnlySet<DocumentType> RequiredDocTypes);

public sealed record RequiredDocumentInfo(DocumentType DocType, string Label, int SortOrder);

public sealed record InitiateNdflPaymentCommand(int PaidMonthsCount);

public sealed record PaymentSessionInfo(string ExternalTxId, string PaymentUrl);

public sealed record GatewayReceiptResult(
    bool IsPaid,
    PaymentStatus Status = PaymentStatus.PENDING,
    string ReceiptNumber = "",
    string ReceiptFileUrl = "",
    byte[]? ReceiptContent = null,
    DateTime? PaidAt = null,
    string ErrorMessage = "");

public sealed record NewDocument(
    DocumentType DocType,
    string FileName,
    byte[] Content);

public sealed record SubmitApplicationCommand(
    int PaymentId,
    int DivisionId,
    DateOnly EntryDate,
    string StayAddress,
    string PassportSeries,
    string PassportNumber,
    IReadOnlyList<NewDocument> Documents);

public sealed record SubmitRevisionCommand(
    int ApplicationId,
    int RevisionRequestId,
    int UpdatedDivisionId,
    DateOnly UpdatedEntryDate,
    string UpdatedStayAddress,
    string UpdatedPassportSeries,
    string UpdatedPassportNumber,
    string ApplicantComment = "",
    IReadOnlyList<NewDocument>? NewDocuments = null);

public sealed record ReportTypoCommand(
    int PatentId,
    string FieldName,
    string ExpectedValue,
    string TypoDescription);

public sealed record DeadlineInfo(DateOnly DueDate, bool IsOverdue);

public sealed record EligibilityResult(bool IsApplicable, string RefusalReason = "");

public sealed record ValidationResult(bool IsValid, IReadOnlyList<string> FieldErrors);

public sealed record SaveResult(
    bool IsSuccess,
    int? ApplicationId = null,
    int? PatentId = null,
    string ErrorMessage = "",
    bool IsConflict = false);
