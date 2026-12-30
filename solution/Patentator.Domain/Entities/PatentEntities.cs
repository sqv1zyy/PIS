using System.Globalization;
using Patentator.Domain.Enums;

namespace Patentator.Domain.Entities;

public class Patent
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    public int ApplicantId { get; set; }
    public int IssuedOfficerId { get; set; }
    public string Series { get; set; } = string.Empty;
    public string Number { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public DateOnly BirthDate { get; set; }
    public string Citizenship { get; set; } = string.Empty;
    public string PassportData { get; set; } = string.Empty;
    public string Territory { get; set; } = string.Empty;
    public DateOnly IssueDate { get; set; }
    public DateOnly PickupDeadline { get; set; }
    public DateTime? PickedUpAt { get; set; }
    public bool IsVerifiedByApplicant { get; set; }
    public bool IsDataCorrect { get; set; }

    public bool RecordPickup(int officerId, bool verified, bool isCorrect, DateTime now)
    {
        if (PickedUpAt.HasValue)
        {
            throw new InvalidOperationException("Патент уже был выдан ранее.");
        }

        if (!verified)
        {
            throw new InvalidOperationException("Выдача возможна только после сверки данных заявителем.");
        }

        // Preserve IssuedOfficerId (approving officer); the handing-over officer is recorded in status_history.
        PickedUpAt = now;
        IsVerifiedByApplicant = true;
        IsDataCorrect = isCorrect;
        return DateOnly.FromDateTime(now) > PickupDeadline;
    }

    public void ApplyTypoCorrection(string fieldName, string expectedValue)
    {
        var cleaned = expectedValue.Trim();
        switch (fieldName)
        {
            case "full_name":
                FullName = cleaned;
                break;
            case "birth_date":
                BirthDate = DateOnly.Parse(cleaned, CultureInfo.InvariantCulture);
                break;
            case "citizenship":
                Citizenship = cleaned;
                break;
            case "passport_data":
                PassportData = cleaned;
                break;
            case "territory":
                Territory = cleaned;
                break;
            default:
                throw new ArgumentException($"Неизвестное поле патента: {fieldName}", nameof(fieldName));
        }
    }
}

public class TypoCorrectionRequest
{
    public int Id { get; set; }
    public int PatentId { get; set; }
    public int ApplicantId { get; set; }
    // Nullable until an officer reviews and resolves the typo request.
    public int? OfficerId { get; set; }
    public string FieldName { get; set; } = string.Empty;
    public string CurrentValue { get; set; } = string.Empty;
    public string ExpectedValue { get; set; } = string.Empty;
    public string TypoDescription { get; set; } = string.Empty;
    public TypoRequestStatus Status { get; set; }
    public string OfficerResponse { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime? ResolvedAt { get; set; }

    public void Resolve(int officerId, bool approved, string responseText, DateTime now)
    {
        if (Status != TypoRequestStatus.NEW)
        {
            throw new InvalidOperationException("Обращение об опечатке уже рассмотрено.");
        }

        OfficerId = officerId;
        Status = approved ? TypoRequestStatus.APPROVED : TypoRequestStatus.REJECTED;
        OfficerResponse = responseText;
        ResolvedAt = now;
    }
}
