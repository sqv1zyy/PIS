using Patentator.Application.Models;
using Patentator.Domain.Entities;
using Patentator.Domain.Models;

namespace Patentator.Application.Interfaces;

public interface IPatentRepository
{
    Task<PatentRulesConfig> GetRulesConfigAsync(CancellationToken ct = default);
    Task<IReadOnlyList<RequiredDocumentInfo>> ListRequiredDocumentsAsync(CancellationToken ct = default);

    Task<IReadOnlyList<Division>> ListDivisionsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<Division>> FindDivisionsByTerritoryAsync(string stayAddress, CancellationToken ct = default);
    Task<Division?> FindDivisionByIdAsync(int divisionId, CancellationToken ct = default);

    Task<User?> FindUserByPhoneAsync(string phone, CancellationToken ct = default);
    Task<User?> FindApplicantByIdAsync(int applicantId, CancellationToken ct = default);
    Task<User?> FindOfficerByIdAsync(int officerId, CancellationToken ct = default);
    Task<User?> FindUserByIdAsync(int userId, CancellationToken ct = default);
    Task<User> SaveUserAsync(User user, CancellationToken ct = default);

    Task<SmsConfirmation> SaveSmsConfirmationAsync(SmsConfirmation sms, CancellationToken ct = default);
    Task<bool> TryConfirmSmsAsync(SmsConfirmation sms, CancellationToken ct = default);
    Task<SaveResult> RegisterUserWithSmsAtomicallyAsync(User user, SmsConfirmation sms, CancellationToken ct = default);
    Task<SmsConfirmation?> GetLatestSmsForPhoneAsync(string phone, CancellationToken ct = default);

    Task SaveSessionAsync(Session session, CancellationToken ct = default);
    Task<Session?> GetSessionAsync(string tokenHash, CancellationToken ct = default);
    Task DeleteSessionAsync(string tokenHash, CancellationToken ct = default);

    Task<NdflPayment> SaveNdflPaymentAsync(NdflPayment payment, CancellationToken ct = default);
    Task<NdflPayment?> FindPaymentByIdAsync(int paymentId, bool includeReceiptContent = false, CancellationToken ct = default);
    Task<NdflPayment?> FindPaymentByExternalTxIdAsync(string externalTxId, CancellationToken ct = default);
    Task<NdflPayment?> FindPaymentByReceiptNumberAsync(string receiptNumber, CancellationToken ct = default);
    Task<NdflPayment?> FindUsableNdflPaymentAsync(int paymentId, int applicantId, CancellationToken ct = default);
    Task<IReadOnlyList<NdflPayment>> GetPaymentsByApplicantIdAsync(int applicantId, CancellationToken ct = default);

    Task<PatentApplication?> GetByIdAsync(int appId, CancellationToken ct = default);
    Task<IReadOnlyList<PatentApplication>> GetApplicationsByApplicantIdAsync(int applicantId, CancellationToken ct = default);
    Task<IReadOnlyList<PatentApplication>> GetPendingQueueByDivisionAsync(int divisionId, CancellationToken ct = default);

    Task<IReadOnlyList<ApplicationDocument>> GetDocumentsByAppIdAsync(int appId, bool includeFileContent = false, CancellationToken ct = default);
    Task<ApplicationDocument?> GetDocumentByIdAsync(int docId, CancellationToken ct = default);
    Task<bool> UpdateDocumentVerificationIfAssignedAsync(ApplicationDocument doc, int appId, int officerId, CancellationToken ct = default);

    Task<IReadOnlyList<StatusHistory>> GetHistoryByAppIdAsync(int appId, CancellationToken ct = default);
    Task<IReadOnlyList<RevisionRequest>> GetRevisionRequestsByAppIdAsync(int appId, CancellationToken ct = default);
    Task<RevisionRequest?> GetOpenRevisionRequestAsync(int appId, CancellationToken ct = default);

    Task<SaveResult> SaveBundleAsync(ChangeBundle bundle, CancellationToken ct = default);

    Task<Patent?> GetPatentByIdAsync(int patentId, CancellationToken ct = default);
    Task<Patent?> GetPatentByApplicationIdAsync(int appId, CancellationToken ct = default);
    Task<IReadOnlyList<Patent>> GetPatentsByApplicantIdAsync(int applicantId, CancellationToken ct = default);
    Task<SaveResult> RecordPatentPickupAtomicallyAsync(Patent patent, StatusHistory history, CancellationToken ct = default);

    Task<TypoCorrectionRequest> SaveTypoRequestAsync(TypoCorrectionRequest request, CancellationToken ct = default);
    Task<SaveResult> ResolveTypoAtomicallyAsync(Patent? patent, TypoCorrectionRequest typo, CancellationToken ct = default);
    Task<TypoCorrectionRequest?> GetTypoByIdAsync(int typoId, CancellationToken ct = default);
    Task<IReadOnlyList<TypoCorrectionRequest>> GetTyposByPatentIdAsync(int patentId, CancellationToken ct = default);
    Task<IReadOnlyList<TypoCorrectionRequest>> GetOpenTyposByDivisionAsync(int divisionId, CancellationToken ct = default);
}

public interface IPaymentGatewayClient
{
    Task<PaymentSessionInfo> CreatePaymentSessionAsync(int paymentId, decimal amount, int applicantId, CancellationToken ct = default);
    Task<BankCompletionResult> ProcessSessionAsync(string externalTxId, int applicantId, CancellationToken ct = default);
    Task<GatewaySessionInfo?> GetSessionInfoAsync(string externalTxId, CancellationToken ct = default);
    Task<GatewayReceiptResult> FetchReceiptAsync(string externalTxId, CancellationToken ct = default);
}
