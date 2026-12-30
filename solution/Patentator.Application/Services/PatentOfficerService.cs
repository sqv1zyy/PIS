using Patentator.Application.Interfaces;
using Patentator.Application.Models;
using Patentator.Domain.Entities;
using Patentator.Domain.Enums;
using Patentator.Domain.Policies;

namespace Patentator.Application.Services;

public class PatentOfficerService(IPatentRepository repo)
{
    private async Task<User> RequireOfficerDivisionAsync(int officerId, CancellationToken ct)
    {
        var officer = await repo.FindOfficerByIdAsync(officerId, ct);
        if (officer is null || !officer.DivisionId.HasValue)
        {
            throw new UnauthorizedAccessException("Профиль инспектора не найден или не привязан к подразделению.");
        }

        return officer;
    }

    public async Task<IReadOnlyList<ApplicationSummaryView>> GetPendingQueueAsync(int officerId, CancellationToken ct = default)
    {
        var officer = await RequireOfficerDivisionAsync(officerId, ct);
        var apps = await repo.GetPendingQueueByDivisionAsync(officer.DivisionId!.Value, ct);

        var views = new List<ApplicationSummaryView>(apps.Count);
        foreach (var app in apps)
        {
            var applicant = await repo.FindApplicantByIdAsync(app.ApplicantId, ct);
            views.Add(new ApplicationSummaryView(
                app.Id,
                applicant?.FullName ?? $"Заявитель #{app.ApplicantId}",
                applicant?.Citizenship ?? string.Empty,
                app.EntryDate,
                app.SubmissionDeadline,
                app.IsOverdue,
                app.CurrentStatus.ToString(),
                app.SubmittedAt));
        }

        return views;
    }

    public async Task<ApplicationCardView?> GetApplicationDetailsAsync(int officerId, int appId, CancellationToken ct = default)
    {
        var officer = await RequireOfficerDivisionAsync(officerId, ct);
        var app = await repo.GetByIdAsync(appId, ct);
        if (app is null || app.DivisionId != officer.DivisionId!.Value)
        {
            return null;
        }

        var applicant = await repo.FindApplicantByIdAsync(app.ApplicantId, ct);
        var payment = await repo.FindPaymentByIdAsync(app.NdflPaymentId, false, ct);
        if (applicant is null || payment is null)
        {
            return null;
        }

        var patent = await repo.GetPatentByApplicationIdAsync(appId, ct);
        var isPickedUp = patent is not null && patent.PickedUpAt.HasValue;
        var canVerify = app.CurrentStatus == ApplicationStatus.UNDER_REVIEW && app.OfficerId == officerId;
        return new ApplicationCardView(
            app,
            applicant,
            payment,
            await repo.GetDocumentsByAppIdAsync(appId, false, ct),
            await repo.GetHistoryByAppIdAsync(appId, ct),
            await repo.GetRevisionRequestsByAppIdAsync(appId, ct),
            patent,
            CanStartReview: app.CurrentStatus == ApplicationStatus.SUBMITTED,
            CanMakeDecision: canVerify,
            CanVerifyDocuments: canVerify,
            CanRecordPickup: app.CurrentStatus == ApplicationStatus.APPROVED && patent is not null && !isPickedUp,
            IsPatentPickedUp: isPickedUp);
    }

    public async Task<ApplicationDocument?> GetDocumentForOfficerAsync(int officerId, int docId, CancellationToken ct = default)
    {
        var officer = await RequireOfficerDivisionAsync(officerId, ct);
        var doc = await repo.GetDocumentByIdAsync(docId, ct);
        if (doc is null)
        {
            return null;
        }

        var app = await repo.GetByIdAsync(doc.ApplicationId, ct);
        if (app is null || app.DivisionId != officer.DivisionId!.Value)
        {
            return null;
        }

        return doc;
    }

