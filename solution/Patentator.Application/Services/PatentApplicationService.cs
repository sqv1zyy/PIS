using System.Globalization;
using Patentator.Application.Interfaces;
using Patentator.Application.Models;
using Patentator.Domain.Entities;
using Patentator.Domain.Enums;
using Patentator.Domain.Models;
using Patentator.Domain.Policies;

namespace Patentator.Application.Services;

public class PatentApplicationService(IPatentRepository repo, IPaymentGatewayClient gateway)
{
    public Task<IReadOnlyList<Division>> ListDivisionsAsync(CancellationToken ct = default) =>
        repo.ListDivisionsAsync(ct);

    public Task<IReadOnlyList<Division>> ListDivisionsByStayAddressAsync(string stayAddress, CancellationToken ct = default) =>
        repo.FindDivisionsByTerritoryAsync(stayAddress, ct);

    public Task<IReadOnlyList<NdflPayment>> GetApplicantPaymentsAsync(int applicantId, CancellationToken ct = default) =>
        repo.GetPaymentsByApplicantIdAsync(applicantId, ct);

    public async Task<IReadOnlyList<PaymentItemView>> GetApplicantPaymentViewsAsync(int applicantId, CancellationToken ct = default)
    {
        var payments = await repo.GetPaymentsByApplicantIdAsync(applicantId, ct);
        return payments.Select(p => MapPaymentItemView(p, applicantId)).ToList();
    }

    private static PaymentItemView MapPaymentItemView(NdflPayment p, int applicantId) =>
        new(
            p.Id,
            p.ApplicantId,
            p.Amount,
            p.PaidMonthsCount,
            p.ExternalTxId,
            p.ReceiptNumber,
            p.ReceiptFileUrl,
            p.PaymentStatus,
            p.PaymentDate,
            p.ActiveApplicationId,
            p.IsAvailableForApplication(applicantId),
            p.PaymentStatus == PaymentStatus.PENDING && !string.IsNullOrWhiteSpace(p.ExternalTxId),
            p.PaymentStatus == PaymentStatus.PENDING);

    public Task<IReadOnlyList<RequiredDocumentInfo>> GetRulesRequiredDocumentsAsync(CancellationToken ct = default) =>
        repo.ListRequiredDocumentsAsync(ct);

    public async Task<PublicRulesSummaryView> GetPublicRulesSummaryAsync(CancellationToken ct = default)
    {
        var config = await repo.GetRulesConfigAsync(ct);
        return new PublicRulesSummaryView(
            config.NdflMonthlyRate,
            config.MaxPaidMonths,
            config.SubmissionDeadlineDays,
            config.PickupDeadlineDays);
    }

    public async Task<NdflPayment?> GetPaymentReceiptForApplicantAsync(int applicantId, int paymentId, CancellationToken ct = default)
    {
        var payment = await repo.FindPaymentByIdAsync(paymentId, includeReceiptContent: true, ct);
        if (payment is null || payment.ApplicantId != applicantId || payment.ReceiptContent.Length == 0)
        {
            return null;
        }

        return payment;
    }

    public async Task<bool> PaymentExistsWithReceiptAsync(int paymentId, CancellationToken ct = default)
    {
        var payment = await repo.FindPaymentByIdAsync(paymentId, includeReceiptContent: true, ct);
        return payment is not null && payment.ReceiptContent.Length > 0;
    }

    public async Task<bool> ApplicantOwnsApplicationAsync(int applicantId, int appId, CancellationToken ct = default)
    {
        var app = await repo.GetByIdAsync(appId, ct);
        return app is not null && app.ApplicantId == applicantId;
    }

    public async Task<bool> ApplicationExistsAsync(int appId, CancellationToken ct = default) =>
        await repo.GetByIdAsync(appId, ct) is not null;

    public async Task<bool> PatentExistsAsync(int patentId, CancellationToken ct = default) =>
        await repo.GetPatentByIdAsync(patentId, ct) is not null;

    public async Task<bool> DocumentExistsAsync(int docId, CancellationToken ct = default) =>
        await repo.GetDocumentByIdAsync(docId, ct) is not null;

