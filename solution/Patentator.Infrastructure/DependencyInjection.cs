using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Patentator.Application.Interfaces;
using Patentator.Infrastructure.Persistence;
using Patentator.Infrastructure.Repositories;

namespace Patentator.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddPatentInfrastructure(this IServiceCollection services, string connectionString) =>
        services.AddPatentInfrastructure(_ => connectionString);

    public static IServiceCollection AddPatentInfrastructure(
        this IServiceCollection services,
        Func<IServiceProvider, string> connectionStringFactory)
    {
        services.AddDbContext<AppDbContext>((sp, options) =>
            options.UseSqlite(connectionStringFactory(sp)));
        services.AddScoped<IPatentRepository, PatentRepository>();
        services.AddScoped<IPaymentGatewayClient, PaymentGatewayClient>();
        return services;
    }
}
