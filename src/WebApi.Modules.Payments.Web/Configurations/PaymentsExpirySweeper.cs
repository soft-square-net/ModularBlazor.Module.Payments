using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Payments.UseCases;
using soft.square.net.WebApi.Modules.Payments.UseCases.Payments;

namespace soft.square.net.WebApi.Modules.Payments.Web.Configurations;

/// <summary>
/// Closes the payments that ran out of time, for every active tenant, every <see cref="PaymentsOptions.SweepInterval"/> (a minute
/// after the module loads), in a tenant scope of the module's own provider: the same command the staff "sweep" route sends, so each
/// expired payment publishes <c>payments.intent-expired.v1</c> and is audited as "system". Off while the setting is 0. Safe on
/// every replica: a second run finds nothing left. Takes <see cref="ILoggerFactory"/>, like the other modules' sweepers.
/// </summary>
internal sealed class PaymentsExpirySweeper(IServiceProvider services, ITenantDirectory tenants, IOptions<PaymentsOptions> options, TimeProvider clock,
    ILoggerFactory loggers) : BackgroundService
{
    /// <summary>At most this many batches per tenant per pass, so one busy tenant cannot hold the others up; the next pass goes on.</summary>
    internal const int MaxBatchesPerPass = 20;

    private readonly ILogger _log = loggers.CreateLogger("soft.square.net.WebApi.Modules.Payments.ExpirySweeper");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = options.Value.SweepInterval;
        if (interval <= TimeSpan.Zero) return;
        var wait = interval < TimeSpan.FromMinutes(1) ? interval : TimeSpan.FromMinutes(1);
        try
        {
            while (true)
            {
                await Task.Delay(wait, clock, stoppingToken);
                await SweepAllAsync(stoppingToken);
                wait = options.Value.SweepInterval is { } next && next > TimeSpan.Zero ? next : interval;
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    internal async Task SweepAllAsync(CancellationToken ct)
    {
        foreach (var tenant in tenants.All.Where(t => t.IsActive))
        {
            try
            {
                var total = 0;
                for (var batch = 0; batch < MaxBatchesPerPass && !ct.IsCancellationRequested; batch++)
                {
                    await using var scope = services.CreateTenantScope(tenant);
                    var result = await scope.ServiceProvider.GetRequiredService<ISender>().Send(new ExpireStalePaymentsCommand(), ct);
                    if (!result.IsSuccess) break;
                    total += result.Value.Expired;
                    if (!result.Value.More) break;
                }
                if (total > 0) _log.LogInformation("Payments expiry sweep in {Tenant}: {Count} payments closed.", tenant.Id, total);
            }
            catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                // Typically: the tenant's migration has not created the payments tables yet.
                _log.LogWarning(e, "Payments expiry sweep of {Tenant} failed; it runs again in {Interval}.", tenant.Id, options.Value.SweepInterval);
            }
        }
    }
}
