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
});
builder.Services.AddPatentApplication();

builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;
        options.JsonSerializerOptions.DictionaryKeyPolicy = JsonNamingPolicy.SnakeCaseLower;
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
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
    catch (InvalidOperationException ex)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        await context.Response.WriteAsJsonAsync(new { error = ex.Message });
    }
    catch (Exception ex)
    {
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await context.Response.WriteAsJsonAsync(new { error = ex.Message });
    }
});

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapControllers();
app.MapFallbackToFile("/bank/pay/{externalTxId}", "index.html");
app.MapFallbackToFile("index.html");

app.Run();

public partial class Program;
