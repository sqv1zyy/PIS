using System.Text.RegularExpressions;
using Patentator.Domain.Enums;
using Patentator.Domain.Models;

namespace Patentator.Domain.Entities;

public class Division
{
    public int Id { get; set; }
    public string DivisionType { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public string ServicedTerritory { get; set; } = string.Empty;
    public string ServicedCities { get; set; } = string.Empty;
    public string ServicedDistricts { get; set; } = string.Empty;
    public string PatentSeries { get; set; } = string.Empty;
    public string PatentTerritory { get; set; } = string.Empty;

    public bool ServesAddress(string stayAddress)
    {
        if (string.IsNullOrWhiteSpace(stayAddress))
        {
            return false;
        }

        var normalizedAddress = stayAddress.Trim().ToLowerInvariant();
        var cities = SplitTokens(ServicedCities);
        if (cities.Count == 0)
        {
            return false;
        }

        var cityMatch = cities.Any(city => ContainsWholeTerm(normalizedAddress, city));
        if (!cityMatch)
        {
            return false;
        }

        if (normalizedAddress.Contains("район", StringComparison.Ordinal) ||
            normalizedAddress.Contains(" р-н", StringComparison.Ordinal))
        {
            var districts = SplitTokens(ServicedDistricts);
            if (districts.Count > 0 && !districts.Any(district => ContainsWholeTerm(normalizedAddress, district)))
            {
                return false;
            }
        }

        return true;
    }

    private static List<string> SplitTokens(string raw) =>
        raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => x.ToLowerInvariant())
            .Where(x => x.Length > 0)
            .ToList();

    private static bool ContainsWholeTerm(string text, string term)
    {
        var pattern = $@"(?<!\p{{L}}){Regex.Escape(term)}(?!\p{{L}})";
        return Regex.IsMatch(text, pattern, RegexOptions.CultureInvariant);
    }
}

public class User
{
    public int Id { get; set; }
    public string Phone { get; set; } = string.Empty;
    public Role Role { get; set; }
    public int? DivisionId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public DateOnly BirthDate { get; set; }
    public string Citizenship { get; set; } = string.Empty;
    public string PassportSeries { get; set; } = string.Empty;
    public string PassportNumber { get; set; } = string.Empty;
    public bool IsHqs { get; set; }
    public bool IsHqsFamily { get; set; }
    public bool IsResettlement { get; set; }
    public bool IsResettlementFamily { get; set; }
    public DateOnly EntryDate { get; set; }
    public string StayAddress { get; set; } = string.Empty;
    public DateTime RegisteredAt { get; set; }

    public bool IsEligibleForPatent(PatentRulesConfig config)
    {
        if (!config.EligibleCitizenships.Contains(Citizenship))
        {
            return false;
        }

        if (IsHqs || IsHqsFamily)
        {
            return false;
        }

        if (IsResettlement || IsResettlementFamily)
        {
            return false;
        }

        return true;
    }

    public bool IsEntryWithin30Days(DateOnly currentDate, PatentRulesConfig config) =>
        currentDate <= EntryDate.AddDays(config.SubmissionDeadlineDays);

    public bool BelongsToDivision(int divisionId) =>
        DivisionId.HasValue && DivisionId.Value == divisionId;
}

public class Session
{
    public string TokenHash { get; set; } = string.Empty;
    public int UserId { get; set; }
    public Role Role { get; set; }
    public DateTime ExpiresAt { get; set; }

    public bool IsValid(DateTime now) => now < ExpiresAt;
}

public class SmsConfirmation
{
    public int Id { get; set; }
    // Nullable: SMS code is requested prior to user registration.
    public int? UserId { get; set; }
    public string Phone { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public bool IsConfirmed { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? ConfirmedAt { get; set; }

    public bool Verify(string code, DateTime now)
    {
        if (IsConfirmed || now > ExpiresAt)
        {
            return false;
        }

        if (!string.Equals(Code, code, StringComparison.Ordinal))
        {
            return false;
        }

        IsConfirmed = true;
        ConfirmedAt = now;
        return true;
    }

    public void AttachToUser(int userId)
    {
        UserId = userId;
    }
}