    public async Task<AccessCheckView> GetAccessCheckAsync(int applicantId, DateOnly? currentDate = null, CancellationToken ct = default)
    {
        var profile = await repo.FindApplicantByIdAsync(applicantId, ct)
            ?? throw new UnauthorizedAccessException("Профиль заявителя не найден.");

        var config = await repo.GetRulesConfigAsync(ct);
        var policy = new PatentRulesPolicy(config);
        var eligibility = policy.CheckEligibility(profile);
        var today = currentDate ?? DateOnly.FromDateTime(DateTime.UtcNow);
        var deadline = policy.CalculateDeadlineForUser(profile, today);
        var paymentViews = await GetApplicantPaymentViewsAsync(applicantId, ct);
        var usablePayments = paymentViews.Where(p => p.IsUsableForApplication).ToList();
        var hasUsable = usablePayments.Count > 0;
        var requiredDocs = await repo.ListRequiredDocumentsAsync(ct);

        return new AccessCheckView(
            eligibility.IsApplicable,
            eligibility.RefusalReason,
            profile.EntryDate,
            deadline.DueDate,
            deadline.IsOverdue,
            config.SubmissionDeadlineDays,
            config.PickupDeadlineDays,
            hasUsable,
            eligibility.IsApplicable,
            eligibility.IsApplicable && hasUsable,
            usablePayments,
            requiredDocs);
    }

    public async Task<PaymentInitiationResult> InitiateNdflPaymentAsync(
        int applicantId,
        InitiateNdflPaymentCommand command,
        CancellationToken ct = default)
    {
        var profile = await repo.FindApplicantByIdAsync(applicantId, ct);
        if (profile is null)
        {
            return new PaymentInitiationResult(false, ErrorMessage: "Профиль заявителя не найден.", ErrorCode: "NOT_FOUND");
        }

        var config = await repo.GetRulesConfigAsync(ct);
        var policy = new PatentRulesPolicy(config);
        var validator = new ApplicationValidator(config);

        var eligibility = policy.CheckEligibility(profile);
        if (!eligibility.IsApplicable)
        {
            return new PaymentInitiationResult(false, ErrorMessage: eligibility.RefusalReason, ErrorCode: "FORBIDDEN");
        }

        var validation = validator.ValidatePaymentInitiation(command);
        if (!validation.IsValid)
        {
            return new PaymentInitiationResult(false, ErrorMessage: string.Join("; ", validation.FieldErrors), ErrorCode: "VALIDATION");
        }

        var calculatedAmount = policy.CalculateNdflAmount(command.PaidMonthsCount);
        var payment = NdflPayment.CreatePending(applicantId, calculatedAmount, command.PaidMonthsCount);
        var saved = await repo.SaveNdflPaymentAsync(payment, ct);

        var sessionInfo = await gateway.CreatePaymentSessionAsync(saved.Id, calculatedAmount, applicantId, ct);
        saved.AttachExternalTx(sessionInfo.ExternalTxId);
        await repo.SaveNdflPaymentAsync(saved, ct);

        return new PaymentInitiationResult(
            true,
            saved.Id,
            sessionInfo.ExternalTxId,
            sessionInfo.PaymentUrl);
    }

    public async Task<PaymentRegistrationResult> ConfirmNdflPaymentAsync(
        int applicantId,
        int paymentId,
        CancellationToken ct = default)
    {
        var payment = await repo.FindPaymentByIdAsync(paymentId, includeReceiptContent: false, ct);
        if (payment is null)
        {
            return new PaymentRegistrationResult(false, ErrorMessage: "Платеж не найден.", ErrorCode: "NOT_FOUND");
        }

        if (payment.ApplicantId != applicantId)
        {
            return new PaymentRegistrationResult(false, ErrorMessage: "Доступ к платежу запрещен.", ErrorCode: "FORBIDDEN");
        }

        if (payment.PaymentStatus == PaymentStatus.CONFIRMED)
        {
            return new PaymentRegistrationResult(
                true,
                payment.Id,
                payment.PaymentStatus.ToString(),
                payment.ReceiptNumber,
                payment.ReceiptFileUrl);
        }

        if (string.IsNullOrWhiteSpace(payment.ExternalTxId))
        {
            return new PaymentRegistrationResult(false, ErrorMessage: "Платежная сессия не была создана.", ErrorCode: "CONFLICT");
        }

        var receipt = await gateway.FetchReceiptAsync(payment.ExternalTxId, ct);
        if (receipt.IsPaid && receipt.Status == PaymentStatus.CONFIRMED)
        {
            var existingByTx = await repo.FindPaymentByExternalTxIdAsync(payment.ExternalTxId, ct);
            if (existingByTx is not null && existingByTx.Id != payment.Id)
            {
                return new PaymentRegistrationResult(false, ErrorMessage: "Банковская операция уже привязана к другому платежу.", ErrorCode: "CONFLICT");
            }

            if (!string.IsNullOrWhiteSpace(receipt.ReceiptNumber))
            {
                var existingByReceipt = await repo.FindPaymentByReceiptNumberAsync(receipt.ReceiptNumber, ct);
                if (existingByReceipt is not null && existingByReceipt.Id != payment.Id)
                {
                    return new PaymentRegistrationResult(false, ErrorMessage: "Квитанция с таким номером уже зарегистрирована.", ErrorCode: "CONFLICT");
                }
            }

            payment.MarkConfirmed(
                receipt.ReceiptNumber,
                receipt.ReceiptFileUrl,
                receipt.PaidAt ?? DateTime.UtcNow,
                receipt.ReceiptContent);
            await repo.SaveNdflPaymentAsync(payment, ct);

            return new PaymentRegistrationResult(
                true,
                payment.Id,
                payment.PaymentStatus.ToString(),
                payment.ReceiptNumber,
                payment.ReceiptFileUrl);
        }

        if (receipt.Status == PaymentStatus.FAILED)
        {
            payment.MarkFailed();
            await repo.SaveNdflPaymentAsync(payment, ct);
        }

        return new PaymentRegistrationResult(
            false,
            payment.Id,
            payment.PaymentStatus.ToString(),
            ErrorMessage: receipt.ErrorMessage,
            ErrorCode: "CONFLICT");
    }

