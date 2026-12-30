using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Patentator.Application.Interfaces;
using Patentator.Domain.Entities;
using Patentator.Domain.Enums;
using Patentator.Domain.Models;
using Patentator.Infrastructure.Persistence;

namespace Patentator.Infrastructure.Repositories;

public class PatentRepository(AppDbContext db) : IPatentRepository
{
    public async Task<PatentRulesConfig> GetRulesConfigAsync(CancellationToken ct = default)
    {
        var rules = await db.ConfigRules
            .AsNoTracking()
            .ToDictionaryAsync(x => x.RuleKey, x => x.RuleValue, StringComparer.Ordinal, ct);

        string[] requiredKeys =
        [
            "submission_deadline_days",
            "pickup_deadline_days",
            "ndfl_monthly_rate",
            "max_paid_months"
        ];

        var missing = requiredKeys.Where(k => !rules.ContainsKey(k)).ToList();
        if (missing.Count > 0)
        {
            throw new InvalidOperationException($"Отсутствуют обязательные правила в БД: {string.Join(", ", missing)}");
        }

        var countries = await db.ConfigEligibleCitizenships
            .AsNoTracking()
            .Select(x => x.CountryName)
            .ToListAsync(ct);

        var docTypes = await db.ConfigRequiredDocuments
            .AsNoTracking()
            .OrderBy(x => x.SortOrder)
            .Select(x => x.DocType)
            .ToListAsync(ct);

        return new PatentRulesConfig(
            new HashSet<string>(countries, StringComparer.Ordinal),
            int.Parse(rules["submission_deadline_days"], CultureInfo.InvariantCulture),
            int.Parse(rules["pickup_deadline_days"], CultureInfo.InvariantCulture),
            decimal.Parse(rules["ndfl_monthly_rate"], CultureInfo.InvariantCulture),
            int.Parse(rules["max_paid_months"], CultureInfo.InvariantCulture),
            new HashSet<DocumentType>(docTypes));
    }

    public async Task<IReadOnlyList<RequiredDocumentInfo>> ListRequiredDocumentsAsync(CancellationToken ct = default) =>
        await db.ConfigRequiredDocuments
            .AsNoTracking()
            .OrderBy(x => x.SortOrder)
            .Select(x => new RequiredDocumentInfo(x.DocType, x.Label, x.SortOrder))
            .ToListAsync(ct);

    public async Task<IReadOnlyList<Division>> ListDivisionsAsync(CancellationToken ct = default) =>
        await db.Divisions
            .AsNoTracking()
            .OrderBy(x => x.Id)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<Division>> FindDivisionsByTerritoryAsync(string stayAddress, CancellationToken ct = default)
    {
        var divisions = await ListDivisionsAsync(ct);
        return divisions.Where(d => d.ServesAddress(stayAddress)).ToList();
    }

