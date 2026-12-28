using Microsoft.AspNetCore.Mvc;
using Patentator.Application.Interfaces;
using Patentator.Web.Models;

namespace Patentator.Web.Controllers;

[ApiController]
public class BankGatewayController(IPaymentGatewayClient gateway) : ControllerBase
{
    [HttpGet("/api/bank/sessions/{externalTxId}")]
    public async Task<IActionResult> GetSession(string externalTxId, CancellationToken ct)
    {
        var info = await gateway.GetSessionInfoAsync(externalTxId, ct);
        return info is null
            ? NotFound(new { error = "Платежная сессия не найдена." })
            : Ok(info);
    }

    [HttpPost("/api/bank/sessions/{externalTxId}/completion")]
    public async Task<IActionResult> CompleteSession(
        string externalTxId,
        [FromBody] BankCompletionDto dto,
        CancellationToken ct)
    {
        var updated = await gateway.CompleteSessionAsync(externalTxId, dto.Approved!.Value, ct);
        if (!updated)
        {
            return Conflict(new { error = "Платежная сессия не найдена или уже завершена." });
        }

        var info = await gateway.GetSessionInfoAsync(externalTxId, ct);
        return Ok(info);
    }
}