    public async Task<NdflPayment?> GetPaymentReceiptForOfficerAsync(int officerId, int paymentId, CancellationToken ct = default)
    {
        var officer = await RequireOfficerDivisionAsync(officerId, ct);
        var payment = await repo.FindPaymentByIdAsync(paymentId, includeReceiptContent: true, ct);
        if (payment is null || payment.ReceiptContent.Length == 0)
        {
            return null;
        }

        var apps = await repo.GetApplicationsByApplicantIdAsync(payment.ApplicantId, ct);
        var allowed = apps.Any(a => a.DivisionId == officer.DivisionId!.Value && a.NdflPaymentId == payment.Id);
        return allowed ? payment : null;
    }

    public async Task<ReviewResult> StartReviewAsync(int officerId, int appId, CancellationToken ct = default)
    {
        var officer = await RequireOfficerDivisionAsync(officerId, ct);
        var app = await repo.GetByIdAsync(appId, ct);
        if (app is null)
        {
            return new ReviewResult(false, Message: "Заявление не найдено.", ErrorCode: "NOT_FOUND");
        }

        if (app.DivisionId != officer.DivisionId!.Value)
        {
            return new ReviewResult(false, Message: "Заявление относится к другому подразделению.", ErrorCode: "FORBIDDEN");
        }

        ChangeBundle bundle;
        try
        {
            bundle = app.StartReview(officerId, DateTime.UtcNow);
        }
        catch (InvalidOperationException ex)
        {
            return new ReviewResult(false, Message: ex.Message, ErrorCode: "CONFLICT");
        }

        var saveResult = await repo.SaveBundleAsync(bundle, ct);
        if (!saveResult.IsSuccess)
        {
            return new ReviewResult(false, Message: saveResult.ErrorMessage, ErrorCode: saveResult.IsConflict ? "CONFLICT" : "INTERNAL");
        }

        return new ReviewResult(true, app.CurrentStatus.ToString(), "Заявление взято в работу.");
    }

    public async Task<ReviewResult> SetDocumentVerificationAsync(int officerId, int docId, bool isVerified, CancellationToken ct = default)
    {
        var officer = await RequireOfficerDivisionAsync(officerId, ct);
        var doc = await repo.GetDocumentByIdAsync(docId, ct);
        if (doc is null)
        {
            return new ReviewResult(false, Message: "Документ не найден.", ErrorCode: "NOT_FOUND");
        }

        var app = await repo.GetByIdAsync(doc.ApplicationId, ct);
        if (app is null)
        {
            return new ReviewResult(false, Message: "Связанное заявление не найдено.", ErrorCode: "NOT_FOUND");
        }

        if (app.DivisionId != officer.DivisionId!.Value)
        {
            return new ReviewResult(false, Message: "Документ относится к другому подразделению.", ErrorCode: "FORBIDDEN");
        }

        if (app.CurrentStatus != ApplicationStatus.UNDER_REVIEW)
        {
            return new ReviewResult(false, Message: "Проверять документы можно только для заявления на рассмотрении.", ErrorCode: "CONFLICT");
        }

        if (!app.OfficerId.HasValue || app.OfficerId.Value != officerId)
        {
            return new ReviewResult(false, Message: "Проверять документы может только назначенный инспектор.", ErrorCode: "FORBIDDEN");
        }

        doc.MarkVerified(isVerified);
        var updated = await repo.UpdateDocumentVerificationIfAssignedAsync(doc, app.Id, officerId, ct);
        if (!updated)
        {
            return new ReviewResult(false, Message: "Статус или назначение заявления изменились; обновите карточку.", ErrorCode: "CONFLICT");
        }

        var msg = isVerified ? "Документ отмечен как проверенный." : "Отметка проверки снята.";
        return new ReviewResult(true, app.CurrentStatus.ToString(), msg);
    }

