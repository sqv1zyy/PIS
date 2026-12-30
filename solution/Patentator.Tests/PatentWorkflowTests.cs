using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Patentator.Application;
using Patentator.Application.Interfaces;
using Patentator.Application.Models;
using Patentator.Application.Services;
using Patentator.Domain.Entities;
using Patentator.Domain.Enums;
using Patentator.Domain.Models;
using Patentator.Infrastructure;
using Patentator.Infrastructure.Persistence;

namespace Patentator.Tests;

public class PatentWorkflowTests
{
    private static async Task<(ServiceProvider Provider, string DbPath)> CreateTestScopeAsync(
        BankSimulationMode gatewayMode = BankSimulationMode.Approve)
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"patentator_unit_{Guid.NewGuid():N}.db");
        var services = new ServiceCollection();
        services.AddPatentInfrastructure(
            $"Data Source={dbPath}",
            new BankGatewayOptions { Mode = gatewayMode });
        services.AddPatentApplication();

        var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.MigrateAsync();
        await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = ON;");
        return (provider, dbPath);
    }

    private static void CleanupDb(string dbPath)
    {
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            var path = dbPath + suffix;
            if (File.Exists(path))
            {
                try { File.Delete(path); } catch { /* ignore */ }
            }
        }
    }

    private static List<NewDocument> MakeFullDocuments() =>
    [
        new(DocumentType.PASSPORT_TRANSLATION, "passport.pdf", "passport-bytes"u8.ToArray()),
        new(DocumentType.MIGRATION_CARD, "migration.pdf", "migration-bytes"u8.ToArray()),
        new(DocumentType.MEDICAL_CERTIFICATE, "med.pdf", "med-bytes"u8.ToArray()),
        new(DocumentType.LANGUAGE_CERTIFICATE, "lang.pdf", "lang-bytes"u8.ToArray()),
        new(DocumentType.NDFL_RECEIPT, "receipt.pdf", "receipt-bytes"u8.ToArray())
    ];

    private static async Task<int> RegisterApplicantAsync(
        AuthService auth,
        string phone,
        string citizenship = "Узбекистан",
        DateOnly? entryDate = null,
        bool isHqs = false,
        bool isHqsFamily = false,
        bool isResettlement = false,
        bool isResettlementFamily = false)
    {
        var req = await auth.RequestSmsCodeAsync(phone);
        Assert.True(req.IsSuccess, req.Message);

        var reg = await auth.RegisterAsync(new RegisterProfileCommand(
            phone,
            AuthService.DemoSmsCode,
            "Рахимов Алишер Бахтиерович",
            new DateOnly(1994, 3, 15),
            citizenship,
            "FA",
            "1234567",
            isHqs,
            isHqsFamily,
            isResettlement,
            isResettlementFamily,
            entryDate ?? DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-5),
            "г. Тюмень, Центральный район, ул. Ленина, д. 1"));

        Assert.True(reg.IsSuccess, reg.ErrorMessage);
        Assert.NotNull(reg.UserId);
        return reg.UserId!.Value;
    }

    private static async Task<int> LoginOfficerAsync(AuthService auth, string phone)
    {
        var req = await auth.RequestSmsCodeAsync(phone);
        Assert.True(req.IsSuccess, req.Message);
        var res = await auth.LoginAsync(phone, AuthService.DemoSmsCode);
        Assert.True(res.IsSuccess, res.ErrorMessage);
        return res.UserId!.Value;
    }

    private static async Task<int> PayNdflAsync(
        PatentApplicationService appService,
        IPaymentGatewayClient gateway,
        IPatentRepository repo,
        int applicantId,
        int months = 1)
    {
        var init = await appService.InitiateNdflPaymentAsync(applicantId, new InitiateNdflPaymentCommand(months));
        Assert.True(init.IsSuccess, init.ErrorMessage);

        var completion = await gateway.ProcessSessionAsync(init.ExternalTxId, applicantId);
        Assert.Equal(BankCompletionStatus.Completed, completion.Status);
        Assert.Equal(PaymentStatus.CONFIRMED, completion.Session!.Status);
        var confirm = await appService.ConfirmNdflPaymentAsync(applicantId, init.PaymentId!.Value);
        Assert.True(confirm.IsSuccess, confirm.ErrorMessage);
        Assert.Equal("CONFIRMED", confirm.PaymentStatus);

        var stored = await repo.FindPaymentByIdAsync(init.PaymentId.Value, includeReceiptContent: true);
        Assert.NotNull(stored);
        Assert.Equal(6500m * months, stored!.Amount);
        Assert.NotEmpty(stored.ReceiptContent);
        Assert.NotNull(await repo.FindPaymentByReceiptNumberAsync(stored.ReceiptNumber));
        Assert.NotNull(await repo.FindPaymentByExternalTxIdAsync(stored.ExternalTxId));

        return init.PaymentId.Value;
    }

    [Fact]
    public async Task FullCycle_WithRevision_DocVerification_Pickup_And_Typo_Works()
    {
        var (provider, dbPath) = await CreateTestScopeAsync();
        try
        {
            using var scope = provider.CreateScope();
            var repo = scope.ServiceProvider.GetRequiredService<IPatentRepository>();
            var gateway = scope.ServiceProvider.GetRequiredService<IPaymentGatewayClient>();
            var auth = scope.ServiceProvider.GetRequiredService<AuthService>();
            var appService = scope.ServiceProvider.GetRequiredService<PatentApplicationService>();
            var officerService = scope.ServiceProvider.GetRequiredService<PatentOfficerService>();

            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var entryDate = today.AddDays(-5);
            var applicantId = await RegisterApplicantAsync(auth, "+79991112233", entryDate: entryDate);
            var officer1Id = await LoginOfficerAsync(auth, "+79001110001");
            var officer2Id = await LoginOfficerAsync(auth, "+79001110002");

            var paymentId = await PayNdflAsync(appService, gateway, repo, applicantId, months: 2);

            var div1 = await repo.FindDivisionByIdAsync(1);
            Assert.NotNull(div1);
            Assert.False(div1!.ServesAddress("Москва, Центральный район"));
            Assert.True(div1.ServesAddress("г. Тюмень, Центральный район, ул. Ленина, д. 1"));

            // Division 2 serves Tobolsk even when address contains "район" (districts are scoped to Tyumen only).
            var div2 = await repo.FindDivisionByIdAsync(2);
            Assert.NotNull(div2);
            Assert.True(div2!.ServesAddress("г. Тобольск, 7-й район, д. 10"));
            Assert.False(div2.ServesAddress("г. Тюмень, Советский район, д. 1"));

            var badDiv = await appService.SubmitAsync(applicantId, new SubmitApplicationCommand(
                paymentId, 1, entryDate, "г. Москва, Центральный район, д. 1", "FA", "1234567", MakeFullDocuments()), today);
            Assert.False(badDiv.IsSuccess);

            var submit = await appService.SubmitAsync(applicantId, new SubmitApplicationCommand(
                paymentId, 1, entryDate, "г. Тюмень, Центральный район, ул. Ленина, д. 1", "FA", "1234567", MakeFullDocuments()), today);
            Assert.True(submit.IsSuccess, submit.ErrorMessage);
            var appId = submit.ApplicationId!.Value;

            Assert.Single(await officerService.GetPendingQueueAsync(officer1Id));
            Assert.Empty(await officerService.GetPendingQueueAsync(officer2Id));

            // Idempotent re-confirmation keeps ActiveApplicationId locked.
            var reconfirm = await appService.ConfirmNdflPaymentAsync(applicantId, paymentId);
            Assert.True(reconfirm.IsSuccess);
            var lockedPayment = await repo.FindPaymentByIdAsync(paymentId);
            Assert.Equal(appId, lockedPayment!.ActiveApplicationId);

            Assert.True((await officerService.StartReviewAsync(officer1Id, appId)).IsSuccess);
            Assert.False((await officerService.ApproveAsync(officer2Id, appId, today)).IsSuccess);
            Assert.False((await officerService.RejectAsync(officer2Id, appId, "Чужая заявка")).IsSuccess);

            var docs = await repo.GetDocumentsByAppIdAsync(appId);
            // Another officer cannot verify documents of an application assigned to officer1.
            var wrongOfficerDoc = await officerService.SetDocumentVerificationAsync(officer2Id, docs[0].Id, true);
            Assert.False(wrongOfficerDoc.IsSuccess);
            Assert.Equal("FORBIDDEN", wrongOfficerDoc.ErrorCode);

            Assert.True((await officerService.SetDocumentVerificationAsync(officer1Id, docs[0].Id, true)).IsSuccess);
            var updatedDoc = await repo.GetDocumentByIdAsync(docs[0].Id);
            Assert.True(updatedDoc!.IsVerified);

            Assert.True((await officerService.RequestRevisionAsync(officer1Id, appId, "Нужен перевод паспорта и адрес ПВС")).IsSuccess);
            // Documents cannot be verified while application is in NEEDS_REVISION.
            var revDocAttempt = await officerService.SetDocumentVerificationAsync(officer1Id, docs[0].Id, false);
            Assert.False(revDocAttempt.IsSuccess);
            Assert.Equal("CONFLICT", revDocAttempt.ErrorCode);
            var openRev = await appService.GetOpenRevisionRequestAsync(applicantId, appId);
            Assert.NotNull(openRev);

            // Wrong revisionRequestId must fail.
            var wrongRev = await appService.SubmitRevisionAsync(applicantId, new SubmitRevisionCommand(
                appId, openRev!.Id + 999, 2, entryDate, "г. Тюмень, ул. 50 лет Октября, д. 63", "FB", "7654321"), today);
            Assert.False(wrongRev.IsSuccess);

            var validRev = await appService.SubmitRevisionAsync(applicantId, new SubmitRevisionCommand(
                appId,
                openRev.Id,
                2,
                entryDate,
                "г. Тюмень, ул. 50 лет Октября, д. 63",
                "FB",
                "7654321",
                "Исправил",
                [new(DocumentType.PASSPORT_TRANSLATION, "passport_v2.pdf", "v2"u8.ToArray())]), today);
            Assert.True(validRev.IsSuccess, validRev.ErrorMessage);

            var afterRev = await repo.GetByIdAsync(appId);
            Assert.Null(afterRev!.OfficerId);
            Assert.Equal(ApplicationStatus.SUBMITTED, afterRev.CurrentStatus);

            Assert.True((await officerService.StartReviewAsync(officer2Id, appId)).IsSuccess);
            var approved = await officerService.ApproveAsync(officer2Id, appId, today);
            Assert.True(approved.IsSuccess, approved.Message);
            var patentId = approved.PatentId!.Value;

            var patent = await repo.GetPatentByIdAsync(patentId);
            Assert.NotNull(patent);
            Assert.Equal("72", patent!.Series);
            Assert.Equal("Тюменская область", patent.Territory);
            Assert.Equal(entryDate.AddDays(45), patent.PickupDeadline);

            Assert.False((await officerService.RecordPatentPickupAsync(officer2Id, patentId, false, true)).IsSuccess);
            Assert.True((await officerService.RecordPatentPickupAsync(officer2Id, patentId, true, false)).IsSuccess);
            Assert.False((await officerService.RecordPatentPickupAsync(officer2Id, patentId, true, true)).IsSuccess);

            // Reporting a typo with the same value as currently stored on the patent must be rejected.
            var sameTypo = await appService.ReportTypoAsync(applicantId, new ReportTypoCommand(
                patentId, "full_name", " Рахимов Алишер Бахтиерович ", "Без изменений"));
            Assert.False(sameTypo.IsSuccess);
            Assert.Equal("VALIDATION", sameTypo.ErrorCode);

            var typo = await appService.ReportTypoAsync(applicantId, new ReportTypoCommand(
                patentId, "full_name", "Рахимов Алишер Бахтиерович (испр.)", "Опечатка"));
            Assert.True(typo.IsSuccess);
            Assert.Single(await officerService.GetOpenTypoRequestsAsync(officer2Id));

            var resolved = await officerService.ResolveTypoAsync(officer2Id, typo.TypoId!.Value, true, "Исправлено");
            Assert.True(resolved.IsSuccess);
            Assert.Empty(await officerService.GetOpenTypoRequestsAsync(officer2Id));
            Assert.False((await officerService.ResolveTypoAsync(officer2Id, typo.TypoId.Value, false, "Повтор")).IsSuccess);

            var updatedPatent = await repo.GetPatentByIdAsync(patentId);
            Assert.Equal("Рахимов Алишер Бахтиерович (испр.)", updatedPatent!.FullName);
        }
        finally
        {
            await provider.DisposeAsync();
            CleanupDb(dbPath);
        }
    }

    [Fact]
    public async Task PaymentReuseAfterReject_And_OverdueUsesSubmittedAt_Work()
    {
        var (provider, dbPath) = await CreateTestScopeAsync();
        try
        {
            using var scope = provider.CreateScope();
            var repo = scope.ServiceProvider.GetRequiredService<IPatentRepository>();
            var gateway = scope.ServiceProvider.GetRequiredService<IPaymentGatewayClient>();
            var auth = scope.ServiceProvider.GetRequiredService<AuthService>();
            var appService = scope.ServiceProvider.GetRequiredService<PatentApplicationService>();
            var officerService = scope.ServiceProvider.GetRequiredService<PatentOfficerService>();

            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var lateEntry = today.AddDays(-35);
            var applicantId = await RegisterApplicantAsync(auth, "+79997778899", entryDate: lateEntry);
            var officerId = await LoginOfficerAsync(auth, "+79001110001");
            var paymentId = await PayNdflAsync(appService, gateway, repo, applicantId);

            var submit1 = await appService.SubmitAsync(applicantId, new SubmitApplicationCommand(
                paymentId, 1, lateEntry, "г. Тюмень, ул. Ленина, д. 2", "FA", "2223334", MakeFullDocuments()), today);
            Assert.True(submit1.IsSuccess);
            Assert.True(submit1.IsOverdue);

            Assert.True((await officerService.StartReviewAsync(officerId, submit1.ApplicationId!.Value)).IsSuccess);
            Assert.True((await officerService.RejectAsync(officerId, submit1.ApplicationId.Value, "Переподать")).IsSuccess);

            // Payment is unlocked and reusable after rejection.
            var submit2 = await appService.SubmitAsync(applicantId, new SubmitApplicationCommand(
                paymentId, 1, lateEntry, "г. Тюмень, ул. Ленина, д. 2", "FA", "2223334", MakeFullDocuments()), today);
            Assert.True(submit2.IsSuccess);

            // Revision after day 30 must compare updated entry_date against original submittedAt (not current date).
            var timelyEntry = today.AddDays(-5);
            var timelyApplicant = await RegisterApplicantAsync(auth, "+79997778800", entryDate: timelyEntry);
            var timelyPay = await PayNdflAsync(appService, gateway, repo, timelyApplicant);
            var timelySub = await appService.SubmitAsync(timelyApplicant, new SubmitApplicationCommand(
                timelyPay, 1, timelyEntry, "г. Тюмень, ул. Ленина, д. 2", "FB", "3334445", MakeFullDocuments()), today);
            Assert.True(timelySub.IsSuccess);
            Assert.False(timelySub.IsOverdue);
            var timelyId = timelySub.ApplicationId!.Value;

            Assert.True((await officerService.StartReviewAsync(officerId, timelyId)).IsSuccess);
            Assert.True((await officerService.RequestRevisionAsync(officerId, timelyId, "Уточнить паспорт")).IsSuccess);
            var openRev = await appService.GetOpenRevisionRequestAsync(timelyApplicant, timelyId);
            var lateCurrentDate = today.AddDays(40);
            // Updated entry date after original SubmittedAt (even when <= currentDate) must be rejected.
            var postSubmitEntryResult = await appService.SubmitRevisionAsync(timelyApplicant, new SubmitRevisionCommand(
                timelyId, openRev!.Id, 1, today.AddDays(5), "г. Тюмень, ул. Ленина, д. 2", "FC", "3334445"), lateCurrentDate);
            Assert.False(postSubmitEntryResult.IsSuccess);
            Assert.Equal("VALIDATION", postSubmitEntryResult.ErrorCode);

            var revResult = await appService.SubmitRevisionAsync(timelyApplicant, new SubmitRevisionCommand(
                timelyId, openRev.Id, 1, timelyEntry, "г. Тюмень, ул. Ленина, д. 2", "FC", "3334445"), lateCurrentDate);
            Assert.True(revResult.IsSuccess, revResult.ErrorMessage);
            Assert.False(revResult.IsOverdue);

            // Future entry_date must be rejected on registration and submission.
            var futureReg = await auth.RegisterAsync(new RegisterProfileCommand(
                "+79991234500", AuthService.DemoSmsCode, "Тест", new DateOnly(1995, 1, 1),
                "Узбекистан", "AA", "111", false, false, false, false, today.AddDays(3), "г. Тюмень"));
            Assert.False(futureReg.IsSuccess);
        }
        finally
        {
            await provider.DisposeAsync();
            CleanupDb(dbPath);
        }
    }

    [Fact]
    public async Task EligibilityExclusions_BlockNonEligibleApplicants()
    {
        var (provider, dbPath) = await CreateTestScopeAsync();
        try
        {
            using var scope = provider.CreateScope();
            var auth = scope.ServiceProvider.GetRequiredService<AuthService>();
            var appService = scope.ServiceProvider.GetRequiredService<PatentApplicationService>();

            var ids = new[]
            {
                await RegisterApplicantAsync(auth, "+79995550001", citizenship: "Франция"),
                await RegisterApplicantAsync(auth, "+79995550002", isHqs: true),
                await RegisterApplicantAsync(auth, "+79995550003", isHqsFamily: true),
                await RegisterApplicantAsync(auth, "+79995550004", isResettlement: true),
                await RegisterApplicantAsync(auth, "+79995550005", isResettlementFamily: true)
            };

            foreach (var id in ids)
            {
                var access = await appService.GetAccessCheckAsync(id);
                Assert.False(access.IsApplicable);

                var pay = await appService.InitiateNdflPaymentAsync(id, new InitiateNdflPaymentCommand(1));
                Assert.False(pay.IsSuccess);
                Assert.Equal("FORBIDDEN", pay.ErrorCode);
            }
        }
        finally
        {
            await provider.DisposeAsync();
            CleanupDb(dbPath);
        }
    }

    [Fact]
    public async Task OptimisticConcurrency_And_MissingDbConfigRule_AreHandledExplicitly()
    {
        var (provider, dbPath) = await CreateTestScopeAsync();
        try
        {
            using var scope = provider.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var repo = scope.ServiceProvider.GetRequiredService<IPatentRepository>();
            var gateway = scope.ServiceProvider.GetRequiredService<IPaymentGatewayClient>();
            var auth = scope.ServiceProvider.GetRequiredService<AuthService>();
            var appService = scope.ServiceProvider.GetRequiredService<PatentApplicationService>();
            var officerService = scope.ServiceProvider.GetRequiredService<PatentOfficerService>();

            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var entry = today.AddDays(-10);
            var applicantId = await RegisterApplicantAsync(auth, "+79994443322", entryDate: entry);
            var officerId = await LoginOfficerAsync(auth, "+79001110001");
            var paymentId = await PayNdflAsync(appService, gateway, repo, applicantId);

            var sub = await appService.SubmitAsync(applicantId, new SubmitApplicationCommand(
                paymentId, 1, entry, "г. Тюмень, ул. Республики, д. 1", "FA", "1234567", MakeFullDocuments()), today);
            var appId = sub.ApplicationId!.Value;
            Assert.True((await officerService.StartReviewAsync(officerId, appId)).IsSuccess);

            var staleApp = await repo.GetByIdAsync(appId);
            Assert.True((await officerService.RejectAsync(officerId, appId, "Отказ")).IsSuccess);

            var staleBundle = staleApp!.RequestRevision(officerId, "Устаревший снимок", DateTime.UtcNow);
            var saveRes = await repo.SaveBundleAsync(staleBundle);
            Assert.False(saveRes.IsSuccess);
            Assert.True(saveRes.IsConflict);

            await db.ConfigRules.Where(x => x.RuleKey == "ndfl_monthly_rate").ExecuteDeleteAsync();
            await Assert.ThrowsAsync<InvalidOperationException>(() => repo.GetRulesConfigAsync());
        }
        finally
        {
            await provider.DisposeAsync();
            CleanupDb(dbPath);
        }
    }

    [Fact]
    public async Task ParallelTypoFixes_PaymentLockPreserved_And_GatewayFailedStatus_Work()
    {
        var (provider, dbPath) = await CreateTestScopeAsync();
        try
        {
            using var scope = provider.CreateScope();
            var repo = scope.ServiceProvider.GetRequiredService<IPatentRepository>();
            var gateway = scope.ServiceProvider.GetRequiredService<IPaymentGatewayClient>();
            var auth = scope.ServiceProvider.GetRequiredService<AuthService>();
            var appService = scope.ServiceProvider.GetRequiredService<PatentApplicationService>();
            var officerService = scope.ServiceProvider.GetRequiredService<PatentOfficerService>();

            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var entry = today.AddDays(-5);
            var applicantId = await RegisterApplicantAsync(auth, "+79993334455", entryDate: entry);
            var officerId = await LoginOfficerAsync(auth, "+79001110001");

            // Gateway failure returns explicit PaymentStatus.FAILED when bank simulation declines.
            var (declineProvider, declineDbPath) = await CreateTestScopeAsync(BankSimulationMode.Decline);
            try
            {
                using var declineScope = declineProvider.CreateScope();
                var declineAuth = declineScope.ServiceProvider.GetRequiredService<AuthService>();
                var declineAppService = declineScope.ServiceProvider.GetRequiredService<PatentApplicationService>();
                var declineGateway = declineScope.ServiceProvider.GetRequiredService<IPaymentGatewayClient>();
                var declineApplicantId = await RegisterApplicantAsync(declineAuth, "+79993334499", entryDate: entry);

                var failedInit = await declineAppService.InitiateNdflPaymentAsync(declineApplicantId, new InitiateNdflPaymentCommand(1));
                Assert.True(failedInit.IsSuccess);
                var wrongOwner = await declineGateway.ProcessSessionAsync(failedInit.ExternalTxId, declineApplicantId + 999);
                Assert.Equal(BankCompletionStatus.Forbidden, wrongOwner.Status);
                var declined = await declineGateway.ProcessSessionAsync(failedInit.ExternalTxId, declineApplicantId);
                Assert.Equal(BankCompletionStatus.Completed, declined.Status);
                Assert.Equal(PaymentStatus.FAILED, declined.Session!.Status);
                var failedConfirm = await declineAppService.ConfirmNdflPaymentAsync(declineApplicantId, failedInit.PaymentId!.Value);
                Assert.False(failedConfirm.IsSuccess);
                Assert.Equal("FAILED", failedConfirm.PaymentStatus);
            }
            finally
            {
                await declineProvider.DisposeAsync();
                CleanupDb(declineDbPath);
            }

            // Payment lock cannot be wiped by SaveNdflPaymentAsync with stale ActiveApplicationId = null.
            var paymentId = await PayNdflAsync(appService, gateway, repo, applicantId);
            var staleUnboundPayment = await repo.FindPaymentByIdAsync(paymentId);
            Assert.Null(staleUnboundPayment!.ActiveApplicationId);

            var sub = await appService.SubmitAsync(applicantId, new SubmitApplicationCommand(
                paymentId, 1, entry, "г. Тюмень, Центральный район, ул. Ленина, д. 5", "FA", "7778889", MakeFullDocuments()), today);
            Assert.True(sub.IsSuccess);
            var appId = sub.ApplicationId!.Value;

            await repo.SaveNdflPaymentAsync(staleUnboundPayment);
            var boundPayment = await repo.FindPaymentByIdAsync(paymentId);
            Assert.Equal(appId, boundPayment!.ActiveApplicationId);

            Assert.True((await officerService.StartReviewAsync(officerId, appId)).IsSuccess);
            var approved = await officerService.ApproveAsync(officerId, appId, today);
            Assert.True(approved.IsSuccess);
            var patentId = approved.PatentId!.Value;

            // Two interleaved typo fixes on different fields must NOT overwrite each other.
            var typo1 = await appService.ReportTypoAsync(applicantId, new ReportTypoCommand(
                patentId, "full_name", "Рахимов Алишер (обновл.)", "ФИО"));
            var typo2 = await appService.ReportTypoAsync(applicantId, new ReportTypoCommand(
                patentId, "citizenship", "Таджикистан", "Гражданство"));
            Assert.True(typo1.IsSuccess && typo2.IsSuccess);

            var stalePatent1 = (await repo.GetPatentByIdAsync(patentId))!;
            var stalePatent2 = (await repo.GetPatentByIdAsync(patentId))!;
            var t1 = (await repo.GetTypoByIdAsync(typo1.TypoId!.Value))!;
            var t2 = (await repo.GetTypoByIdAsync(typo2.TypoId!.Value))!;

            stalePatent1.ApplyTypoCorrection(t1.FieldName, t1.ExpectedValue);
            t1.Resolve(officerId, true, "Ок 1", DateTime.UtcNow);
            Assert.True((await repo.ResolveTypoAtomicallyAsync(stalePatent1, t1)).IsSuccess);

            stalePatent2.ApplyTypoCorrection(t2.FieldName, t2.ExpectedValue);
            t2.Resolve(officerId, true, "Ок 2", DateTime.UtcNow);
            Assert.True((await repo.ResolveTypoAtomicallyAsync(stalePatent2, t2)).IsSuccess);

            var finalPatent = await repo.GetPatentByIdAsync(patentId);
            Assert.Equal("Рахимов Алишер (обновл.)", finalPatent!.FullName);
            Assert.Equal("Таджикистан", finalPatent.Citizenship);
        }
        finally
        {
            await provider.DisposeAsync();
            CleanupDb(dbPath);
        }
    }

    [Fact]
    public async Task Revision_RequiresActualChanges_And_WritesAccurateHistory()
    {
        var (provider, dbPath) = await CreateTestScopeAsync();
        try
        {
            using var scope = provider.CreateScope();
            var repo = scope.ServiceProvider.GetRequiredService<IPatentRepository>();
            var gateway = scope.ServiceProvider.GetRequiredService<IPaymentGatewayClient>();
            var auth = scope.ServiceProvider.GetRequiredService<AuthService>();
            var appService = scope.ServiceProvider.GetRequiredService<PatentApplicationService>();
            var officerService = scope.ServiceProvider.GetRequiredService<PatentOfficerService>();

            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var entry = today.AddDays(-5);
            var applicantId = await RegisterApplicantAsync(auth, "+79996665544", entryDate: entry);
            var officerId = await LoginOfficerAsync(auth, "+79001110001");
            var paymentId = await PayNdflAsync(appService, gateway, repo, applicantId);

            const string stayAddress = "г. Тюмень, Центральный район, ул. Ленина, д. 7";
            var sub = await appService.SubmitAsync(applicantId, new SubmitApplicationCommand(
                paymentId, 1, entry, stayAddress, "FA", "1122334", MakeFullDocuments()), today);
            Assert.True(sub.IsSuccess, sub.ErrorMessage);
            var appId = sub.ApplicationId!.Value;

            Assert.True((await officerService.StartReviewAsync(officerId, appId)).IsSuccess);
            Assert.True((await officerService.RequestRevisionAsync(officerId, appId, "Загрузите читаемый скан")).IsSuccess);

            var openRev = await appService.GetOpenRevisionRequestAsync(applicantId, appId);
            Assert.NotNull(openRev);
            var historyBefore = await repo.GetHistoryByAppIdAsync(appId);

            // Unchanged fields (even with whitespace padding and applicant comment) and no documents must be rejected.
            var unchangedCmd = new SubmitRevisionCommand(
                appId, openRev!.Id, 1, entry, $"  {stayAddress}  ", " FA ", "1122334 ", "Просто комментарий", []);
            var unchangedResult = await appService.SubmitRevisionAsync(applicantId, unchangedCmd, today);
            Assert.False(unchangedResult.IsSuccess);
            Assert.Equal("VALIDATION", unchangedResult.ErrorCode);

            var stillOpenApp = await repo.GetByIdAsync(appId);
            var stillOpenRev = await appService.GetOpenRevisionRequestAsync(applicantId, appId);
            var historyAfterReject = await repo.GetHistoryByAppIdAsync(appId);
            Assert.Equal(ApplicationStatus.NEEDS_REVISION, stillOpenApp!.CurrentStatus);
            Assert.NotNull(stillOpenRev);
            Assert.False(stillOpenRev!.IsResolved);
            Assert.Equal(historyBefore.Count, historyAfterReject.Count);

            // Direct domain call must also refuse to close an unchanged revision request.
            var division = (await repo.FindDivisionByIdAsync(1))!;
            Assert.Throws<InvalidOperationException>(() =>
                stillOpenApp.ResubmitWithRevision(stillOpenRev, unchangedCmd, division, new DeadlineInfo(entry.AddDays(30), false), DateTime.UtcNow));
            Assert.False(stillOpenRev.IsResolved);

            // Direct domain call with a real field change filters out empty documents and handles null strings safely.
            var inMemoryApp = new PatentApplication
            {
                Id = 999,
                ApplicantId = applicantId,
                DivisionId = 1,
                EntryDate = entry,
                StayAddress = stayAddress,
                PassportSeries = "FA",
                PassportNumber = "1122334",
                CurrentStatus = ApplicationStatus.NEEDS_REVISION
            };
            var inMemoryRev = new RevisionRequest { Id = 999, ApplicationId = 999 };
            var filteredBundle = inMemoryApp.ResubmitWithRevision(
                inMemoryRev,
                new SubmitRevisionCommand(999, 999, 1, entry, stayAddress, "FB", null!, "", [new(DocumentType.MIGRATION_CARD, "empty.pdf", [])]),
                division,
                new DeadlineInfo(entry.AddDays(30), false),
                DateTime.UtcNow);
            Assert.Empty(filteredBundle.Documents);
            Assert.Equal(string.Empty, filteredBundle.Application.PassportNumber);
            Assert.Equal("Повторная подача после доработки: Обновлены анкетные данные.", filteredBundle.HistoryRecord!.Comment);

            // SMS verification must reject demo code 123456 when already used, not requested, or expired.
            var unrequestedPhone = "+79990001199";
            var loginUsedCode = await auth.LoginAsync("+79001110001", AuthService.DemoSmsCode);
            Assert.False(loginUsedCode.IsSuccess);
            Assert.Equal("UNAUTHORIZED", loginUsedCode.ErrorCode);

            var loginNoRequest = await auth.LoginAsync("+79001110002", AuthService.DemoSmsCode);
            Assert.False(loginNoRequest.IsSuccess);
            Assert.Equal("UNAUTHORIZED", loginNoRequest.ErrorCode);

            var regNoRequest = await auth.RegisterAsync(new RegisterProfileCommand(
                unrequestedPhone, AuthService.DemoSmsCode, "Без SMS", new DateOnly(1995, 1, 1),
                "Узбекистан", "AA", "1112223", false, false, false, false, entry, stayAddress));
            Assert.False(regNoRequest.IsSuccess);
            Assert.Equal("VALIDATION", regNoRequest.ErrorCode);

            // Expired SMS code must be rejected even if code equals 123456.
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.True((await auth.RequestSmsCodeAsync(unrequestedPhone)).IsSuccess);
            await db.SmsConfirmations
                .Where(x => x.Phone == unrequestedPhone)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.ExpiresAt, DateTime.UtcNow.AddMinutes(-5)));

            var regExpired = await auth.RegisterAsync(new RegisterProfileCommand(
                unrequestedPhone, AuthService.DemoSmsCode, "Просроченный SMS", new DateOnly(1995, 1, 1),
                "Узбекистан", "AA", "1112223", false, false, false, false, entry, stayAddress));
            Assert.False(regExpired.IsSuccess);
            Assert.Equal("VALIDATION", regExpired.ErrorCode);

            // Requesting a fresh SMS code succeeds with 123456, future BirthDate fails without burning the code, and immediate reuse fails.
            Assert.True((await auth.RequestSmsCodeAsync(unrequestedPhone)).IsSuccess);
            var futureBirth = await auth.RegisterAsync(new RegisterProfileCommand(
                unrequestedPhone, AuthService.DemoSmsCode, "Будущее ДР", today.AddDays(1),
                "Узбекистан", "AA", "1112223", false, false, false, false, entry, stayAddress));
            Assert.False(futureBirth.IsSuccess);
            Assert.Equal("VALIDATION", futureBirth.ErrorCode);

            var regOk = await auth.RegisterAsync(new RegisterProfileCommand(
                unrequestedPhone, AuthService.DemoSmsCode, "Свежий SMS", new DateOnly(1995, 1, 1),
                "Узбекистан", "AA", "1112223", false, false, false, false, entry, stayAddress));
            Assert.True(regOk.IsSuccess, regOk.ErrorMessage);
            var loginReuse = await auth.LoginAsync(unrequestedPhone, AuthService.DemoSmsCode);
            Assert.False(loginReuse.IsSuccess);
            Assert.Equal("UNAUTHORIZED", loginReuse.ErrorCode);

            // Atomic SMS confirmation prevents concurrent replay of the same code.
            Assert.True((await auth.RequestSmsCodeAsync(unrequestedPhone)).IsSuccess);
            var staleSms1 = (await repo.GetLatestSmsForPhoneAsync(unrequestedPhone))!;
            var staleSms2 = (await repo.GetLatestSmsForPhoneAsync(unrequestedPhone))!;
            Assert.True(staleSms1.Verify(AuthService.DemoSmsCode, DateTime.UtcNow));
            Assert.True(staleSms2.Verify(AuthService.DemoSmsCode, DateTime.UtcNow));
            Assert.True(await repo.TryConfirmSmsAsync(staleSms1));
            Assert.False(await repo.TryConfirmSmsAsync(staleSms2));

            // Failed atomic registration (duplicate phone) rolls back without consuming the fresh SMS code.
            Assert.True((await auth.RequestSmsCodeAsync(unrequestedPhone)).IsSuccess);
            var freshSms = (await repo.GetLatestSmsForPhoneAsync(unrequestedPhone))!;
            Assert.True(freshSms.Verify(AuthService.DemoSmsCode, DateTime.UtcNow));
            var duplicateReg = await repo.RegisterUserWithSmsAtomicallyAsync(new User
            {
                Phone = unrequestedPhone,
                Role = Role.APPLICANT,
                FullName = "Дубликат",
                BirthDate = new DateOnly(1995, 1, 1),
                Citizenship = "Узбекистан",
                PassportSeries = "AA",
                PassportNumber = "1112223",
                EntryDate = entry,
                StayAddress = stayAddress,
                RegisteredAt = DateTime.UtcNow
            }, freshSms);
            Assert.False(duplicateReg.IsSuccess);
            Assert.True(duplicateReg.IsConflict);
            var stillUnconfirmed = await repo.GetLatestSmsForPhoneAsync(unrequestedPhone);
            Assert.False(stillUnconfirmed!.IsConfirmed);

            // Attaching a new document alone (without changing fields) succeeds and records an accurate history message.
            var docOnlyCmd = new SubmitRevisionCommand(
                appId, openRev.Id, 1, entry, stayAddress, "FA", "1122334", "",
                [new(DocumentType.PASSPORT_TRANSLATION, "passport_clear.pdf", "clear-scan"u8.ToArray())]);
            var docOnlyResult = await appService.SubmitRevisionAsync(applicantId, docOnlyCmd, today);
            Assert.True(docOnlyResult.IsSuccess, docOnlyResult.ErrorMessage);

            var historyAfterDocOnly = await repo.GetHistoryByAppIdAsync(appId);
            Assert.Equal(historyBefore.Count + 1, historyAfterDocOnly.Count);
            Assert.Equal("Повторная подача после доработки: Приложены исправленные документы.", historyAfterDocOnly[^1].Comment);

            // Changing form data alone (without new documents) succeeds and records an accurate history message.
            Assert.True((await officerService.StartReviewAsync(officerId, appId)).IsSuccess);
            Assert.True((await officerService.RequestRevisionAsync(officerId, appId, "Уточните серию паспорта")).IsSuccess);
            var secondRev = await appService.GetOpenRevisionRequestAsync(applicantId, appId);
            Assert.NotNull(secondRev);

            var dataOnlyCmd = new SubmitRevisionCommand(
                appId, secondRev!.Id, 1, entry, stayAddress, "FB", "1122334");
            var dataOnlyResult = await appService.SubmitRevisionAsync(applicantId, dataOnlyCmd, today);
            Assert.True(dataOnlyResult.IsSuccess, dataOnlyResult.ErrorMessage);

            var historyAfterDataOnly = await repo.GetHistoryByAppIdAsync(appId);
            Assert.Equal("Повторная подача после доработки: Обновлены анкетные данные.", historyAfterDataOnly[^1].Comment);
        }
        finally
        {
            await provider.DisposeAsync();
            CleanupDb(dbPath);
        }
    }
}