    public async Task<SubmitResult> SubmitAsync(
        int applicantId,
        SubmitApplicationCommand command,
        DateOnly? currentDate = null,
        CancellationToken ct = default)
    {
        var profile = await repo.FindApplicantByIdAsync(applicantId, ct);
        if (profile is null)
        {
            return new SubmitResult(false, ErrorMessage: "Профиль заявителя не найден.", ErrorCode: "NOT_FOUND");
        }

        var config = await repo.GetRulesConfigAsync(ct);
        var policy = new PatentRulesPolicy(config);
        var validator = new ApplicationValidator(config);

        var eligibility = policy.CheckEligibility(profile);
        if (!eligibility.IsApplicable)
        {
            return new SubmitResult(false, ErrorMessage: eligibility.RefusalReason, ErrorCode: "FORBIDDEN");
        }

        var today = currentDate ?? DateOnly.FromDateTime(DateTime.UtcNow);
        if (command.EntryDate > today)
        {
            return new SubmitResult(false, ErrorMessage: "Дата въезда не может быть позже текущей даты.", ErrorCode: "VALIDATION");
        }

        if (command.EntryDate != profile.EntryDate)
        {
            return new SubmitResult(false, ErrorMessage: "Дата въезда должна совпадать с датой в профиле заявителя.", ErrorCode: "VALIDATION");
        }

        var payment = await repo.FindUsableNdflPaymentAsync(command.PaymentId, applicantId, ct);
        if (payment is null)
        {
            return new SubmitResult(false, ErrorMessage: "Требуется свободный подтвержденный авансовый платеж НДФЛ.", ErrorCode: "CONFLICT");
        }

        var division = await repo.FindDivisionByIdAsync(command.DivisionId, ct);
        if (division is null)
        {
            return new SubmitResult(false, ErrorMessage: "Выбранное подразделение МВД или ПВС не найдено.", ErrorCode: "NOT_FOUND");
        }

        var validation = validator.Validate(command, division, today);
        if (!validation.IsValid)
        {
            return new SubmitResult(false, ErrorMessage: string.Join("; ", validation.FieldErrors), ErrorCode: "VALIDATION");
        }

        var deadlineInfo = policy.CalculateDeadlineForUser(profile, today);
        var now = DateTime.UtcNow;
        var bundle = PatentApplication.CreateSubmitted(applicantId, command, division, payment, deadlineInfo, now);

        var saveResult = await repo.SaveBundleAsync(bundle, ct);
        if (!saveResult.IsSuccess)
        {
            return new SubmitResult(
                false,
                ErrorMessage: saveResult.ErrorMessage,
                ErrorCode: saveResult.IsConflict ? "CONFLICT" : "INTERNAL");
        }

        return new SubmitResult(
            true,
            saveResult.ApplicationId,
            deadlineInfo.DueDate,
            bundle.Application.CurrentStatus.ToString(),
            deadlineInfo.IsOverdue);
    }

    public async Task<RevisionRequest?> GetOpenRevisionRequestAsync(int applicantId, int appId, CancellationToken ct = default)
    {
        var app = await repo.GetByIdAsync(appId, ct);
        if (app is null || app.ApplicantId != applicantId)
        {
            return null;
        }

        return await repo.GetOpenRevisionRequestAsync(appId, ct);
    }