    public async Task<ReviewResult> RequestRevisionAsync(int officerId, int appId, string instructions, CancellationToken ct = default)
    {
        var officer = await RequireOfficerDivisionAsync(officerId, ct);
        var app = await repo.GetByIdAsync(appId, ct);
        if (app is null)
        {
            return new ReviewResult(false, Message: "Заявление не найдено.", ErrorCode: "NOT_FOUND");
        }

        if (app.DivisionId != officer.DivisionId!.Value)
        {
            return new ReviewResult(false, Message: "Заявление относится к другому подразделению.", ErrorCode: "FORBIDDEN");
        }

        if (string.IsNullOrWhiteSpace(instructions))
        {
            return new ReviewResult(false, Message: "Укажите замечания для доработки.", ErrorCode: "VALIDATION");
        }

        if (app.CurrentStatus != ApplicationStatus.UNDER_REVIEW)
        {
            return new ReviewResult(false, Message: "Запросить доработку можно только на этапе рассмотрения.", ErrorCode: "CONFLICT");
        }

        if (!app.OfficerId.HasValue || app.OfficerId.Value != officerId)
        {
            return new ReviewResult(false, Message: "Решение может принять только назначенный инспектор.", ErrorCode: "FORBIDDEN");
        }

        ChangeBundle bundle;
        try
        {
            bundle = app.RequestRevision(officerId, instructions, DateTime.UtcNow);
        }
        catch (InvalidOperationException ex)
        {
            return new ReviewResult(false, Message: ex.Message, ErrorCode: "CONFLICT");
        }

        var saveResult = await repo.SaveBundleAsync(bundle, ct);
        if (!saveResult.IsSuccess)
        {
            return new ReviewResult(false, Message: saveResult.ErrorMessage, ErrorCode: saveResult.IsConflict ? "CONFLICT" : "INTERNAL");
        }

        return new ReviewResult(true, app.CurrentStatus.ToString(), "Заявление возвращено заявителю на доработку.");
    }

    public async Task<DecisionResult> ApproveAsync(
        int officerId,
        int appId,
        DateOnly? currentDate = null,
        CancellationToken ct = default)
    {
        var officer = await RequireOfficerDivisionAsync(officerId, ct);
        var app = await repo.GetByIdAsync(appId, ct);
        if (app is null)
        {
            return new DecisionResult(false, Message: "Заявление не найдено.", ErrorCode: "NOT_FOUND");
        }

        if (app.DivisionId != officer.DivisionId!.Value)
        {
            return new DecisionResult(false, Message: "Заявление относится к другому подразделению.", ErrorCode: "FORBIDDEN");
        }

        if (app.CurrentStatus != ApplicationStatus.UNDER_REVIEW)
        {
            return new DecisionResult(false, Message: "Одобрить можно только заявление в статусе UNDER_REVIEW.", ErrorCode: "CONFLICT");
        }

        if (!app.OfficerId.HasValue || app.OfficerId.Value != officerId)
        {
            return new DecisionResult(false, Message: "Решение может принять только назначенный инспектор.", ErrorCode: "FORBIDDEN");
        }

        var applicant = await repo.FindApplicantByIdAsync(app.ApplicantId, ct);
        if (applicant is null)
        {
            return new DecisionResult(false, Message: "Профиль заявителя не найден.", ErrorCode: "NOT_FOUND");
        }

        var division = await repo.FindDivisionByIdAsync(app.DivisionId, ct);
        if (division is null)
        {
            return new DecisionResult(false, Message: "Подразделение не найдено.", ErrorCode: "NOT_FOUND");
        }

        var config = await repo.GetRulesConfigAsync(ct);
        var policy = new PatentRulesPolicy(config);
        var issueDate = currentDate ?? DateOnly.FromDateTime(DateTime.UtcNow);
        var pickupDeadline = policy.CalculatePatentPickupDeadline(app.EntryDate);

        var patent = new Patent
        {
            ApplicationId = app.Id,
            ApplicantId = applicant.Id,
            IssuedOfficerId = officerId,
            Series = division.PatentSeries,
            Number = (1_000_000 + app.Id).ToString("D7"),
            FullName = applicant.FullName,
            BirthDate = applicant.BirthDate,
            Citizenship = applicant.Citizenship,
            PassportData = $"{app.PassportSeries} {app.PassportNumber}",
            Territory = division.PatentTerritory,
            IssueDate = issueDate,
            PickupDeadline = pickupDeadline
        };

        ChangeBundle bundle;
        try
        {
            bundle = app.Approve(officerId, patent, DateTime.UtcNow);
        }
        catch (InvalidOperationException ex)
        {
            return new DecisionResult(false, Message: ex.Message, ErrorCode: "CONFLICT");
        }

        var saveResult = await repo.SaveBundleAsync(bundle, ct);
        if (!saveResult.IsSuccess)
        {
            return new DecisionResult(false, Message: saveResult.ErrorMessage, ErrorCode: saveResult.IsConflict ? "CONFLICT" : "INTERNAL");
        }

        return new DecisionResult(
            true,
            saveResult.PatentId,
            app.CurrentStatus.ToString(),
            Message: $"Одобрено. Сформирован патент {patent.Series} {patent.Number}, срок явки до {pickupDeadline:yyyy-MM-dd}.");
    }

