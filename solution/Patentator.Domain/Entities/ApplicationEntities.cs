using Patentator.Domain.Enums;
using Patentator.Domain.Models;

namespace Patentator.Domain.Entities;

public class NdflPayment
{
    public int Id { get; set; }
    public int ApplicantId { get; set; }
    public decimal Amount { get; set; }
    public int PaidMonthsCount { get; set; }
    public string ExternalTxId { get; set; } = string.Empty;
    public string ReceiptNumber { get; set; } = string.Empty;
    public string ReceiptFileUrl { get; set; } = string.Empty;
    public PaymentStatus PaymentStatus { get; set; }
    public DateTime? PaymentDate { get; set; }
    public int? ActiveApplicationId { get; set; }
    public byte[] ReceiptContent { get; set; } = [];

    public static NdflPayment CreatePending(int applicantId, decimal amount, int paidMonthsCount) =>
        new()
        {
            ApplicantId = applicantId,
            Amount = amount,
            PaidMonthsCount = paidMonthsCount,
            ExternalTxId = string.Empty,
            ReceiptNumber = string.Empty,
            ReceiptFileUrl = string.Empty,
            PaymentStatus = PaymentStatus.PENDING,
            PaymentDate = null,
            ActiveApplicationId = null,
            ReceiptContent = []
        };

    public void AttachExternalTx(string externalTxId)
    {
        ExternalTxId = externalTxId.Trim();
    }

    public void MarkConfirmed(
        string receiptNumber,
        string receiptFileUrl,
        DateTime paymentDate,
        byte[]? receiptContent = null)
    {
        // Idempotent: re-confirming an already confirmed payment preserves existing active application binding.
        if (PaymentStatus == PaymentStatus.CONFIRMED)
        {
            return;
        }

        ReceiptNumber = receiptNumber.Trim();
        ReceiptFileUrl = receiptFileUrl.Trim();
        PaymentDate = paymentDate;
        ReceiptContent = receiptContent ?? [];
        PaymentStatus = PaymentStatus.CONFIRMED;
    }

    public void MarkFailed()
    {
        if (PaymentStatus == PaymentStatus.CONFIRMED)
        {
            return;
        }

        PaymentStatus = PaymentStatus.FAILED;
    }

    public bool IsAvailableForApplication(int applicantId) =>
        ApplicantId == applicantId &&
        PaymentStatus == PaymentStatus.CONFIRMED &&
        !ActiveApplicationId.HasValue;

    public void BindToApplication(int applicationId)
    {
        if (ActiveApplicationId.HasValue && ActiveApplicationId.Value != applicationId)
        {
            throw new InvalidOperationException("Платеж НДФЛ уже используется другим заявлением.");
        }

        ActiveApplicationId = applicationId;
    }

    public void ReleaseLockOnReject(int applicationId)
    {
        if (ActiveApplicationId == applicationId)
        {
            ActiveApplicationId = null;
        }
    }
}

public class ApplicationDocument
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    public int? RevisionRequestId { get; set; }
    public DocumentType DocType { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string FileUrl { get; set; } = string.Empty;
    public bool IsVerified { get; set; }
    public DateTime UploadedAt { get; set; }
    public byte[] FileContent { get; set; } = [];

    public void MarkVerified(bool verified)
    {
        IsVerified = verified;
    }
}

public class RevisionRequest
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    public int OfficerId { get; set; }
    public string RequiredChanges { get; set; } = string.Empty;
    public bool IsResolved { get; set; }
    public DateTime RequestedAt { get; set; }
    public DateTime? ResolvedAt { get; set; }

    public void MarkResolved(DateTime now)
    {
        IsResolved = true;
        ResolvedAt = now;
    }
}

public class StatusHistory
{
    public int Id { get; set; }
    public int ApplicationId { get; set; }
    public int InitiatorId { get; set; }
    public ApplicationStatus? PreviousStatus { get; set; }
    public ApplicationStatus NewStatus { get; set; }
    public string Comment { get; set; } = string.Empty;
    public DateTime ChangedAt { get; set; }
}

