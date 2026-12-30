using System.Security.Cryptography;
using System.Text;
using Patentator.Application.Interfaces;
using Patentator.Application.Models;
using Patentator.Domain.Entities;
using Patentator.Domain.Enums;

namespace Patentator.Application.Services;

public class AuthService(IPatentRepository repo)
{
    public const string DemoSmsCode = "123456";

    public static string NormalizePhone(string phone) =>
        phone.Trim()
            .Replace(" ", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .Replace("(", string.Empty, StringComparison.Ordinal)
            .Replace(")", string.Empty, StringComparison.Ordinal);

    public static string HashToken(string rawToken)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(rawToken));
        return Convert.ToHexStringLower(bytes);
    }

    public async Task<SmsRequestResult> RequestSmsCodeAsync(string phone, CancellationToken ct = default)
    {
        var normalized = NormalizePhone(phone);
        if (string.IsNullOrEmpty(normalized) || normalized.Length < 5)
        {
            return new SmsRequestResult(false, "Укажите корректный номер телефона.", "VALIDATION");
        }

        var now = DateTime.UtcNow;
        var existingUser = await repo.FindUserByPhoneAsync(normalized, ct);
        var sms = new SmsConfirmation
        {
            UserId = existingUser?.Id,
            Phone = normalized,
            Code = DemoSmsCode,
            IsConfirmed = false,
            CreatedAt = now,
            ExpiresAt = now.AddMinutes(10)
        };

        await repo.SaveSmsConfirmationAsync(sms, ct);
        return new SmsRequestResult(
            true,
            $"SMS-код отправлен на {normalized}. Учебный код: {DemoSmsCode}.");
    }

    public async Task<AuthResult> RegisterAsync(RegisterProfileCommand command, CancellationToken ct = default)
    {
        var phone = NormalizePhone(command.Phone);
        if (string.IsNullOrEmpty(phone))
        {
            return new AuthResult(false, ErrorMessage: "Укажите номер телефона.", ErrorCode: "VALIDATION");
        }

        if (await repo.FindUserByPhoneAsync(phone, ct) is not null)
        {
            return new AuthResult(false, ErrorMessage: "Пользователь с таким телефоном уже зарегистрирован.", ErrorCode: "CONFLICT");
        }

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        if (command.BirthDate > today)
        {
            return new AuthResult(false, ErrorMessage: "Дата рождения не может быть в будущем.", ErrorCode: "VALIDATION");
        }

        if (command.EntryDate > today)
        {
            return new AuthResult(false, ErrorMessage: "Дата въезда не может быть в будущем.", ErrorCode: "VALIDATION");
        }

        if (string.IsNullOrWhiteSpace(command.FullName) || string.IsNullOrWhiteSpace(command.Citizenship))
        {
            return new AuthResult(false, ErrorMessage: "Заполните ФИО и гражданство.", ErrorCode: "VALIDATION");
        }

        var now = DateTime.UtcNow;
        var code = (command.SmsCode ?? string.Empty).Trim();
        var sms = await repo.GetLatestSmsForPhoneAsync(phone, ct);
        if (sms is null || !sms.Verify(code, now))
        {
            return new AuthResult(false, ErrorMessage: "Сначала запросите SMS-код. Код неверен, уже использован или просрочен.", ErrorCode: "VALIDATION");
        }

        var user = new User
        {
            Phone = phone,
            Role = Role.APPLICANT,
            DivisionId = null,
            FullName = command.FullName.Trim(),
            BirthDate = command.BirthDate,
            Citizenship = command.Citizenship.Trim(),
            PassportSeries = command.PassportSeries.Trim(),
            PassportNumber = command.PassportNumber.Trim(),
            IsHqs = command.IsHqs,
            IsHqsFamily = command.IsHqsFamily,
            IsResettlement = command.IsResettlement,
            IsResettlementFamily = command.IsResettlementFamily,
            EntryDate = command.EntryDate,
            StayAddress = command.StayAddress.Trim(),
            RegisteredAt = now
        };

        var saveResult = await repo.RegisterUserWithSmsAtomicallyAsync(user, sms, ct);
        if (!saveResult.IsSuccess)
        {
            return new AuthResult(
                false,
                ErrorMessage: saveResult.ErrorMessage,
                ErrorCode: saveResult.IsConflict ? "CONFLICT" : "INTERNAL");
        }

        return await IssueSessionAsync(user, ct);
    }

    public async Task<AuthResult> LoginAsync(string phone, string smsCode, CancellationToken ct = default)
    {
        var normalized = NormalizePhone(phone);
        var user = await repo.FindUserByPhoneAsync(normalized, ct);
        if (user is null)
        {
            return new AuthResult(false, ErrorMessage: "Пользователь не найден. Сначала зарегистрируйтесь.", ErrorCode: "UNAUTHORIZED");
        }

        var sms = await VerifySmsAsync(normalized, smsCode, ct);
        if (sms is null)
        {
            return new AuthResult(false, ErrorMessage: "Сначала запросите SMS-код. Код неверен, уже использован или просрочен.", ErrorCode: "UNAUTHORIZED");
        }

        if (!sms.UserId.HasValue)
        {
            sms.AttachToUser(user.Id);
            await repo.SaveSmsConfirmationAsync(sms, ct);
        }

        return await IssueSessionAsync(user, ct);
    }

    public async Task LogoutAsync(string sessionToken, CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(sessionToken))
        {
            await repo.DeleteSessionAsync(HashToken(sessionToken), ct);
        }
    }

    public async Task<AuthResult> RequireAnyUserAsync(string sessionToken, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(sessionToken))
        {
            return new AuthResult(false, ErrorMessage: "Требуется авторизация.", ErrorCode: "UNAUTHORIZED");
        }

        var session = await repo.GetSessionAsync(HashToken(sessionToken), ct);
        if (session is null || !session.IsValid(DateTime.UtcNow))
        {
            return new AuthResult(false, ErrorMessage: "Сеанс недействителен или истек.", ErrorCode: "UNAUTHORIZED");
        }

        return new AuthResult(true, session.UserId, session.Role, sessionToken);
    }

    public async Task<AuthResult> RequireRoleAsync(string sessionToken, Role expectedRole, CancellationToken ct = default)
    {
        var auth = await RequireAnyUserAsync(sessionToken, ct);
        if (!auth.IsSuccess)
        {
            return auth;
        }

        if (auth.Role != expectedRole)
        {
            return new AuthResult(false, ErrorMessage: "Недостаточно прав для выполнения операции.", ErrorCode: "FORBIDDEN");
        }

        return auth;
    }

    public Task<AuthResult> RequireApplicantAsync(string sessionToken, CancellationToken ct = default) =>
        RequireRoleAsync(sessionToken, Role.APPLICANT, ct);

    public Task<AuthResult> RequireOfficerAsync(string sessionToken, CancellationToken ct = default) =>
        RequireRoleAsync(sessionToken, Role.OFFICER, ct);

    public async Task<User?> GetCurrentUserAsync(string sessionToken, CancellationToken ct = default)
    {
        var auth = await RequireAnyUserAsync(sessionToken, ct);
        if (!auth.IsSuccess || !auth.UserId.HasValue)
        {
            return null;
        }

        return await repo.FindUserByIdAsync(auth.UserId.Value, ct);
    }

    private async Task<SmsConfirmation?> VerifySmsAsync(string phone, string smsCode, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var code = (smsCode ?? string.Empty).Trim();
        var latest = await repo.GetLatestSmsForPhoneAsync(phone, ct);
        if (latest is null || !latest.Verify(code, now))
        {
            return null;
        }

        var confirmed = await repo.TryConfirmSmsAsync(latest, ct);
        return confirmed ? latest : null;
    }

    private async Task<AuthResult> IssueSessionAsync(User user, CancellationToken ct)
    {
        var rawToken = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24))
            .Replace('+', '-')
            .Replace('/', '_')
            .TrimEnd('=');

        var session = new Session
        {
            TokenHash = HashToken(rawToken),
            UserId = user.Id,
            Role = user.Role,
            ExpiresAt = DateTime.UtcNow.AddHours(12)
        };

        await repo.SaveSessionAsync(session, ct);
        return new AuthResult(true, user.Id, user.Role, rawToken);
    }
}