    public async Task<DecisionResult> RejectAsync(int officerId, int appId, string reason, CancellationToken ct = default)
    {
        var officer = await RequireOfficerDivisionAsync(officerId, ct);
        var app = await repo.GetByIdAsync(appId, ct);
        if (app is null)
        {
            return new DecisionResult(false, Message: "Заявление не найдено.", ErrorCode: "NOT_FOUND");
        }

        if (app.DivisionId != officer.DivisionId!.Value)
        {
            return new DecisionResult(false, Message: "Заявление относится к другому подразделению.", ErrorCode: "FORBIDDEN");
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            return new DecisionResult(false, Message: "Укажите причину отказа.", ErrorCode: "VALIDATION");
        }

        if (app.CurrentStatus != ApplicationStatus.UNDER_REVIEW)
        {
            return new DecisionResult(false, Message: "Отклонить можно только заявление в статусе UNDER_REVIEW.", ErrorCode: "CONFLICT");
        }

        if (!app.OfficerId.HasValue || app.OfficerId.Value != officerId)
        {
            return new DecisionResult(false, Message: "Решение может принять только назначенный инспектор.", ErrorCode: "FORBIDDEN");
        }

        var payment = await repo.FindPaymentByIdAsync(app.NdflPaymentId, false, ct);
        if (payment is null)
        {
            return new DecisionResult(false, Message: "Связанный платеж НДФЛ не найден.", ErrorCode: "NOT_FOUND");
        }

        ChangeBundle bundle;
        try
        {
            bundle = app.Reject(officerId, reason, payment, DateTime.UtcNow);
        }
        catch (InvalidOperationException ex)
        {
            return new DecisionResult(false, Message: ex.Message, ErrorCode: "CONFLICT");
        }

        var saveResult = await repo.SaveBundleAsync(bundle, ct);
        if (!saveResult.IsSuccess)
        {
            return new DecisionResult(false, Message: saveResult.ErrorMessage, ErrorCode: saveResult.IsConflict ? "CONFLICT" : "INTERNAL");
        }

        return new DecisionResult(true, Status: app.CurrentStatus.ToString(), Message: "По заявлению вынесен отказ. Блокировка платежа снята.");
    }

