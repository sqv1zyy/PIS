using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Patentator.Application.Interfaces;
using Patentator.Application.Models;
using Patentator.Domain.Enums;
using Patentator.Domain.Models;
using Patentator.Infrastructure.Persistence;
using Patentator.Infrastructure.Persistence.Records;

namespace Patentator.Infrastructure.Repositories;

public class PaymentGatewayClient(AppDbContext db, BankGatewayOptions? options = null) : IPaymentGatewayClient
{
    private readonly BankGatewayOptions _options = options ?? new BankGatewayOptions();
    public async Task<PaymentSessionInfo> CreatePaymentSessionAsync(
        int paymentId,
        decimal amount,
        int applicantId,
        CancellationToken ct = default)
    {
        var suffix = Convert.ToHexString(RandomNumberGenerator.GetBytes(4));
        var externalTxId = $"TX-{paymentId}-{suffix}";

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            db.GatewayPayments.Add(new GatewayPaymentRecord
            {
                ExternalTxId = externalTxId,
                PaymentId = paymentId,
                ApplicantId = applicantId,
                Amount = amount,
                Status = PaymentStatus.PENDING,
                ReceiptNumber = string.Empty,
                ReceiptContent = []
            });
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

        return new PaymentSessionInfo(externalTxId, $"/bank/pay/{externalTxId}");
    }

    public async Task<BankCompletionResult> ProcessSessionAsync(
        string externalTxId,
        int applicantId,
        CancellationToken ct = default)
    {
        var row = await db.GatewayPayments
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.ExternalTxId == externalTxId, ct);

        if (row is null)
        {
            return new BankCompletionResult(BankCompletionStatus.NotFound);
        }

        if (row.ApplicantId != applicantId)
        {
            return new BankCompletionResult(BankCompletionStatus.Forbidden);
        }

        if (row.Status != PaymentStatus.PENDING)
        {
            return new BankCompletionResult(BankCompletionStatus.AlreadyCompleted);
        }

        // Bank decision is computed strictly on the server inside the gateway simulation.
        var approved = _options.Mode == BankSimulationMode.Approve && row.Amount > 0 && row.PaymentId > 0;
        var now = DateTime.UtcNow;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            int affected;
            if (approved)
            {
                var receiptNumber = $"NDFL-{now:yyyyMMdd}-{row.PaymentId:D5}";
                var receiptText =
                    $"КВИТАНЦИЯ ОБ ОПЛАТЕ АВАНСОВОГО ПЛАТЕЖА НДФЛ\n" +
                    $"Номер квитанции: {receiptNumber}\n" +
                    $"ID операции банка: {externalTxId}\n" +
                    $"ID платежа: {row.PaymentId}\n" +
                    $"Сумма: {row.Amount.ToString("F2", CultureInfo.InvariantCulture)} RUB\n" +
                    $"Статус: CONFIRMED\n" +
                    $"Дата оплаты: {now:O}\n";
                var receiptBytes = Encoding.UTF8.GetBytes(receiptText);

                affected = await db.GatewayPayments
                    .Where(x => x.ExternalTxId == externalTxId &&
                                x.ApplicantId == applicantId &&
                                x.Status == PaymentStatus.PENDING)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(x => x.Status, PaymentStatus.CONFIRMED)
                        .SetProperty(x => x.ReceiptNumber, receiptNumber)
                        .SetProperty(x => x.ReceiptContent, receiptBytes)
                        .SetProperty(x => x.PaidAt, now), ct);
            }
            else
            {
                affected = await db.GatewayPayments
                    .Where(x => x.ExternalTxId == externalTxId &&
                                x.ApplicantId == applicantId &&
                                x.Status == PaymentStatus.PENDING)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(x => x.Status, PaymentStatus.FAILED)
                        .SetProperty(x => x.PaidAt, now), ct);
            }

            await tx.CommitAsync(ct);
            if (affected != 1)
            {
                return new BankCompletionResult(BankCompletionStatus.AlreadyCompleted);
            }

            var updated = await GetSessionInfoAsync(externalTxId, ct);
            return new BankCompletionResult(BankCompletionStatus.Completed, updated);
        }
        catch
        {
            await tx.RollbackAsync(ct);
            throw;
        }
    }

    public async Task<GatewaySessionInfo?> GetSessionInfoAsync(
        string externalTxId,
        CancellationToken ct = default)
    {
        var row = await db.GatewayPayments
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.ExternalTxId == externalTxId, ct);

        if (row is null)
        {
            return null;
        }

        return new GatewaySessionInfo(
            row.ExternalTxId,
            row.PaymentId,
            row.ApplicantId,
            row.Amount,
            row.Status,
            row.ReceiptNumber,
            row.PaidAt,
            row.Status == PaymentStatus.PENDING);
    }

    public async Task<GatewayReceiptResult> FetchReceiptAsync(
        string externalTxId,
        CancellationToken ct = default)
    {
        var row = await db.GatewayPayments
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.ExternalTxId == externalTxId, ct);

        if (row is null)
        {
            return new GatewayReceiptResult(false, PaymentStatus.PENDING, ErrorMessage: "Операция не найдена в платежном шлюзе.");
        }

        if (row.Status == PaymentStatus.CONFIRMED)
        {
            return new GatewayReceiptResult(
                true,
                PaymentStatus.CONFIRMED,
                row.ReceiptNumber,
                $"/api/payments/{row.PaymentId}/receipt",
                row.ReceiptContent,
                row.PaidAt ?? DateTime.UtcNow);
        }

        if (row.Status == PaymentStatus.FAILED)
        {
            return new GatewayReceiptResult(false, PaymentStatus.FAILED, ErrorMessage: "Банк отклонил операцию оплаты.");
        }

        return new GatewayReceiptResult(false, PaymentStatus.PENDING, ErrorMessage: "Оплата еще не подтверждена в банке.");
    }
}
