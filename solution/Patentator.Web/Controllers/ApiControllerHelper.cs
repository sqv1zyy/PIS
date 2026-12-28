using Microsoft.AspNetCore.Mvc;
using Patentator.Application.Models;
using Patentator.Domain.Enums;
using Patentator.Domain.Models;
using Patentator.Web.Models;

namespace Patentator.Web.Controllers;

internal static class ApiControllerHelper
{
    public const string SessionCookieName = "patentator_session";

    public static string ExtractSessionToken(HttpRequest request)
    {
        var authHeader = request.Headers.Authorization.ToString();
        if (authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return authHeader["Bearer ".Length..].Trim();
        }

        if (request.Cookies.TryGetValue(SessionCookieName, out var cookieToken) &&
            !string.IsNullOrWhiteSpace(cookieToken))
        {
            return cookieToken.Trim();
        }

        return string.Empty;
    }

    public static int StatusCodeFromError(string errorCode) => errorCode switch
    {
        "UNAUTHORIZED" => StatusCodes.Status401Unauthorized,
        "FORBIDDEN" => StatusCodes.Status403Forbidden,
        "NOT_FOUND" => StatusCodes.Status404NotFound,
        "CONFLICT" => StatusCodes.Status409Conflict,
        "INTERNAL" => StatusCodes.Status500InternalServerError,
        _ => StatusCodes.Status400BadRequest
    };

    public static ObjectResult AuthFailureResult(AuthResult auth) =>
        new(new { error = auth.ErrorMessage, error_code = auth.ErrorCode })
        {
            StatusCode = StatusCodeFromError(auth.ErrorCode)
        };

    public static bool TryDecodeDocuments(
        IEnumerable<DocumentUploadDto> dtos,
        out List<NewDocument> docs,
        out string errorMessage)
    {
        docs = [];
        foreach (var dto in dtos)
        {
            if (!dto.DocType.HasValue)
            {
                errorMessage = "Укажите тип документа.";
                return false;
            }

            byte[] content = [];
            if (!string.IsNullOrEmpty(dto.ContentBase64))
            {
                try
                {
                    content = Convert.FromBase64String(dto.ContentBase64);
                }
                catch (FormatException)
                {
                    errorMessage = $"Некорректное содержимое файла '{dto.FileName}' (ожидается base64).";
                    return false;
                }
            }

            docs.Add(new NewDocument(dto.DocType.Value, dto.FileName.Trim(), content));
        }

        errorMessage = string.Empty;
        return true;
    }
}
