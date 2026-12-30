using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Patentator.Application.Interfaces;
using Patentator.Application.Models;
using Patentator.Infrastructure.Persistence;
using Patentator.Infrastructure.Repositories;

namespace Patentator.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddPatentInfrastructure(
        this IServiceCollection services,
        string connectionString,
        BankGatewayOptions? gatewayOptions = null) =>
        services.AddPatentInfrastructure(_ => connectionString, _ => gatewayOptions ?? new BankGatewayOptions());

    public static IServiceCollection AddPatentInfrastructure(
        this IServiceCollection services,
        Func<IServiceProvider, string> connectionStringFactory,
        Func<IServiceProvider, BankGatewayOptions>? gatewayOptionsFactory = null)
    {
        services.AddDbContext<AppDbContext>((sp, options) =>
            options.UseSqlite(connectionStringFactory(sp)));
        services.AddSingleton(sp => gatewayOptionsFactory?.Invoke(sp) ?? new BankGatewayOptions());
        services.AddScoped<IPatentRepository, PatentRepository>();
        services.AddScoped<IPaymentGatewayClient, PaymentGatewayClient>();
        return services;
    }
}
