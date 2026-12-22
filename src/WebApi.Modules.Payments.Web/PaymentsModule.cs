using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.WebApi.Contracts;
using soft.square.net.WebApi.Modules.Payments.Web.Configurations;

namespace soft.square.net.WebApi.Modules.Payments.Web;

/// <summary>
/// The module: its manifest (id, name, version, route prefix, default settings, permissions) and its services.
/// This is the composition root (the Ardalis template's Program.cs): the runtime creates it, reads the manifest and
/// calls <see cref="ConfigureServices"/> on the module's own container; the endpoints are in
/// <see cref="PaymentsRoutes"/>, mapped under <c>/api/payments</c>. Tenant data, schema "payments".
/// </summary>
public sealed class PaymentsModule : IRuntimeModule
{
    public ModuleManifest Manifest { get; } = new("payments", "Payments", "0.1.0", "payments")
    {
        Description = "Online payments: payment requests from other modules, hosted checkout, provider adapters, refunds. Card data is never stored.",
        DefaultSettings = new Dictionary<string, string?> { ["Payments:MaxPageSize"] = "100", ["Payments:FakeProviderEnabled"] = "false" },
        Permissions = PaymentsPermissions.All
    };

    public void ConfigureServices(IServiceCollection services, IConfiguration settings) => services.AddServiceConfigs(settings);
}
