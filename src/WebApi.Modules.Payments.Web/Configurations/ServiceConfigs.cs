using soft.square.net.WebApi.Contracts.Workflows;
using soft.square.net.WebApi.Modules.Payments.Web.Payments;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.WebApi.Modules.Payments.Infrastructure;
using soft.square.net.WebApi.Modules.Payments.UseCases.Providers;
using soft.square.net.WebApi.Modules.Payments.UseCases.Providers.Fake;
using soft.square.net.WebApi.Modules.Payments.UseCases.Providers.Paymob;
using soft.square.net.WebApi.Modules.Payments.UseCases.Providers.PayPal;

namespace soft.square.net.WebApi.Modules.Payments.Web.Configurations;

public static class ServiceConfigs
{
    /// <summary>
    /// Everything the module registers, in the module's own container (never the host's): settings, data access, any
    /// services the use cases share, and the mediator with every handler.
    /// </summary>
    public static IServiceCollection AddServiceConfigs(this IServiceCollection services, IConfiguration settings)
    {
        services.Configure<PaymentsOptions>(settings.GetSection("Payments"));
        services.AddInfrastructureServices();

        // Provider adapters: the fake one only when the setting turns it on (development and tests; no network, no real key).
        if (settings.GetValue<bool>("Payments:FakeProviderEnabled"))
            services.AddSingleton<IPaymentProvider, FakePaymentProvider>();
        // Paymob (Egypt): always available as an adapter; it only works for a tenant that saved a Paymob account.
        services.AddHttpClient<PaymobPaymentProvider>(c => c.Timeout = TimeSpan.FromSeconds(20));
        services.AddTransient<IPaymentProvider>(sp => sp.GetRequiredService<PaymobPaymentProvider>());
        services.AddHttpClient<PayPalPaymentProvider>(c => c.Timeout = TimeSpan.FromSeconds(20));
        services.AddTransient<IPaymentProvider>(sp => sp.GetRequiredService<PayPalPaymentProvider>());
        services.AddScoped<PaymentProviders>();
        services.AddScoped<PaymentsWorkflowRecords>();
        services.AddScoped<WorkflowCommandGuard>();
        services.AddScoped<WorkflowEventGuard>();
        services.AddScoped<WorkflowApproversGuard>();

        services.AddHostedService<PaymentsExpirySweeper>();

        services.AddMediatorSourceGen();
        return services;
    }
}
