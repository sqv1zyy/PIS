using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Patentator.Application;
using Patentator.Application.Models;
using Patentator.Infrastructure;
using Patentator.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddPatentInfrastructure(sp =>
{
    var configuredConnection = sp.GetRequiredService<IConfiguration>().GetConnectionString("DefaultConnection");
    if (!string.IsNullOrWhiteSpace(configuredConnection))
    {
        return configuredConnection;
    }

    var env = sp.GetRequiredService<IHostEnvironment>();
    var dbPath = Path.GetFullPath(Path.Combine(env.ContentRootPath, "..", "data", "patentator.db"));
    Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
    return $"Data Source={dbPath}";
}, sp => sp.GetRequiredService<IConfiguration>().GetSection("BankGateway").Get<BankGatewayOptions>() ?? new BankGatewayOptions());
builder.Services.AddPatentApplication();

builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;
        options.JsonSerializerOptions.DictionaryKeyPolicy = JsonNamingPolicy.SnakeCaseLower;
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false));
    });

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.MigrateAsync();
    await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = ON;");
}

app.Use(async (context, next) =>
{
    try
    {
        await next();
    }
    catch (AuthenticationException ex)
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        await context.Response.WriteAsJsonAsync(new { error = ex.Message });
    }
    catch (UnauthorizedAccessException ex)
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        await context.Response.WriteAsJsonAsync(new { error = ex.Message });
    }
    catch (ConflictException ex)
    {
        context.Response.StatusCode = StatusCodes.Status409Conflict;
        await context.Response.WriteAsJsonAsync(new { error = ex.Message });
    }
    catch (InvalidOperationException ex)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        await context.Response.WriteAsJsonAsync(new { error = ex.Message });
    }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "Unhandled exception while processing {Method} {Path}", context.Request.Method, context.Request.Path);
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await context.Response.WriteAsJsonAsync(new { error = "Внутренняя ошибка сервера." });
    }
});

app.UseDefaultFiles();
app.UseStaticFiles();

app.Use(async (context, next) =>
{
    await next();
    if (context.Response.HasStarted ||
        context.Response.StatusCode != StatusCodes.Status404NotFound ||
        context.GetEndpoint() is not null)
    {
        return;
    }

    if (context.Request.Path.StartsWithSegments("/api"))
    {
        await context.Response.WriteAsJsonAsync(new { error = "Ресурс API не найден." });
        return;
    }

    if (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method))
    {
        var env = context.RequestServices.GetRequiredService<IWebHostEnvironment>();
        context.Response.StatusCode = StatusCodes.Status200OK;
        context.Response.ContentType = "text/html; charset=utf-8";
        await context.Response.SendFileAsync(Path.Combine(env.WebRootPath, "index.html"));
    }
});

app.MapControllers();

app.Run();

public partial class Program;