    public async Task<DecisionResult> RecordPatentPickupAsync(
        int officerId,
        int patentId,
        bool isVerifiedByApplicant,
        bool isDataCorrect,
        DateTime? currentDateTime = null,
        CancellationToken ct = default)
    {
        var officer = await RequireOfficerDivisionAsync(officerId, ct);
        var patent = await repo.GetPatentByIdAsync(patentId, ct);
        if (patent is null)
        {
            return new DecisionResult(false, Message: "Патент не найден.", ErrorCode: "NOT_FOUND");
        }

        var app = await repo.GetByIdAsync(patent.ApplicationId, ct);
        if (app is null || app.DivisionId != officer.DivisionId!.Value)
        {
            return new DecisionResult(false, Message: "Патент относится к другому подразделению.", ErrorCode: "FORBIDDEN");
        }

        var now = currentDateTime ?? DateTime.UtcNow;
        bool isOverdue;
        try
        {
            isOverdue = patent.RecordPickup(officerId, isVerifiedByApplicant, isDataCorrect, now);
        }
        catch (InvalidOperationException ex)
        {
            return new DecisionResult(false, Message: ex.Message, ErrorCode: "CONFLICT");
        }

        var comment = $"Очная выдача патента {patent.Series} {patent.Number} зафиксирована. " +
                      $"Сверка заявителем: да, данные корректны: {(isDataCorrect ? "да" : "нет")}.";
        if (isOverdue)
        {
            comment += $" Зафиксировано превышение срока явки ({patent.PickupDeadline:yyyy-MM-dd}).";
        }

        var history = new StatusHistory
        {
            ApplicationId = app.Id,
            InitiatorId = officerId,
            PreviousStatus = app.CurrentStatus,
            NewStatus = app.CurrentStatus,
            Comment = comment,
            ChangedAt = now
        };

        var saveResult = await repo.RecordPatentPickupAtomicallyAsync(patent, history, ct);
        if (!saveResult.IsSuccess)
        {
            return new DecisionResult(false, Message: saveResult.ErrorMessage, ErrorCode: saveResult.IsConflict ? "CONFLICT" : "INTERNAL");
        }

        return new DecisionResult(true, patent.Id, "PICKED_UP", isOverdue, comment);
    }

    public async Task<IReadOnlyList<TypoCorrectionRequest>> GetOpenTypoRequestsAsync(int officerId, CancellationToken ct = default)
    {
        var officer = await RequireOfficerDivisionAsync(officerId, ct);
        return await repo.GetOpenTyposByDivisionAsync(officer.DivisionId!.Value, ct);
    }

    public async Task<TypoResult> ResolveTypoAsync(
        int officerId,
        int typoId,
        bool isApproved,
        string comment,
        CancellationToken ct = default)
    {
        var officer = await RequireOfficerDivisionAsync(officerId, ct);
        var typo = await repo.GetTypoByIdAsync(typoId, ct);
        if (typo is null)
        {
            return new TypoResult(false, Message: "Обращение об опечатке не найдено.", ErrorCode: "NOT_FOUND");
        }

        if (typo.Status != TypoRequestStatus.NEW)
        {
            return new TypoResult(false, Message: "Обращение об опечатке уже рассмотрено.", ErrorCode: "CONFLICT");
        }

        var patent = await repo.GetPatentByIdAsync(typo.PatentId, ct);
        if (patent is null)
        {
            return new TypoResult(false, Message: "Связанный патент не найден.", ErrorCode: "NOT_FOUND");
        }

        var app = await repo.GetByIdAsync(patent.ApplicationId, ct);
        if (app is null || app.DivisionId != officer.DivisionId!.Value)
        {
            return new TypoResult(false, Message: "Патент относится к другому подразделению.", ErrorCode: "FORBIDDEN");
        }

        Patent? targetPatent = null;
        if (isApproved)
        {
            try
            {
                patent.ApplyTypoCorrection(typo.FieldName, typo.ExpectedValue);
            }
            catch (ArgumentException ex)
            {
                return new TypoResult(false, Message: ex.Message, ErrorCode: "VALIDATION");
            }

            targetPatent = patent;
        }

        var now = DateTime.UtcNow;
        try
        {
            typo.Resolve(officerId, isApproved, comment.Trim(), now);
        }
        catch (InvalidOperationException ex)
        {
            return new TypoResult(false, Message: ex.Message, ErrorCode: "CONFLICT");
        }

        var saveResult = await repo.ResolveTypoAtomicallyAsync(targetPatent, typo, ct);
        if (!saveResult.IsSuccess)
        {
            return new TypoResult(false, Message: saveResult.ErrorMessage, ErrorCode: saveResult.IsConflict ? "CONFLICT" : "INTERNAL");
        }

        return new TypoResult(
            true,
            typo.Id,
            isApproved ? "Исправление опечатки внесено в патент." : "Обращение отклонено.");
    }
}
