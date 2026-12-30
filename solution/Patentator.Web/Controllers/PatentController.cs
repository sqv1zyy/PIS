using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.StaticFiles;
using Patentator.Application.Services;
using Patentator.Domain.Enums;
using Patentator.Domain.Models;
using Patentator.Web.Models;

namespace Patentator.Web.Controllers;

[ApiController]
public class PatentController(
    AuthService authService,
    PatentApplicationService appService,
    PatentOfficerService officerService) : ControllerBase
{
    private static readonly FileExtensionContentTypeProvider ContentTypeProvider = new();

    [HttpGet("/api/divisions")]
    public async Task<IActionResult> ListDivisions(
        [FromQuery(Name = "stay_address")] string? stayAddress,
        CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(stayAddress))
        {
            return Ok(await appService.ListDivisionsByStayAddressAsync(stayAddress, ct));
        }

        return Ok(await appService.ListDivisionsAsync(ct));
    }

    [HttpGet("/api/required-documents")]
    public async Task<IActionResult> ListRequiredDocuments(CancellationToken ct)
    {
        var docs = await appService.GetRulesRequiredDocumentsAsync(ct);
        return Ok(docs);
    }

    [HttpGet("/api/rules-summary")]
    public async Task<IActionResult> GetRulesSummary(CancellationToken ct) =>
        Ok(await appService.GetPublicRulesSummaryAsync(ct));

    [HttpGet("/api/applicant/access-check")]
    public async Task<IActionResult> GetAccessCheck(CancellationToken ct)
    {
        var token = ApiControllerHelper.ExtractSessionToken(Request);
        var auth = await authService.RequireApplicantAsync(token, ct);
        if (!auth.IsSuccess || !auth.UserId.HasValue)
        {
            return ApiControllerHelper.AuthFailureResult(auth);
        }

        return Ok(await appService.GetAccessCheckAsync(auth.UserId.Value, ct: ct));
    }

    [HttpGet("/api/applicant/payments")]
    public async Task<IActionResult> GetApplicantPayments(CancellationToken ct)
    {
        var token = ApiControllerHelper.ExtractSessionToken(Request);
        var auth = await authService.RequireApplicantAsync(token, ct);
        if (!auth.IsSuccess || !auth.UserId.HasValue)
        {
            return ApiControllerHelper.AuthFailureResult(auth);
        }

        return Ok(await appService.GetApplicantPaymentViewsAsync(auth.UserId.Value, ct));
    }

    [HttpPost("/api/applicant/payments")]
    public async Task<IActionResult> InitiateNdflPayment([FromBody] InitiatePaymentDto dto, CancellationToken ct)
    {
        var token = ApiControllerHelper.ExtractSessionToken(Request);
        var auth = await authService.RequireApplicantAsync(token, ct);
        if (!auth.IsSuccess || !auth.UserId.HasValue)
        {
            return ApiControllerHelper.AuthFailureResult(auth);
        }

        var res = await appService.InitiateNdflPaymentAsync(
            auth.UserId.Value,
            new InitiateNdflPaymentCommand(dto.PaidMonthsCount!.Value),
            ct);

        return res.IsSuccess
            ? StatusCode(StatusCodes.Status201Created, res)
            : StatusCode(ApiControllerHelper.StatusCodeFromError(res.ErrorCode), res);
    }

    [HttpPost("/api/applicant/payments/{paymentId:int}/confirmation")]
    public async Task<IActionResult> ConfirmNdflPayment(int paymentId, CancellationToken ct)
    {
        var token = ApiControllerHelper.ExtractSessionToken(Request);
        var auth = await authService.RequireApplicantAsync(token, ct);
        if (!auth.IsSuccess || !auth.UserId.HasValue)
        {
            return ApiControllerHelper.AuthFailureResult(auth);
        }

        var res = await appService.ConfirmNdflPaymentAsync(auth.UserId.Value, paymentId, ct);
        return res.IsSuccess
            ? Ok(res)
            : StatusCode(ApiControllerHelper.StatusCodeFromError(res.ErrorCode), res);
    }

    [HttpGet("/api/payments/{paymentId:int}/receipt")]
    public async Task<IActionResult> DownloadPaymentReceipt(int paymentId, CancellationToken ct)
    {
        var token = ApiControllerHelper.ExtractSessionToken(Request);
        var auth = await authService.RequireAnyUserAsync(token, ct);
        if (!auth.IsSuccess || !auth.UserId.HasValue)
        {
            return ApiControllerHelper.AuthFailureResult(auth);
        }

        var payment = auth.Role == Role.APPLICANT
            ? await appService.GetPaymentReceiptForApplicantAsync(auth.UserId.Value, paymentId, ct)
            : await officerService.GetPaymentReceiptForOfficerAsync(auth.UserId.Value, paymentId, ct);

        if (payment is null)
        {
            var exists = await appService.PaymentExistsWithReceiptAsync(paymentId, ct);
            return exists
                ? StatusCode(StatusCodes.Status403Forbidden, new { error = "Доступ к квитанции запрещен." })
                : NotFound(new { error = "Квитанция не найдена." });
        }

        Response.Headers.ContentDisposition = $"inline; filename=\"receipt_{payment.Id}.txt\"";
        return File(payment.ReceiptContent, "text/plain; charset=utf-8");
    }

    [HttpGet("/api/applicant/applications")]
    public async Task<IActionResult> GetApplicantApplications(CancellationToken ct)
    {
        var token = ApiControllerHelper.ExtractSessionToken(Request);
        var auth = await authService.RequireApplicantAsync(token, ct);
        if (!auth.IsSuccess || !auth.UserId.HasValue)
        {
            return ApiControllerHelper.AuthFailureResult(auth);
        }

        return Ok(await appService.GetApplicantApplicationsAsync(auth.UserId.Value, ct));
    }

    [HttpGet("/api/applicant/applications/{appId:int}")]
    public async Task<IActionResult> GetApplicationCard(int appId, CancellationToken ct)
    {
        var token = ApiControllerHelper.ExtractSessionToken(Request);
        var auth = await authService.RequireApplicantAsync(token, ct);
        if (!auth.IsSuccess || !auth.UserId.HasValue)
        {
            return ApiControllerHelper.AuthFailureResult(auth);
        }

        var card = await appService.GetApplicationCardAsync(auth.UserId.Value, appId, ct);
        if (card is null)
        {
            var exists = await appService.ApplicationExistsAsync(appId, ct);
            return exists
                ? StatusCode(StatusCodes.Status403Forbidden, new { error = "Доступ к заявлению запрещен." })
                : NotFound(new { error = "Заявление не найдено." });
        }

        return Ok(card);
    }

    [HttpGet("/api/applicant/applications/{appId:int}/revision-request")]
    public async Task<IActionResult> GetOpenRevisionRequest(int appId, CancellationToken ct)
    {
        var token = ApiControllerHelper.ExtractSessionToken(Request);
        var auth = await authService.RequireApplicantAsync(token, ct);
        if (!auth.IsSuccess || !auth.UserId.HasValue)
        {
            return ApiControllerHelper.AuthFailureResult(auth);
        }

        var appExistsForUser = await appService.ApplicantOwnsApplicationAsync(auth.UserId.Value, appId, ct);
        if (!appExistsForUser)
        {
            var exists = await appService.ApplicationExistsAsync(appId, ct);
            return exists
                ? StatusCode(StatusCodes.Status403Forbidden, new { error = "Доступ к заявлению запрещен." })
                : NotFound(new { error = "Заявление не найдено." });
        }

        var rev = await appService.GetOpenRevisionRequestAsync(auth.UserId.Value, appId, ct);
        return rev is null ? NotFound(new { error = "Открытый запрос на доработку не найден." }) : Ok(rev);
    }

    [HttpGet("/api/applicant/applications/{appId:int}/history")]
    public async Task<IActionResult> GetApplicationHistory(int appId, CancellationToken ct)
    {
        var token = ApiControllerHelper.ExtractSessionToken(Request);
        var auth = await authService.RequireApplicantAsync(token, ct);
        if (!auth.IsSuccess || !auth.UserId.HasValue)
        {
            return ApiControllerHelper.AuthFailureResult(auth);
        }

        var history = await appService.GetApplicationHistoryAsync(auth.UserId.Value, appId, ct);
        if (history is null)
        {
            var exists = await appService.ApplicationExistsAsync(appId, ct);
            return exists
                ? StatusCode(StatusCodes.Status403Forbidden, new { error = "Доступ к заявлению запрещен." })
                : NotFound(new { error = "Заявление не найдено." });
        }

        return Ok(history);
    }

    [HttpPost("/api/applicant/applications")]
    public async Task<IActionResult> SubmitApplication([FromBody] SubmitApplicationDto dto, CancellationToken ct)
    {
        var token = ApiControllerHelper.ExtractSessionToken(Request);
        var auth = await authService.RequireApplicantAsync(token, ct);
        if (!auth.IsSuccess || !auth.UserId.HasValue)
        {
            return ApiControllerHelper.AuthFailureResult(auth);
        }

        if (!ApiControllerHelper.TryDecodeDocuments(dto.Documents, out var docs, out var err))
        {
            return BadRequest(new { error = err, error_code = "VALIDATION" });
        }

        var cmd = new SubmitApplicationCommand(
            dto.PaymentId!.Value,
            dto.DivisionId!.Value,
            dto.EntryDate!.Value,
            dto.StayAddress,
            dto.PassportSeries,
            dto.PassportNumber,
            docs);

        var res = await appService.SubmitAsync(auth.UserId.Value, cmd, ct: ct);
        return res.IsSuccess
            ? StatusCode(StatusCodes.Status201Created, res)
            : StatusCode(ApiControllerHelper.StatusCodeFromError(res.ErrorCode), res);
    }

    [HttpPost("/api/applications/{appId:int}/revisions")]
    public async Task<IActionResult> SubmitRevision(int appId, [FromBody] SubmitRevisionDto dto, CancellationToken ct)
    {
        var token = ApiControllerHelper.ExtractSessionToken(Request);
        var auth = await authService.RequireApplicantAsync(token, ct);
        if (!auth.IsSuccess || !auth.UserId.HasValue)
        {
            return ApiControllerHelper.AuthFailureResult(auth);
        }

        if (!ApiControllerHelper.TryDecodeDocuments(dto.NewDocuments, out var docs, out var err))
        {
            return BadRequest(new { error = err, error_code = "VALIDATION" });
        }

        var cmd = new SubmitRevisionCommand(
            appId,
            dto.RevisionRequestId!.Value,
            dto.UpdatedDivisionId!.Value,
            dto.UpdatedEntryDate!.Value,
            dto.UpdatedStayAddress,
            dto.UpdatedPassportSeries,
            dto.UpdatedPassportNumber,
            dto.ApplicantComment,
            docs);

        var res = await appService.SubmitRevisionAsync(auth.UserId.Value, cmd, ct: ct);
        return res.IsSuccess
            ? StatusCode(StatusCodes.Status201Created, res)
            : StatusCode(ApiControllerHelper.StatusCodeFromError(res.ErrorCode), res);
    }

    [HttpGet("/api/applicant/patents")]
    public async Task<IActionResult> GetApplicantPatents(CancellationToken ct)
    {
        var token = ApiControllerHelper.ExtractSessionToken(Request);
        var auth = await authService.RequireApplicantAsync(token, ct);
        if (!auth.IsSuccess || !auth.UserId.HasValue)
        {
            return ApiControllerHelper.AuthFailureResult(auth);
        }

        var patents = await appService.GetApplicantPatentsAsync(auth.UserId.Value, ct);
        var details = new List<object>(patents.Count);
        foreach (var patent in patents)
        {
            var card = await appService.GetPatentDetailsAsync(auth.UserId.Value, patent.Id, ct);
            if (card is not null)
            {
                details.Add(card);
            }
        }

        return Ok(details);
    }

    [HttpGet("/api/applicant/patents/{patentId:int}")]
    public async Task<IActionResult> GetPatentDetails(int patentId, CancellationToken ct)
    {
        var token = ApiControllerHelper.ExtractSessionToken(Request);
        var auth = await authService.RequireApplicantAsync(token, ct);
        if (!auth.IsSuccess || !auth.UserId.HasValue)
        {
            return ApiControllerHelper.AuthFailureResult(auth);
        }

        var details = await appService.GetPatentDetailsAsync(auth.UserId.Value, patentId, ct);
        if (details is null)
        {
            var exists = await appService.PatentExistsAsync(patentId, ct);
            return exists
                ? StatusCode(StatusCodes.Status403Forbidden, new { error = "Доступ к патенту запрещен." })
                : NotFound(new { error = "Патент не найден." });
        }

        return Ok(details);
    }

    [HttpPost("/api/applicant/typos")]
    public async Task<IActionResult> ReportTypo([FromBody] ReportTypoDto dto, CancellationToken ct)
    {
        var token = ApiControllerHelper.ExtractSessionToken(Request);
        var auth = await authService.RequireApplicantAsync(token, ct);
        if (!auth.IsSuccess || !auth.UserId.HasValue)
        {
            return ApiControllerHelper.AuthFailureResult(auth);
        }

        var cmd = new ReportTypoCommand(
            dto.PatentId!.Value,
            dto.FieldName,
            dto.ExpectedValue,
            dto.TypoDescription);

        var res = await appService.ReportTypoAsync(auth.UserId.Value, cmd, ct);
        return res.IsSuccess
            ? StatusCode(StatusCodes.Status201Created, res)
            : StatusCode(ApiControllerHelper.StatusCodeFromError(res.ErrorCode), res);
    }

    [HttpGet("/api/documents/{docId:int}")]
    public async Task<IActionResult> DownloadDocument(int docId, CancellationToken ct)
    {
        var token = ApiControllerHelper.ExtractSessionToken(Request);
        var auth = await authService.RequireAnyUserAsync(token, ct);
        if (!auth.IsSuccess || !auth.UserId.HasValue)
        {
            return ApiControllerHelper.AuthFailureResult(auth);
        }

        var doc = auth.Role == Role.APPLICANT
            ? await appService.GetDocumentForApplicantAsync(auth.UserId.Value, docId, ct)
            : await officerService.GetDocumentForOfficerAsync(auth.UserId.Value, docId, ct);

        if (doc is null)
        {
            var exists = await appService.DocumentExistsAsync(docId, ct);
            return exists
                ? StatusCode(StatusCodes.Status403Forbidden, new { error = "Доступ к документу запрещен." })
                : NotFound(new { error = "Документ не найден." });
        }

        var contentType = ContentTypeProvider.TryGetContentType(doc.FileName, out var resolved)
            ? resolved
            : "application/octet-stream";

        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.ContentDisposition = $"attachment; filename*=UTF-8''{Uri.EscapeDataString(doc.FileName)}";
        return File(doc.FileContent, contentType);
    }
}
