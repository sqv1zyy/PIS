using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace Patentator.Tests;

public sealed class PatentatorWebFactory(IDictionary<string, string?>? extraSettings = null)
    : WebApplicationFactory<Program>, IAsyncDisposable
{
    public string DbPath { get; } = Path.Combine(
        Path.GetTempPath(),
        $"patentator_web_test_{Guid.NewGuid():N}.db");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureAppConfiguration((_, config) =>
        {
            var settings = new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = $"Data Source={DbPath}"
            };
            if (extraSettings is not null)
            {
                foreach (var kv in extraSettings)
                {
                    settings[kv.Key] = kv.Value;
                }
            }
            config.AddInMemoryCollection(settings);
        });
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            var path = DbPath + suffix;
            if (File.Exists(path))
            {
                try { File.Delete(path); } catch { /* best-effort temp cleanup */ }
            }
        }
    }
}
