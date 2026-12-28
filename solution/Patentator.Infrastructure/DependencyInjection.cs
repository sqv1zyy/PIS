using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Patentator.Application.Interfaces;
using Patentator.Infrastructure.Persistence;
using Patentator.Infrastructure.Repositories;

namespace Patentator.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddPatentInfrastructure(this IServiceCollection services, string connectionString)
    {
        services.AddDbContext<AppDbContext>(options => options.UseSqlite(connectionString));
        services.AddScoped<IPatentRepository, PatentRepository>();
        services.AddScoped<IPaymentGatewayClient, PaymentGatewayClient>();
        return services;
    }
}
