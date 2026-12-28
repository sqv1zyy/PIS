using Microsoft.AspNetCore.Mvc;
using Patentator.Application.Models;
using Patentator.Application.Services;
using Patentator.Web.Models;

namespace Patentator.Web.Controllers;

[ApiController]
public class AuthController(AuthService authService) : ControllerBase
{
    [HttpPost("/api/sms-confirmations")]
    public async Task<IActionResult> RequestSmsCode([FromBody] RequestSmsDto dto, CancellationToken ct)
    {
        var res = await authService.RequestSmsCodeAsync(dto.Phone, ct);
        return res.IsSuccess
            ? StatusCode(StatusCodes.Status201Created, res)
            : StatusCode(ApiControllerHelper.StatusCodeFromError(res.ErrorCode), res);
    }

    [HttpPost("/api/users")]
    public async Task<IActionResult> Register([FromBody] RegisterDto dto, CancellationToken ct)
    {
        var cmd = new RegisterProfileCommand(
            dto.Phone,
            dto.SmsCode,
            dto.FullName,
            dto.BirthDate!.Value,
            dto.Citizenship,
            dto.PassportSeries,
            dto.PassportNumber,
            dto.IsHqs,
            dto.IsHqsFamily,
            dto.IsResettlement,
            dto.IsResettlementFamily,
            dto.EntryDate!.Value,
            dto.StayAddress);

        var res = await authService.RegisterAsync(cmd, ct);
        if (!res.IsSuccess)
        {
            return StatusCode(ApiControllerHelper.StatusCodeFromError(res.ErrorCode), res);
        }

        SetSessionCookie(res.SessionToken);
        return StatusCode(StatusCodes.Status201Created, res);
    }

    [HttpPost("/api/sessions")]
    public async Task<IActionResult> Login([FromBody] LoginDto dto, CancellationToken ct)
    {
        var res = await authService.LoginAsync(dto.Phone, dto.SmsCode, ct);
        if (!res.IsSuccess)
        {
            return StatusCode(ApiControllerHelper.StatusCodeFromError(res.ErrorCode), res);
        }

        SetSessionCookie(res.SessionToken);
        return StatusCode(StatusCodes.Status201Created, res);
    }

    [HttpDelete("/api/sessions/current")]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        var token = ApiControllerHelper.ExtractSessionToken(Request);
        await authService.LogoutAsync(token, ct);
        Response.Cookies.Delete(ApiControllerHelper.SessionCookieName);
        return NoContent();
    }

    [HttpGet("/api/me")]
    public async Task<IActionResult> GetMe(CancellationToken ct)
    {
        var token = ApiControllerHelper.ExtractSessionToken(Request);
        var auth = await authService.RequireAnyUserAsync(token, ct);
        if (!auth.IsSuccess)
        {
            return ApiControllerHelper.AuthFailureResult(auth);
        }

        var user = await authService.GetCurrentUserAsync(token, ct);
        if (user is null)
        {
            return Unauthorized(new { error = "Пользователь не найден." });
        }

        return Ok(user);
    }

    private void SetSessionCookie(string token)
    {
        Response.Cookies.Append(
            ApiControllerHelper.SessionCookieName,
            token,
            new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Lax,
                Path = "/"
            });
    }
}
