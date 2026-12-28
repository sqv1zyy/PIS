using System.ComponentModel.DataAnnotations;
using Patentator.Domain.Enums;

namespace Patentator.Web.Models;

public sealed class RequestSmsDto
{
    [Required]
    public string Phone { get; set; } = string.Empty;
}

public sealed class RegisterDto
{
    [Required]
    public string Phone { get; set; } = string.Empty;
    [Required]
    public string SmsCode { get; set; } = string.Empty;
    [Required]
    public string FullName { get; set; } = string.Empty;
    [Required]
    public DateOnly? BirthDate { get; set; }
    [Required]
    public string Citizenship { get; set; } = string.Empty;
    [Required]
    public string PassportSeries { get; set; } = string.Empty;
    [Required]
    public string PassportNumber { get; set; } = string.Empty;
    public bool IsHqs { get; set; }
    public bool IsHqsFamily { get; set; }
    public bool IsResettlement { get; set; }
    public bool IsResettlementFamily { get; set; }
    [Required]
    public DateOnly? EntryDate { get; set; }
    [Required]
    public string StayAddress { get; set; } = string.Empty;
}

public sealed class LoginDto
{
    [Required]
    public string Phone { get; set; } = string.Empty;
    [Required]
    public string SmsCode { get; set; } = string.Empty;
}

public sealed class InitiatePaymentDto
{
    [Required]
    public int? PaidMonthsCount { get; set; }
}

public sealed class BankCompletionDto
{
    [Required]
    public bool? Approved { get; set; }
}

public sealed class DocumentUploadDto
{
    [Required]
    public DocumentType? DocType { get; set; }
    [Required]
    public string FileName { get; set; } = string.Empty;
    public string ContentBase64 { get; set; } = string.Empty;
}

public sealed class SubmitApplicationDto
{
    [Required]
    public int? PaymentId { get; set; }
    [Required]
    public int? DivisionId { get; set; }
    [Required]
    public DateOnly? EntryDate { get; set; }
    [Required]
    public string StayAddress { get; set; } = string.Empty;
    [Required]
    public string PassportSeries { get; set; } = string.Empty;
    [Required]
    public string PassportNumber { get; set; } = string.Empty;
    public List<DocumentUploadDto> Documents { get; set; } = [];
}

public sealed class SubmitRevisionDto
{
    [Required]
    public int? RevisionRequestId { get; set; }
    [Required]
    public int? UpdatedDivisionId { get; set; }
    [Required]
    public DateOnly? UpdatedEntryDate { get; set; }
    [Required]
    public string UpdatedStayAddress { get; set; } = string.Empty;
    [Required]
    public string UpdatedPassportSeries { get; set; } = string.Empty;
    [Required]
    public string UpdatedPassportNumber { get; set; } = string.Empty;
    public string ApplicantComment { get; set; } = string.Empty;
    public List<DocumentUploadDto> NewDocuments { get; set; } = [];
}

public sealed class ReportTypoDto
{
    [Required]
    public int? PatentId { get; set; }
    [Required]
    public string FieldName { get; set; } = string.Empty;
    [Required]
    public string ExpectedValue { get; set; } = string.Empty;
    public string TypoDescription { get; set; } = string.Empty;
}

public sealed class DocumentVerificationDto
{
    [Required]
    public bool? IsVerified { get; set; }
}

public sealed class ApplicationDecisionDto
{
    [Required]
    public string Decision { get; set; } = string.Empty;
    public string Comment { get; set; } = string.Empty;
}

public sealed class PatentPickupDto
{
    [Required]
    public bool? IsVerifiedByApplicant { get; set; }
    [Required]
    public bool? IsDataCorrect { get; set; }
}

public sealed class TypoResolutionDto
{
    [Required]
    public bool? IsApproved { get; set; }
    public string Comment { get; set; } = string.Empty;
}