public class ChangeBundle
{
    public required PatentApplication Application { get; init; }
    public NdflPayment? UpdatedPayment { get; init; }
    public List<ApplicationDocument> Documents { get; init; } = [];
    public StatusHistory? HistoryRecord { get; init; }
    public RevisionRequest? RevisionRequest { get; init; }
    public Patent? GeneratedPatent { get; init; }
    public ApplicationStatus? ExpectedStatus { get; init; }
    public int? ExpectedOfficerId { get; init; }
}

public class PatentApplication
{
    public int Id { get; set; }
    public int ApplicantId { get; set; }
    public int? OfficerId { get; set; }
    public int NdflPaymentId { get; set; }
    public int DivisionId { get; set; }
    public string DivisionType { get; set; } = string.Empty;
    public string DivisionAddress { get; set; } = string.Empty;
    public DateOnly EntryDate { get; set; }
    public string StayAddress { get; set; } = string.Empty;
    public string PassportSeries { get; set; } = string.Empty;
    public string PassportNumber { get; set; } = string.Empty;
    public DateOnly SubmissionDeadline { get; set; }
    public ApplicationStatus CurrentStatus { get; set; }
    public bool IsOverdue { get; set; }
    public string DecisionComment { get; set; } = string.Empty;
    public DateTime SubmittedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public static ChangeBundle CreateSubmitted(
        int applicantId,
        SubmitApplicationCommand command,
        Division division,
        NdflPayment ndflPayment,
        DeadlineInfo deadlineInfo,
        DateTime now)
    {
        var comment = "Заявление подано заявителем и поставлено в очередь подразделения.";
        if (deadlineInfo.IsOverdue)
        {
            comment += " Зафиксировано нарушение срока подачи (п. 6.2).";
        }

        var app = new PatentApplication
        {
            ApplicantId = applicantId,
            OfficerId = null,
            NdflPaymentId = ndflPayment.Id,
            DivisionId = division.Id,
            DivisionType = division.DivisionType,
            DivisionAddress = division.Address,
            EntryDate = command.EntryDate,
            StayAddress = command.StayAddress.Trim(),
            PassportSeries = command.PassportSeries.Trim(),
            PassportNumber = command.PassportNumber.Trim(),
            SubmissionDeadline = deadlineInfo.DueDate,
            CurrentStatus = ApplicationStatus.SUBMITTED,
            IsOverdue = deadlineInfo.IsOverdue,
            DecisionComment = string.Empty,
            SubmittedAt = now,
            UpdatedAt = now
        };

        var docs = command.Documents.Select(doc => new ApplicationDocument
        {
            DocType = doc.DocType,
            FileName = doc.FileName,
            FileUrl = string.Empty,
            IsVerified = false,
            UploadedAt = now,
            FileContent = doc.Content
        }).ToList();

        var history = new StatusHistory
        {
            InitiatorId = applicantId,
            PreviousStatus = null,
            NewStatus = ApplicationStatus.SUBMITTED,
            Comment = comment,
            ChangedAt = now
        };

        return new ChangeBundle
        {
            Application = app,
            UpdatedPayment = ndflPayment,
            Documents = docs,
            HistoryRecord = history
        };
    }

    public ChangeBundle StartReview(int officerId, DateTime now)
    {
        if (CurrentStatus != ApplicationStatus.SUBMITTED)
        {
            throw new InvalidOperationException("Взять на проверку можно только заявление в статусе SUBMITTED.");
        }

        var prev = CurrentStatus;
        OfficerId = officerId;
        CurrentStatus = ApplicationStatus.UNDER_REVIEW;
        UpdatedAt = now;

        return new ChangeBundle
        {
            Application = this,
            HistoryRecord = new StatusHistory
            {
                ApplicationId = Id,
                InitiatorId = officerId,
                PreviousStatus = prev,
                NewStatus = ApplicationStatus.UNDER_REVIEW,
                Comment = "Инспектор принял заявление к рассмотрению.",
                ChangedAt = now
            },
            ExpectedStatus = prev
        };
    }

