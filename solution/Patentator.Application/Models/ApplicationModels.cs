using Patentator.Domain.Entities;
using Patentator.Domain.Enums;
using Patentator.Domain.Models;

namespace Patentator.Application.Models;

public class AuthenticationException(string message) : UnauthorizedAccessException(message);

public sealed record GatewaySessionInfo(
    string ExternalTxId,
    int PaymentId,
    int ApplicantId,
    decimal Amount,
    PaymentStatus Status,
    string ReceiptNumber,
    DateTime? PaidAt);

public sealed record RegisterProfileCommand(
    string Phone,
    string SmsCode,
    string FullName,
    DateOnly BirthDate,
    string Citizenship,
    string PassportSeries,
    string PassportNumber,
    bool IsHqs,
    bool IsHqsFamily,
    bool IsResettlement,
    bool IsResettlementFamily,
    DateOnly EntryDate,
    string StayAddress);

public sealed record SmsRequestResult(
    bool IsSuccess,
    string Message,
    string ErrorCode = "");

public sealed record AuthResult(
    bool IsSuccess,
    int? UserId = null,
    Role? Role = null,
    string SessionToken = "",
    string ErrorMessage = "",
    string ErrorCode = "");

public sealed record AccessCheckView(
    bool IsApplicable,
    string RefusalReason,
    DateOnly EntryDate,
    DateOnly DueDate,
    bool IsOverdue,
    int SubmissionDeadlineDays,
    int PickupDeadlineDays,
    bool HasUsablePayment,
    IReadOnlyList<RequiredDocumentInfo> RequiredDocuments);

public sealed record PaymentInitiationResult(
    bool IsSuccess,
    int? PaymentId = null,
    string ExternalTxId = "",
    string PaymentUrl = "",
    string ErrorMessage = "",
    string ErrorCode = "");

public sealed record PaymentRegistrationResult(
    bool IsSuccess,
    int? PaymentId = null,
    string PaymentStatus = "",
    string ReceiptNumber = "",
    string ReceiptFileUrl = "",
    string ErrorMessage = "",
    string ErrorCode = "");

public sealed record SubmitResult(
    bool IsSuccess,
    int? ApplicationId = null,
    DateOnly? DueDate = null,
    string Status = "",
    bool IsOverdue = false,
    string ErrorMessage = "",
    string ErrorCode = "");

public sealed record ReviewResult(
    bool IsSuccess,
    string NewStatus = "",
    string Message = "",
    string ErrorCode = "");

public sealed record DecisionResult(
    bool IsSuccess,
    int? PatentId = null,
    string Status = "",
    bool IsPickupOverdue = false,
    string Message = "",
    string ErrorCode = "");

public sealed record TypoResult(
    bool IsSuccess,
    int? TypoId = null,
    string Message = "",
    string ErrorCode = "");

public sealed record ApplicationSummaryView(
    int ApplicationId,
    string ApplicantFullName,
    string Citizenship,
    DateOnly EntryDate,
    DateOnly SubmissionDeadline,
    bool IsOverdue,
    string Status,
    DateTime SubmittedAt);

public sealed record ApplicationCardView(
    PatentApplication Application,
    User ApplicantProfile,
    NdflPayment Payment,
    IReadOnlyList<ApplicationDocument> Documents,
    IReadOnlyList<StatusHistory> History,
    IReadOnlyList<RevisionRequest> RevisionRequests,
    Patent? Patent = null);

public sealed record ApplicantApplicationItemView(
    PatentApplication Application,
    IReadOnlyList<ApplicationDocument> Documents,
    IReadOnlyList<StatusHistory> History,
    IReadOnlyList<RevisionRequest> RevisionRequests,
    Patent? Patent = null);

public sealed record PatentDetailsView(
    Patent Patent,
    bool CanReportTypo,
    IReadOnlyList<TypoCorrectionRequest> TypoRequests);

public sealed record PublicRulesSummaryView(
    decimal NdflMonthlyRate,
    int MaxPaidMonths,
    int SubmissionDeadlineDays,
    int PickupDeadlineDays);
