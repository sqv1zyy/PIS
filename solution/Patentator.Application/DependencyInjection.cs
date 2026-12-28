using Microsoft.Extensions.DependencyInjection;
using Patentator.Application.Services;

namespace Patentator.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddPatentApplication(this IServiceCollection services)
    {
        services.AddScoped<AuthService>();
        services.AddScoped<PatentApplicationService>();
        services.AddScoped<PatentOfficerService>();
        return services;
    }
}
