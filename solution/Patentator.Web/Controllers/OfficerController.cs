using Microsoft.AspNetCore.Mvc;
using Patentator.Application.Models;
using Patentator.Application.Services;
using Patentator.Web.Models;

namespace Patentator.Web.Controllers;

[ApiController]
public class OfficerController(
    AuthService authService,
    PatentApplicationService appService,
    PatentOfficerService officerService) : ControllerBase
{
    [HttpGet("/api/officer/queue")]
    public async Task<IActionResult> ListPendingApplications(CancellationToken ct)
    {
        var token = ApiControllerHelper.ExtractSessionToken(Request);
        var auth = await authService.RequireOfficerAsync(token, ct);
        if (!auth.IsSuccess || !auth.UserId.HasValue)
        {
            return ApiControllerHelper.AuthFailureResult(auth);
        }

        return Ok(await officerService.GetPendingQueueAsync(auth.UserId.Value, ct));
    }

    [HttpGet("/api/officer/applications/{appId:int}")]
    public async Task<IActionResult> GetApplicationCard(int appId, CancellationToken ct)
    {
        var token = ApiControllerHelper.ExtractSessionToken(Request);
        var auth = await authService.RequireOfficerAsync(token, ct);
        if (!auth.IsSuccess || !auth.UserId.HasValue)
        {
            return ApiControllerHelper.AuthFailureResult(auth);
        }

        var card = await officerService.GetApplicationDetailsAsync(auth.UserId.Value, appId, ct);
        if (card is null)
        {
            var exists = await appService.ApplicationExistsAsync(appId, ct);
            return exists
                ? StatusCode(StatusCodes.Status403Forbidden, new { error = "Заявление относится к другому подразделению." })
                : NotFound(new { error = "Заявление не найдено." });
        }

        return Ok(card);
    }

    [HttpPost("/api/applications/{appId:int}/reviews")]
    public async Task<IActionResult> StartReview(int appId, CancellationToken ct)
    {
        var token = ApiControllerHelper.ExtractSessionToken(Request);
        var auth = await authService.RequireOfficerAsync(token, ct);
        if (!auth.IsSuccess || !auth.UserId.HasValue)
        {
            return ApiControllerHelper.AuthFailureResult(auth);
        }

        var res = await officerService.StartReviewAsync(auth.UserId.Value, appId, ct);
        return res.IsSuccess
            ? StatusCode(StatusCodes.Status201Created, res)
            : StatusCode(ApiControllerHelper.StatusCodeFromError(res.ErrorCode), res);
    }

    [HttpPut("/api/documents/{docId:int}/verification")]
    public async Task<IActionResult> SetDocumentVerification(
        int docId,
        [FromBody] DocumentVerificationDto dto,
        CancellationToken ct)
    {
        var token = ApiControllerHelper.ExtractSessionToken(Request);
        var auth = await authService.RequireOfficerAsync(token, ct);
        if (!auth.IsSuccess || !auth.UserId.HasValue)
        {
            return ApiControllerHelper.AuthFailureResult(auth);
        }

        var res = await officerService.SetDocumentVerificationAsync(
            auth.UserId.Value,
            docId,
            dto.IsVerified!.Value,
            ct);

        return res.IsSuccess
            ? Ok(res)
            : StatusCode(ApiControllerHelper.StatusCodeFromError(res.ErrorCode), res);
    }

    [HttpPost("/api/applications/{appId:int}/decisions")]
    public async Task<IActionResult> MakeDecision(
        int appId,
        [FromBody] ApplicationDecisionDto dto,
        CancellationToken ct)
    {
        var token = ApiControllerHelper.ExtractSessionToken(Request);
        var auth = await authService.RequireOfficerAsync(token, ct);
        if (!auth.IsSuccess || !auth.UserId.HasValue)
        {
            return ApiControllerHelper.AuthFailureResult(auth);
        }

        switch (dto.Decision.Trim().ToUpperInvariant())
        {
            case "NEEDS_REVISION":
            {
                var res = await officerService.RequestRevisionAsync(auth.UserId.Value, appId, dto.Comment, ct);
                return res.IsSuccess
                    ? Ok(res)
                    : StatusCode(ApiControllerHelper.StatusCodeFromError(res.ErrorCode), res);
            }
            case "APPROVED":
            {
                var res = await officerService.ApproveAsync(auth.UserId.Value, appId, ct: ct);
                return res.IsSuccess
                    ? Ok(res)
                    : StatusCode(ApiControllerHelper.StatusCodeFromError(res.ErrorCode), res);
            }
            case "REJECTED":
            {
                var res = await officerService.RejectAsync(auth.UserId.Value, appId, dto.Comment, ct);
                return res.IsSuccess
                    ? Ok(res)
                    : StatusCode(ApiControllerHelper.StatusCodeFromError(res.ErrorCode), res);
            }
            default:
                return BadRequest(new { error = "Неизвестное решение" });
        }
    }

    [HttpPost("/api/patents/{patentId:int}/pickup")]
    public async Task<IActionResult> RecordPatentPickup(
        int patentId,
        [FromBody] PatentPickupDto dto,
        CancellationToken ct)
    {
        var token = ApiControllerHelper.ExtractSessionToken(Request);
        var auth = await authService.RequireOfficerAsync(token, ct);
        if (!auth.IsSuccess || !auth.UserId.HasValue)
        {
            return ApiControllerHelper.AuthFailureResult(auth);
        }

        var res = await officerService.RecordPatentPickupAsync(
            auth.UserId.Value,
            patentId,
            dto.IsVerifiedByApplicant!.Value,
            dto.IsDataCorrect!.Value,
            ct: ct);

        return res.IsSuccess
            ? Ok(res)
            : StatusCode(ApiControllerHelper.StatusCodeFromError(res.ErrorCode), res);
    }

    [HttpGet("/api/officer/typos")]
    public async Task<IActionResult> ListOpenTypoRequests(CancellationToken ct)
    {
        var token = ApiControllerHelper.ExtractSessionToken(Request);
        var auth = await authService.RequireOfficerAsync(token, ct);
        if (!auth.IsSuccess || !auth.UserId.HasValue)
        {
            return ApiControllerHelper.AuthFailureResult(auth);
        }

        return Ok(await officerService.GetOpenTypoRequestsAsync(auth.UserId.Value, ct));
    }

    [HttpPost("/api/typos/{typoId:int}/resolution")]
    public async Task<IActionResult> ResolveTypoRequest(
        int typoId,
        [FromBody] TypoResolutionDto dto,
        CancellationToken ct)
    {
        var token = ApiControllerHelper.ExtractSessionToken(Request);
        var auth = await authService.RequireOfficerAsync(token, ct);
        if (!auth.IsSuccess || !auth.UserId.HasValue)
        {
            return ApiControllerHelper.AuthFailureResult(auth);
        }

        var res = await officerService.ResolveTypoAsync(
            auth.UserId.Value,
            typoId,
            dto.IsApproved!.Value,
            dto.Comment,
            ct);

        return res.IsSuccess
            ? Ok(res)
            : StatusCode(ApiControllerHelper.StatusCodeFromError(res.ErrorCode), res);
    }
}