    public async Task<SubmitResult> SubmitRevisionAsync(
        int applicantId,
        SubmitRevisionCommand command,
        DateOnly? currentDate = null,
        CancellationToken ct = default)
    {
        var app = await repo.GetByIdAsync(command.ApplicationId, ct);
        if (app is null)
        {
            return new SubmitResult(false, ErrorMessage: "Заявление не найдено.", ErrorCode: "NOT_FOUND");
        }

        if (app.ApplicantId != applicantId)
        {
            return new SubmitResult(false, ErrorMessage: "Доступ к заявлению запрещен.", ErrorCode: "FORBIDDEN");
        }

        if (app.CurrentStatus != ApplicationStatus.NEEDS_REVISION)
        {
            return new SubmitResult(false, ErrorMessage: "Заявление не находится в статусе доработки.", ErrorCode: "CONFLICT");
        }

        var today = currentDate ?? DateOnly.FromDateTime(DateTime.UtcNow);
        var referenceDate = DateOnly.FromDateTime(app.SubmittedAt);
        if (command.UpdatedEntryDate > today)
        {
            return new SubmitResult(false, ErrorMessage: "Дата въезда не может быть позже текущей даты.", ErrorCode: "VALIDATION");
        }

        if (command.UpdatedEntryDate > referenceDate)
        {
            return new SubmitResult(false, ErrorMessage: "Дата въезда не может быть позже даты первоначальной подачи заявления.", ErrorCode: "VALIDATION");
        }

        var division = await repo.FindDivisionByIdAsync(command.UpdatedDivisionId, ct);
        if (division is null)
        {
            return new SubmitResult(false, ErrorMessage: "Указанное подразделение не найдено.", ErrorCode: "NOT_FOUND");
        }

        var config = await repo.GetRulesConfigAsync(ct);
        var policy = new PatentRulesPolicy(config);
        var validator = new ApplicationValidator(config);

        var validation = validator.ValidateRevision(command, division, today, referenceDate, app);
        if (!validation.IsValid)
        {
            return new SubmitResult(false, ErrorMessage: string.Join("; ", validation.FieldErrors), ErrorCode: "VALIDATION");
        }

        var revisions = await repo.GetRevisionRequestsByAppIdAsync(app.Id, ct);
        var targetRevision = revisions.FirstOrDefault(r =>
            r.Id == command.RevisionRequestId &&
            r.ApplicationId == app.Id &&
            !r.IsResolved);

        if (targetRevision is null)
        {
            return new SubmitResult(false, ErrorMessage: "Указанный запрос на доработку не найден или уже закрыт.", ErrorCode: "CONFLICT");
        }

        var deadlineInfo = policy.CalculateDeadline(command.UpdatedEntryDate, referenceDate);
        var bundle = app.ResubmitWithRevision(targetRevision, command, division, deadlineInfo, DateTime.UtcNow);

        var saveResult = await repo.SaveBundleAsync(bundle, ct);
        if (!saveResult.IsSuccess)
        {
            return new SubmitResult(
                false,
                ErrorMessage: saveResult.ErrorMessage,
                ErrorCode: saveResult.IsConflict ? "CONFLICT" : "INTERNAL");
        }

        return new SubmitResult(
            true,
            saveResult.ApplicationId,
            app.SubmissionDeadline,
            app.CurrentStatus.ToString(),
            app.IsOverdue);
    }

    public async Task<IReadOnlyList<ApplicantApplicationItemView>> GetApplicantApplicationsAsync(
        int applicantId,
        CancellationToken ct = default)
    {
        var apps = await repo.GetApplicationsByApplicantIdAsync(applicantId, ct);
        var items = new List<ApplicantApplicationItemView>(apps.Count);
        foreach (var app in apps)
        {
            var docs = await repo.GetDocumentsByAppIdAsync(app.Id, false, ct);
            var history = await repo.GetHistoryByAppIdAsync(app.Id, ct);
            var revisions = await repo.GetRevisionRequestsByAppIdAsync(app.Id, ct);
            var openRevision = revisions.FirstOrDefault(r => !r.IsResolved);
            var canOpenRevision = app.CurrentStatus == ApplicationStatus.NEEDS_REVISION && openRevision is not null;
            var patent = await repo.GetPatentByApplicationIdAsync(app.Id, ct);
            items.Add(new ApplicantApplicationItemView(app, docs, history, revisions, patent, openRevision, canOpenRevision));
        }

        return items;
    }