    public ChangeBundle RequestRevision(int officerId, string instructions, DateTime now)
    {
        if (CurrentStatus != ApplicationStatus.UNDER_REVIEW)
        {
            throw new InvalidOperationException("Запросить доработку можно только на этапе рассмотрения.");
        }

        RequireAssignedOfficer(officerId);
        var prev = CurrentStatus;
        var cleanInstructions = instructions.Trim();
        CurrentStatus = ApplicationStatus.NEEDS_REVISION;
        DecisionComment = cleanInstructions;
        UpdatedAt = now;

        return new ChangeBundle
        {
            Application = this,
            RevisionRequest = new RevisionRequest
            {
                ApplicationId = Id,
                OfficerId = officerId,
                RequiredChanges = cleanInstructions,
                IsResolved = false,
                RequestedAt = now
            },
            HistoryRecord = new StatusHistory
            {
                ApplicationId = Id,
                InitiatorId = officerId,
                PreviousStatus = prev,
                NewStatus = ApplicationStatus.NEEDS_REVISION,
                Comment = $"Запрошена доработка: {cleanInstructions}",
                ChangedAt = now
            },
            ExpectedStatus = prev,
            ExpectedOfficerId = officerId
        };
    }

    public bool HasRevisionChanges(SubmitRevisionCommand command)
    {
        var (hasDataChanges, hasNewDocuments) = GetRevisionChanges(command);
        return hasDataChanges || hasNewDocuments;
    }

    private static List<NewDocument> GetValidRevisionDocuments(SubmitRevisionCommand command) =>
        (command.NewDocuments ?? [])
            .Where(doc => !string.IsNullOrWhiteSpace(doc.FileName) && doc.Content.Length > 0)
            .ToList();

    private (bool HasDataChanges, bool HasNewDocuments) GetRevisionChanges(SubmitRevisionCommand command)
    {
        var hasDataChanges =
            DivisionId != command.UpdatedDivisionId ||
            EntryDate != command.UpdatedEntryDate ||
            !string.Equals((StayAddress ?? string.Empty).Trim(), (command.UpdatedStayAddress ?? string.Empty).Trim(), StringComparison.Ordinal) ||
            !string.Equals((PassportSeries ?? string.Empty).Trim(), (command.UpdatedPassportSeries ?? string.Empty).Trim(), StringComparison.Ordinal) ||
            !string.Equals((PassportNumber ?? string.Empty).Trim(), (command.UpdatedPassportNumber ?? string.Empty).Trim(), StringComparison.Ordinal);

        var hasNewDocuments = GetValidRevisionDocuments(command).Count > 0;

        return (hasDataChanges, hasNewDocuments);
    }

