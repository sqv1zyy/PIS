using Patentator.Domain.Enums;

namespace Patentator.Infrastructure.Persistence.Records;

public class GatewayPaymentRecord
{
    public string ExternalTxId { get; set; } = string.Empty;
    public int PaymentId { get; set; }
    public int ApplicantId { get; set; }
    public decimal Amount { get; set; }
    public PaymentStatus Status { get; set; }
    public string ReceiptNumber { get; set; } = string.Empty;
    public byte[] ReceiptContent { get; set; } = [];
    public DateTime? PaidAt { get; set; }
}

public class ConfigRuleRecord
{
    public string RuleKey { get; set; } = string.Empty;
    public string RuleValue { get; set; } = string.Empty;
}

public class ConfigEligibleCitizenshipRecord
{
    public string CountryName { get; set; } = string.Empty;
}

public class ConfigRequiredDocumentRecord
{
    public DocumentType DocType { get; set; }
    public string Label { get; set; } = string.Empty;
    public int SortOrder { get; set; }
}