    public async Task<ApplicationCardView?> GetApplicationCardAsync(int applicantId, int appId, CancellationToken ct = default)
    {
        var app = await repo.GetByIdAsync(appId, ct);
        if (app is null || app.ApplicantId != applicantId)
        {
            return null;
        }

        var profile = await repo.FindApplicantByIdAsync(applicantId, ct);
        var payment = await repo.FindPaymentByIdAsync(app.NdflPaymentId, false, ct);
        if (profile is null || payment is null)
        {
            return null;
        }

        var patent = await repo.GetPatentByApplicationIdAsync(appId, ct);
        return new ApplicationCardView(
            app,
            profile,
            payment,
            await repo.GetDocumentsByAppIdAsync(appId, false, ct),
            await repo.GetHistoryByAppIdAsync(appId, ct),
            await repo.GetRevisionRequestsByAppIdAsync(appId, ct),
            patent,
            CanStartReview: false,
            CanMakeDecision: false,
            CanRecordPickup: false,
            IsPatentPickedUp: patent is not null && patent.PickedUpAt.HasValue);
    }

    public async Task<IReadOnlyList<StatusHistory>?> GetApplicationHistoryAsync(
        int applicantId,
        int appId,
        CancellationToken ct = default)
    {
        var app = await repo.GetByIdAsync(appId, ct);
        if (app is null || app.ApplicantId != applicantId)
        {
            return null;
        }

        return await repo.GetHistoryByAppIdAsync(appId, ct);
    }

    public Task<IReadOnlyList<Patent>> GetApplicantPatentsAsync(int applicantId, CancellationToken ct = default) =>
        repo.GetPatentsByApplicantIdAsync(applicantId, ct);

    public async Task<PatentDetailsView?> GetPatentDetailsAsync(int applicantId, int patentId, CancellationToken ct = default)
    {
        var patent = await repo.GetPatentByIdAsync(patentId, ct);
        if (patent is null || patent.ApplicantId != applicantId)
        {
            return null;
        }

        var typos = await repo.GetTyposByPatentIdAsync(patentId, ct);
        return new PatentDetailsView(patent, true, typos);
    }

    public async Task<ApplicationDocument?> GetDocumentForApplicantAsync(int applicantId, int docId, CancellationToken ct = default)
    {
        var doc = await repo.GetDocumentByIdAsync(docId, ct);
        if (doc is null)
        {
            return null;
        }

        var app = await repo.GetByIdAsync(doc.ApplicationId, ct);
        if (app is null || app.ApplicantId != applicantId)
        {
            return null;
        }

        return doc;
    }

    public async Task<TypoResult> ReportTypoAsync(int applicantId, ReportTypoCommand command, CancellationToken ct = default)
    {
        var patent = await repo.GetPatentByIdAsync(command.PatentId, ct);
        if (patent is null)
        {
            return new TypoResult(false, Message: "Патент не найден.", ErrorCode: "NOT_FOUND");
        }

        if (patent.ApplicantId != applicantId)
        {
            return new TypoResult(false, Message: "Доступ к патенту запрещен.", ErrorCode: "FORBIDDEN");
        }

        var allowed = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["full_name"] = patent.FullName,
            ["birth_date"] = patent.BirthDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["citizenship"] = patent.Citizenship,
            ["passport_data"] = patent.PassportData,
            ["territory"] = patent.Territory
        };

        if (!allowed.TryGetValue(command.FieldName, out var currentValue))
        {
            return new TypoResult(false, Message: "Указанное поле не поддерживается.", ErrorCode: "VALIDATION");
        }

        if (string.IsNullOrWhiteSpace(command.ExpectedValue))
        {
            return new TypoResult(false, Message: "Укажите ожидаемое значение поля.", ErrorCode: "VALIDATION");
        }

        var expected = command.ExpectedValue.Trim();
        if (command.FieldName == "birth_date" &&
            !DateOnly.TryParseExact(expected, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
        {
            return new TypoResult(false, Message: "Неверный формат даты (ожидается ГГГГ-ММ-ДД).", ErrorCode: "VALIDATION");
        }

        if (string.Equals(expected, currentValue.Trim(), StringComparison.Ordinal))
        {
            return new TypoResult(false, Message: "Ожидаемое значение совпадает с текущим значением в патенте.", ErrorCode: "VALIDATION");
        }

        var req = new TypoCorrectionRequest
        {
            PatentId = patent.Id,
            ApplicantId = applicantId,
            OfficerId = null,
            FieldName = command.FieldName,
            CurrentValue = currentValue,
            ExpectedValue = expected,
            TypoDescription = command.TypoDescription.Trim(),
            Status = TypoRequestStatus.NEW,
            OfficerResponse = string.Empty,
            CreatedAt = DateTime.UtcNow
        };

        var saved = await repo.SaveTypoRequestAsync(req, ct);
        return new TypoResult(true, saved.Id, "Запрос на исправление опечатки зарегистрирован.");
    }
}
