using Microsoft.AspNetCore.Mvc;
using Patentator.Application.Interfaces;
using Patentator.Application.Models;
using Patentator.Application.Services;

namespace Patentator.Web.Controllers;

[ApiController]
public class BankGatewayController(
    AuthService authService,
    IPaymentGatewayClient gateway) : ControllerBase
{
    [HttpGet("/api/bank/sessions/{externalTxId}")]
    public async Task<IActionResult> GetSession(string externalTxId, CancellationToken ct)
    {
        var token = ApiControllerHelper.ExtractSessionToken(Request);
        var auth = await authService.RequireApplicantAsync(token, ct);
        if (!auth.IsSuccess || !auth.UserId.HasValue)
        {
            return ApiControllerHelper.AuthFailureResult(auth);
        }

        var info = await gateway.GetSessionInfoAsync(externalTxId, ct);
        if (info is null)
        {
            return NotFound(new { error = "Платежная сессия не найдена." });
        }

        if (info.ApplicantId != auth.UserId.Value)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { error = "Доступ к платежной сессии запрещен." });
        }

        return Ok(info);
    }

    [HttpPost("/api/bank/sessions/{externalTxId}/completion")]
    public async Task<IActionResult> CompleteSession(string externalTxId, CancellationToken ct)
    {
        var token = ApiControllerHelper.ExtractSessionToken(Request);
        var auth = await authService.RequireApplicantAsync(token, ct);
        if (!auth.IsSuccess || !auth.UserId.HasValue)
        {
            return ApiControllerHelper.AuthFailureResult(auth);
        }

        var result = await gateway.ProcessSessionAsync(externalTxId, auth.UserId.Value, ct);
        return result.Status switch
        {
            BankCompletionStatus.NotFound => NotFound(new { error = "Платежная сессия не найдена." }),
            BankCompletionStatus.Forbidden => StatusCode(StatusCodes.Status403Forbidden, new { error = "Доступ к платежной сессии запрещен." }),
            BankCompletionStatus.AlreadyCompleted => Conflict(new { error = "Платежная сессия уже завершена." }),
            _ => Ok(result.Session)
        };
    }
}
