using Microsoft.Extensions.DependencyInjection;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.Payments.Infrastructure.Data;

namespace soft.square.net.WebApi.Modules.Payments.Infrastructure;

public static class InfrastructureServiceExtensions
{
    /// <summary>
    /// The module's data access, in the module's own container: the tenant DbContext, repositories for every aggregate
    /// root, and the integration outbox (the module publishes <c>payments.*</c> events after commit).
    /// </summary>
    public static IServiceCollection AddInfrastructureServices(this IServiceCollection services)
    {
        services.AddTenantDbContext<PaymentsDbContext>();
        services.AddIntegrationEvents<PaymentsDbContext>(o => o.Source = "payments");
        return services;
    }
}