    public Task<Division?> FindDivisionByIdAsync(int divisionId, CancellationToken ct = default) =>
        db.Divisions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == divisionId, ct);

    public Task<User?> FindUserByPhoneAsync(string phone, CancellationToken ct = default) =>
        db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Phone == phone, ct);

    public Task<User?> FindApplicantByIdAsync(int applicantId, CancellationToken ct = default) =>
        db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == applicantId && x.Role == Role.APPLICANT, ct);

    public Task<User?> FindOfficerByIdAsync(int officerId, CancellationToken ct = default) =>
        db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == officerId && x.Role == Role.OFFICER, ct);

    public Task<User?> FindUserByIdAsync(int userId, CancellationToken ct = default) =>
        db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == userId, ct);

    public async Task<User> SaveUserAsync(User user, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            if (user.Id == 0)
            {
                db.Users.Add(user);
                await db.SaveChangesAsync(ct);
            }
            else
            {
                await db.Users
                    .Where(x => x.Id == user.Id)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(x => x.FullName, user.FullName)
                        .SetProperty(x => x.StayAddress, user.StayAddress)
                        .SetProperty(x => x.PassportSeries, user.PassportSeries)
                        .SetProperty(x => x.PassportNumber, user.PassportNumber), ct);
            }

            await tx.CommitAsync(ct);
            return user;
        }
        catch (DbUpdateException ex) when (user.Id == 0 && ex.InnerException?.Message.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase) == true)
        {
            await tx.RollbackAsync(ct);
            throw new Patentator.Application.Models.ConflictException("Пользователь с таким телефоном уже зарегистрирован.");
        }
        catch
        {
            await tx.RollbackAsync(ct);
            throw;
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    public async Task<SmsConfirmation> SaveSmsConfirmationAsync(SmsConfirmation sms, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            if (sms.Id == 0)
            {
                db.SmsConfirmations.Add(sms);
                await db.SaveChangesAsync(ct);
            }
            else
            {
                await db.SmsConfirmations
                    .Where(x => x.Id == sms.Id)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(x => x.UserId, sms.UserId)
                        .SetProperty(x => x.IsConfirmed, sms.IsConfirmed)
                        .SetProperty(x => x.ConfirmedAt, sms.ConfirmedAt), ct);
            }

            await tx.CommitAsync(ct);
            return sms;
        }
        catch
        {
            await tx.RollbackAsync(ct);
            throw;
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    public async Task<bool> TryConfirmSmsAsync(SmsConfirmation sms, CancellationToken ct = default)
    {
        var affected = await db.SmsConfirmations
            .Where(x => x.Id == sms.Id && !x.IsConfirmed)
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.UserId, sms.UserId)
                .SetProperty(x => x.IsConfirmed, true)
                .SetProperty(x => x.ConfirmedAt, sms.ConfirmedAt), ct);
        return affected == 1;
    }

    public async Task<SaveResult> RegisterUserWithSmsAtomicallyAsync(
        User user,
        SmsConfirmation sms,
        CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            db.Users.Add(user);
            await db.SaveChangesAsync(ct);

            var smsAffected = await db.SmsConfirmations
                .Where(x => x.Id == sms.Id && !x.IsConfirmed)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.UserId, user.Id)
                    .SetProperty(x => x.IsConfirmed, true)
                    .SetProperty(x => x.ConfirmedAt, sms.ConfirmedAt), ct);

            if (smsAffected != 1)
            {
                throw new InvalidOperationException("SMS-код уже использован или недоступен.");
            }

            sms.AttachToUser(user.Id);
            await tx.CommitAsync(ct);
            return new SaveResult(true);
        }
        catch (DbUpdateException ex) when (ex.InnerException?.Message.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase) == true)
        {
            await tx.RollbackAsync(ct);
            return new SaveResult(false, ErrorMessage: "Пользователь с таким телефоном уже зарегистрирован.", IsConflict: true);
        }
        catch (InvalidOperationException ex)
        {
            await tx.RollbackAsync(ct);
            return new SaveResult(false, ErrorMessage: ex.Message, IsConflict: true);
        }
        catch
        {
            await tx.RollbackAsync(ct);
            throw;
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    public Task<SmsConfirmation?> GetLatestSmsForPhoneAsync(string phone, CancellationToken ct = default) =>
        db.SmsConfirmations
            .AsNoTracking()
            .Where(x => x.Phone == phone)
            .OrderByDescending(x => x.Id)
            .FirstOrDefaultAsync(ct);

    public async Task SaveSessionAsync(Session session, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            await db.Sessions.Where(x => x.TokenHash == session.TokenHash).ExecuteDeleteAsync(ct);
            db.Sessions.Add(session);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch
        {
            await tx.RollbackAsync(ct);
            throw;
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    public Task<Session?> GetSessionAsync(string tokenHash, CancellationToken ct = default) =>
        db.Sessions.AsNoTracking().FirstOrDefaultAsync(x => x.TokenHash == tokenHash, ct);

    public async Task DeleteSessionAsync(string tokenHash, CancellationToken ct = default)
    {
        await db.Sessions.Where(x => x.TokenHash == tokenHash).ExecuteDeleteAsync(ct);
    }

    public async Task<NdflPayment> SaveNdflPaymentAsync(NdflPayment payment, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            if (payment.Id == 0)
            {
                db.NdflPayments.Add(payment);
                await db.SaveChangesAsync(ct);
            }
            else
            {
                // Never touch active_application_id here: binding/releasing is handled exclusively inside SaveBundleAsync.
                await db.NdflPayments
                    .Where(x => x.Id == payment.Id && x.PaymentStatus != PaymentStatus.CONFIRMED)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(x => x.ExternalTxId, payment.ExternalTxId)
                        .SetProperty(x => x.ReceiptNumber, payment.ReceiptNumber)
                        .SetProperty(x => x.ReceiptFileUrl, payment.ReceiptFileUrl)
                        .SetProperty(x => x.ReceiptContent, payment.ReceiptContent)
                        .SetProperty(x => x.PaymentStatus, payment.PaymentStatus)
                        .SetProperty(x => x.PaymentDate, payment.PaymentDate), ct);
            }

            await tx.CommitAsync(ct);
            return payment;
        }
        catch
        {
            await tx.RollbackAsync(ct);
            throw;
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    public async Task<NdflPayment?> FindPaymentByIdAsync(
        int paymentId,
        bool includeReceiptContent = false,
        CancellationToken ct = default)
    {
        if (includeReceiptContent)
        {
            return await db.NdflPayments.AsNoTracking().FirstOrDefaultAsync(x => x.Id == paymentId, ct);
        }

        return await db.NdflPayments
            .AsNoTracking()
            .Where(x => x.Id == paymentId)
            .Select(x => new NdflPayment
            {
                Id = x.Id,
                ApplicantId = x.ApplicantId,
                Amount = x.Amount,
                PaidMonthsCount = x.PaidMonthsCount,
                ExternalTxId = x.ExternalTxId,
                ReceiptNumber = x.ReceiptNumber,
                ReceiptFileUrl = x.ReceiptFileUrl,
                PaymentStatus = x.PaymentStatus,
                PaymentDate = x.PaymentDate,
                ActiveApplicationId = x.ActiveApplicationId,
                ReceiptContent = Array.Empty<byte>()
            })
            .FirstOrDefaultAsync(ct);
    }

    public Task<NdflPayment?> FindPaymentByExternalTxIdAsync(string externalTxId, CancellationToken ct = default) =>
        db.NdflPayments.AsNoTracking().FirstOrDefaultAsync(x => x.ExternalTxId == externalTxId, ct);

    public Task<NdflPayment?> FindPaymentByReceiptNumberAsync(string receiptNumber, CancellationToken ct = default) =>
        db.NdflPayments.AsNoTracking().FirstOrDefaultAsync(x => x.ReceiptNumber == receiptNumber, ct);

    public Task<NdflPayment?> FindUsableNdflPaymentAsync(int paymentId, int applicantId, CancellationToken ct = default) =>
        db.NdflPayments
            .AsNoTracking()
            .FirstOrDefaultAsync(x =>
                x.Id == paymentId &&
                x.ApplicantId == applicantId &&
                x.PaymentStatus == PaymentStatus.CONFIRMED &&
                x.ActiveApplicationId == null, ct);

    public async Task<IReadOnlyList<NdflPayment>> GetPaymentsByApplicantIdAsync(int applicantId, CancellationToken ct = default) =>
        await db.NdflPayments
            .AsNoTracking()
            .Where(x => x.ApplicantId == applicantId)
            .OrderByDescending(x => x.Id)
            .Select(x => new NdflPayment
            {
                Id = x.Id,
                ApplicantId = x.ApplicantId,
                Amount = x.Amount,
                PaidMonthsCount = x.PaidMonthsCount,
                ExternalTxId = x.ExternalTxId,
                ReceiptNumber = x.ReceiptNumber,
                ReceiptFileUrl = x.ReceiptFileUrl,
                PaymentStatus = x.PaymentStatus,
                PaymentDate = x.PaymentDate,
                ActiveApplicationId = x.ActiveApplicationId,
                ReceiptContent = Array.Empty<byte>()
            })
            .ToListAsync(ct);

    public Task<PatentApplication?> GetByIdAsync(int appId, CancellationToken ct = default) =>
        db.PatentApplications.AsNoTracking().FirstOrDefaultAsync(x => x.Id == appId, ct);

    public async Task<IReadOnlyList<PatentApplication>> GetApplicationsByApplicantIdAsync(int applicantId, CancellationToken ct = default) =>
        await db.PatentApplications
            .AsNoTracking()
            .Where(x => x.ApplicantId == applicantId)
            .OrderByDescending(x => x.Id)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<PatentApplication>> GetPendingQueueByDivisionAsync(int divisionId, CancellationToken ct = default) =>
        await db.PatentApplications
            .AsNoTracking()
            .Where(x => x.DivisionId == divisionId &&
                        (x.CurrentStatus == ApplicationStatus.SUBMITTED ||
                         x.CurrentStatus == ApplicationStatus.UNDER_REVIEW ||
                         x.CurrentStatus == ApplicationStatus.APPROVED))
            .OrderBy(x => x.SubmittedAt)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<ApplicationDocument>> GetDocumentsByAppIdAsync(
        int appId,
        bool includeFileContent = false,
        CancellationToken ct = default)
    {
        if (includeFileContent)
        {
            return await db.ApplicationDocuments
                .AsNoTracking()
                .Where(x => x.ApplicationId == appId)
                .OrderBy(x => x.Id)
                .ToListAsync(ct);
        }

        return await db.ApplicationDocuments
            .AsNoTracking()
            .Where(x => x.ApplicationId == appId)
            .OrderBy(x => x.Id)
            .Select(x => new ApplicationDocument
            {
                Id = x.Id,
                ApplicationId = x.ApplicationId,
                RevisionRequestId = x.RevisionRequestId,
                DocType = x.DocType,
                FileName = x.FileName,
                FileUrl = x.FileUrl,
                IsVerified = x.IsVerified,
                UploadedAt = x.UploadedAt,
                FileContent = Array.Empty<byte>()
            })
            .ToListAsync(ct);
    }

    public Task<ApplicationDocument?> GetDocumentByIdAsync(int docId, CancellationToken ct = default) =>
        db.ApplicationDocuments.AsNoTracking().FirstOrDefaultAsync(x => x.Id == docId, ct);

    public async Task<bool> UpdateDocumentVerificationIfAssignedAsync(
        ApplicationDocument doc,
        int appId,
        int officerId,
        CancellationToken ct = default)
    {
        var affected = await db.ApplicationDocuments
            .Where(x => x.Id == doc.Id &&
                        x.ApplicationId == appId &&
                        db.PatentApplications.Any(a =>
                            a.Id == appId &&
                            a.CurrentStatus == ApplicationStatus.UNDER_REVIEW &&
                            a.OfficerId == officerId))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.IsVerified, doc.IsVerified), ct);
        return affected == 1;
    }

    public async Task<IReadOnlyList<StatusHistory>> GetHistoryByAppIdAsync(int appId, CancellationToken ct = default) =>
        await db.StatusHistory
            .AsNoTracking()
            .Where(x => x.ApplicationId == appId)
            .OrderBy(x => x.Id)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<RevisionRequest>> GetRevisionRequestsByAppIdAsync(int appId, CancellationToken ct = default) =>
        await db.RevisionRequests
            .AsNoTracking()
            .Where(x => x.ApplicationId == appId)
            .OrderByDescending(x => x.Id)
            .ToListAsync(ct);

    public Task<RevisionRequest?> GetOpenRevisionRequestAsync(int appId, CancellationToken ct = default) =>
        db.RevisionRequests
            .AsNoTracking()
            .Where(x => x.ApplicationId == appId && !x.IsResolved)
            .OrderByDescending(x => x.Id)
            .FirstOrDefaultAsync(ct);

    public async Task<SaveResult> SaveBundleAsync(ChangeBundle bundle, CancellationToken ct = default)
    {
        var app = bundle.Application;
        int? patentId = null;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            if (app.Id == 0)
            {
                db.PatentApplications.Add(app);
                await db.SaveChangesAsync(ct);
            }
            else
            {
                IQueryable<PatentApplication> query = db.PatentApplications.Where(x => x.Id == app.Id);
                if (bundle.ExpectedStatus.HasValue)
                {
                    var expectedStatus = bundle.ExpectedStatus.Value;
                    query = query.Where(x => x.CurrentStatus == expectedStatus);
                }

                if (bundle.ExpectedOfficerId.HasValue)
                {
                    var expectedOfficerId = bundle.ExpectedOfficerId.Value;
                    query = query.Where(x => x.OfficerId == expectedOfficerId);
                }

                var affected = await query.ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.OfficerId, app.OfficerId)
                    .SetProperty(x => x.DivisionId, app.DivisionId)
                    .SetProperty(x => x.DivisionType, app.DivisionType)
                    .SetProperty(x => x.DivisionAddress, app.DivisionAddress)
                    .SetProperty(x => x.EntryDate, app.EntryDate)
                    .SetProperty(x => x.StayAddress, app.StayAddress)
                    .SetProperty(x => x.PassportSeries, app.PassportSeries)
                    .SetProperty(x => x.PassportNumber, app.PassportNumber)
                    .SetProperty(x => x.SubmissionDeadline, app.SubmissionDeadline)
                    .SetProperty(x => x.CurrentStatus, app.CurrentStatus)
                    .SetProperty(x => x.IsOverdue, app.IsOverdue)
                    .SetProperty(x => x.DecisionComment, app.DecisionComment)
                    .SetProperty(x => x.UpdatedAt, app.UpdatedAt), ct);

                if (affected != 1)
                {
                    throw new InvalidOperationException("Конфликт обновления: статус или назначение заявления уже изменились.");
                }
            }

            if (bundle.UpdatedPayment is not null)
            {
                var payment = bundle.UpdatedPayment;
                if (app.CurrentStatus == ApplicationStatus.SUBMITTED && !payment.ActiveApplicationId.HasValue)
                {
                    payment.BindToApplication(app.Id);
                    var bound = await db.NdflPayments
                        .Where(p => p.Id == payment.Id &&
                                    p.PaymentStatus == PaymentStatus.CONFIRMED &&
                                    p.ActiveApplicationId == null)
                        .ExecuteUpdateAsync(s => s.SetProperty(p => p.ActiveApplicationId, payment.ActiveApplicationId), ct);

                    if (bound != 1)
                    {
                        throw new InvalidOperationException("Платеж НДФЛ уже используется другим активным заявлением.");
                    }
                }
                else
                {
                    await db.NdflPayments
                        .Where(p => p.Id == payment.Id)
                        .ExecuteUpdateAsync(s => s.SetProperty(p => p.ActiveApplicationId, payment.ActiveApplicationId), ct);
                }
            }

            if (bundle.RevisionRequest is not null)
            {
                var rev = bundle.RevisionRequest;
                rev.ApplicationId = app.Id;
                if (rev.Id == 0)
                {
                    db.RevisionRequests.Add(rev);
                    await db.SaveChangesAsync(ct);
                }
                else
                {
                    var revAffected = await db.RevisionRequests
                        .Where(r => r.Id == rev.Id && r.ApplicationId == app.Id && !r.IsResolved)
                        .ExecuteUpdateAsync(s => s
                            .SetProperty(r => r.IsResolved, rev.IsResolved)
                            .SetProperty(r => r.ResolvedAt, rev.ResolvedAt), ct);

                    if (revAffected != 1)
                    {
                        throw new InvalidOperationException("Запрос на доработку уже закрыт или не принадлежит заявлению.");
                    }
                }
            }

            if (bundle.Documents.Count > 0)
            {
                foreach (var doc in bundle.Documents)
                {
                    doc.ApplicationId = app.Id;
                    if (bundle.RevisionRequest is not null && bundle.RevisionRequest.Id > 0)
                    {
                        doc.RevisionRequestId ??= bundle.RevisionRequest.Id;
                    }

                    db.ApplicationDocuments.Add(doc);
                }

                await db.SaveChangesAsync(ct);

                foreach (var doc in bundle.Documents)
                {
                    doc.FileUrl = $"/api/documents/{doc.Id}";
                }

                await db.SaveChangesAsync(ct);
            }

            if (bundle.HistoryRecord is not null)
            {
                bundle.HistoryRecord.ApplicationId = app.Id;
                db.StatusHistory.Add(bundle.HistoryRecord);
                await db.SaveChangesAsync(ct);
            }

            if (bundle.GeneratedPatent is not null)
            {
                bundle.GeneratedPatent.ApplicationId = app.Id;
                db.Patents.Add(bundle.GeneratedPatent);
                await db.SaveChangesAsync(ct);
                patentId = bundle.GeneratedPatent.Id;
            }

            await tx.CommitAsync(ct);
            return new SaveResult(true, app.Id, patentId);
        }
        catch (InvalidOperationException ex)
        {
            await tx.RollbackAsync(ct);
            return new SaveResult(false, ErrorMessage: ex.Message, IsConflict: true);
        }
        catch (Exception ex)
        {
            await tx.RollbackAsync(ct);
            return new SaveResult(false, ErrorMessage: ex.Message, IsConflict: false);
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    public Task<Patent?> GetPatentByIdAsync(int patentId, CancellationToken ct = default) =>
        db.Patents.AsNoTracking().FirstOrDefaultAsync(x => x.Id == patentId, ct);

    public Task<Patent?> GetPatentByApplicationIdAsync(int appId, CancellationToken ct = default) =>
        db.Patents.AsNoTracking().FirstOrDefaultAsync(x => x.ApplicationId == appId, ct);

    public async Task<IReadOnlyList<Patent>> GetPatentsByApplicantIdAsync(int applicantId, CancellationToken ct = default) =>
        await db.Patents
            .AsNoTracking()
            .Where(x => x.ApplicantId == applicantId)
            .OrderByDescending(x => x.Id)
            .ToListAsync(ct);

    public async Task<SaveResult> RecordPatentPickupAtomicallyAsync(
        Patent patent,
        StatusHistory history,
        CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            var affected = await db.Patents
                .Where(p => p.Id == patent.Id && p.PickedUpAt == null)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(p => p.PickedUpAt, patent.PickedUpAt)
                    .SetProperty(p => p.IsVerifiedByApplicant, patent.IsVerifiedByApplicant)
                    .SetProperty(p => p.IsDataCorrect, patent.IsDataCorrect), ct);

            if (affected != 1)
            {
                throw new InvalidOperationException("Патент уже был выдан ранее.");
            }

            db.StatusHistory.Add(history);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return new SaveResult(true, history.ApplicationId, patent.Id);
        }
        catch (InvalidOperationException ex)
        {
            await tx.RollbackAsync(ct);
            return new SaveResult(false, ErrorMessage: ex.Message, IsConflict: true);
        }
        catch (Exception ex)
        {
            await tx.RollbackAsync(ct);
            return new SaveResult(false, ErrorMessage: ex.Message, IsConflict: false);
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    public async Task<TypoCorrectionRequest> SaveTypoRequestAsync(TypoCorrectionRequest request, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            if (request.Id == 0)
            {
                db.TypoCorrectionRequests.Add(request);
                await db.SaveChangesAsync(ct);
            }
            else
            {
                await db.TypoCorrectionRequests
                    .Where(t => t.Id == request.Id)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(t => t.OfficerId, request.OfficerId)
                        .SetProperty(t => t.Status, request.Status)
                        .SetProperty(t => t.OfficerResponse, request.OfficerResponse)
                        .SetProperty(t => t.ResolvedAt, request.ResolvedAt), ct);
            }

            await tx.CommitAsync(ct);
            return request;
        }
        catch
        {
            await tx.RollbackAsync(ct);
            throw;
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    public async Task<SaveResult> ResolveTypoAtomicallyAsync(
        Patent? patent,
        TypoCorrectionRequest typo,
        CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            if (patent is not null)
            {
                // Update only the specific field referenced by the typo request to avoid overwriting concurrent corrections.
                var targetQuery = db.Patents.Where(p => p.Id == patent.Id);
                var patentAffected = typo.FieldName switch
                {
                    "full_name" => await targetQuery.ExecuteUpdateAsync(s => s.SetProperty(p => p.FullName, patent.FullName), ct),
                    "birth_date" => await targetQuery.ExecuteUpdateAsync(s => s.SetProperty(p => p.BirthDate, patent.BirthDate), ct),
                    "citizenship" => await targetQuery.ExecuteUpdateAsync(s => s.SetProperty(p => p.Citizenship, patent.Citizenship), ct),
                    "passport_data" => await targetQuery.ExecuteUpdateAsync(s => s.SetProperty(p => p.PassportData, patent.PassportData), ct),
                    "territory" => await targetQuery.ExecuteUpdateAsync(s => s.SetProperty(p => p.Territory, patent.Territory), ct),
                    _ => throw new InvalidOperationException($"Неизвестное поле патента: {typo.FieldName}")
                };

                if (patentAffected != 1)
                {
                    throw new InvalidOperationException("Связанный патент не найден при сохранении исправления.");
                }
            }

            var affected = await db.TypoCorrectionRequests
                .Where(t => t.Id == typo.Id && t.Status == TypoRequestStatus.NEW)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(t => t.OfficerId, typo.OfficerId)
                    .SetProperty(t => t.Status, typo.Status)
                    .SetProperty(t => t.OfficerResponse, typo.OfficerResponse)
                    .SetProperty(t => t.ResolvedAt, typo.ResolvedAt), ct);

            if (affected != 1)
            {
                throw new InvalidOperationException("Обращение об опечатке уже рассмотрено.");
            }

            await tx.CommitAsync(ct);
            return new SaveResult(true, PatentId: typo.PatentId);
        }
        catch (InvalidOperationException ex)
        {
            await tx.RollbackAsync(ct);
            return new SaveResult(false, ErrorMessage: ex.Message, IsConflict: true);
        }
        catch (Exception ex)
        {
            await tx.RollbackAsync(ct);
            return new SaveResult(false, ErrorMessage: ex.Message, IsConflict: false);
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    public Task<TypoCorrectionRequest?> GetTypoByIdAsync(int typoId, CancellationToken ct = default) =>
        db.TypoCorrectionRequests.AsNoTracking().FirstOrDefaultAsync(x => x.Id == typoId, ct);

    public async Task<IReadOnlyList<TypoCorrectionRequest>> GetTyposByPatentIdAsync(int patentId, CancellationToken ct = default) =>
        await db.TypoCorrectionRequests
            .AsNoTracking()
            .Where(x => x.PatentId == patentId)
            .OrderByDescending(x => x.Id)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<TypoCorrectionRequest>> GetOpenTyposByDivisionAsync(int divisionId, CancellationToken ct = default) =>
        await (
            from t in db.TypoCorrectionRequests.AsNoTracking()
            join p in db.Patents.AsNoTracking() on t.PatentId equals p.Id
            join a in db.PatentApplications.AsNoTracking() on p.ApplicationId equals a.Id
            where a.DivisionId == divisionId && t.Status == TypoRequestStatus.NEW
            orderby t.Id descending
            select t
        ).ToListAsync(ct);
}