    public ChangeBundle ResubmitWithRevision(
        RevisionRequest revisionRequest,
        SubmitRevisionCommand command,
        Division division,
        DeadlineInfo deadlineInfo,
        DateTime now)
    {
        if (CurrentStatus != ApplicationStatus.NEEDS_REVISION)
        {
            throw new InvalidOperationException("Повторная подача доступна только для заявлений в статусе NEEDS_REVISION.");
        }

        var validDocs = GetValidRevisionDocuments(command);
        var (hasDataChanges, hasNewDocuments) = GetRevisionChanges(command);
        var defaultNote = (hasDataChanges, hasNewDocuments) switch
        {
            (true, true) => "Обновлены анкетные данные и приложены исправленные документы.",
            (true, false) => "Обновлены анкетные данные.",
            (false, true) => "Приложены исправленные документы.",
            _ => throw new InvalidOperationException("Внесите изменения в анкету или приложите новые документы перед повторной отправкой.")
        };

        var prev = CurrentStatus;
        OfficerId = null;
        DivisionId = division.Id;
        DivisionType = division.DivisionType;
        DivisionAddress = division.Address;
        EntryDate = command.UpdatedEntryDate;
        StayAddress = (command.UpdatedStayAddress ?? string.Empty).Trim();
        PassportSeries = (command.UpdatedPassportSeries ?? string.Empty).Trim();
        PassportNumber = (command.UpdatedPassportNumber ?? string.Empty).Trim();
        SubmissionDeadline = deadlineInfo.DueDate;
        IsOverdue = deadlineInfo.IsOverdue;
        DecisionComment = string.Empty;
        CurrentStatus = ApplicationStatus.SUBMITTED;
        UpdatedAt = now;

        revisionRequest.MarkResolved(now);

        var docs = validDocs.Select(doc => new ApplicationDocument
        {
            ApplicationId = Id,
            RevisionRequestId = revisionRequest.Id,
            DocType = doc.DocType,
            FileName = doc.FileName,
            FileUrl = string.Empty,
            IsVerified = false,
            UploadedAt = now,
            FileContent = doc.Content
        }).ToList();

        var note = string.IsNullOrWhiteSpace(command.ApplicantComment)
            ? defaultNote
            : command.ApplicantComment.Trim();

        return new ChangeBundle
        {
            Application = this,
            Documents = docs,
            RevisionRequest = revisionRequest,
            HistoryRecord = new StatusHistory
            {
                ApplicationId = Id,
                InitiatorId = ApplicantId,
                PreviousStatus = prev,
                NewStatus = ApplicationStatus.SUBMITTED,
                Comment = $"Повторная подача после доработки: {note}",
                ChangedAt = now
            },
            ExpectedStatus = prev
        };
    }

    public ChangeBundle Approve(int officerId, Patent patent, DateTime now)
    {
        if (CurrentStatus != ApplicationStatus.UNDER_REVIEW)
        {
            throw new InvalidOperationException("Одобрить можно только заявление в статусе UNDER_REVIEW.");
        }

        RequireAssignedOfficer(officerId);
        var prev = CurrentStatus;
        CurrentStatus = ApplicationStatus.APPROVED;
        DecisionComment = $"Одобрено. Оформлен патент {patent.Series} {patent.Number}.";
        UpdatedAt = now;

        return new ChangeBundle
        {
            Application = this,
            GeneratedPatent = patent,
            HistoryRecord = new StatusHistory
            {
                ApplicationId = Id,
                InitiatorId = officerId,
                PreviousStatus = prev,
                NewStatus = ApplicationStatus.APPROVED,
                Comment = DecisionComment,
                ChangedAt = now
            },
            ExpectedStatus = prev,
            ExpectedOfficerId = officerId
        };
    }

    public ChangeBundle Reject(int officerId, string reason, NdflPayment ndflPayment, DateTime now)
    {
        if (CurrentStatus != ApplicationStatus.UNDER_REVIEW)
        {
            throw new InvalidOperationException("Отклонить можно только заявление в статусе UNDER_REVIEW.");
        }

        RequireAssignedOfficer(officerId);
        var prev = CurrentStatus;
        var cleanReason = reason.Trim();
        CurrentStatus = ApplicationStatus.REJECTED;
        DecisionComment = cleanReason;
        UpdatedAt = now;

        if (Id > 0)
        {
            ndflPayment.ReleaseLockOnReject(Id);
        }

        return new ChangeBundle
        {
            Application = this,
            UpdatedPayment = ndflPayment,
            HistoryRecord = new StatusHistory
            {
                ApplicationId = Id,
                InitiatorId = officerId,
                PreviousStatus = prev,
                NewStatus = ApplicationStatus.REJECTED,
                Comment = $"Отказано: {cleanReason}. Блокировка платежа снята для повторной подачи.",
                ChangedAt = now
            },
            ExpectedStatus = prev,
            ExpectedOfficerId = officerId
        };
    }

    private void RequireAssignedOfficer(int officerId)
    {
        if (!OfficerId.HasValue || OfficerId.Value != officerId)
        {
            throw new InvalidOperationException("Решение может принять только назначенный инспектор.");
        }
    }
}
