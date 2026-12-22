using System.Reflection;
using Microsoft.EntityFrameworkCore;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.Payments.Core.PaymentAggregate;

namespace soft.square.net.WebApi.Modules.Payments.Infrastructure.Data;

/// <summary>
/// The module's tenant data: schema "payments" in each tenant's database (table prefix on engines without schemas).
/// Maps the platform's integration outbox (the module publishes <c>payments.*</c> events and subscribes to nothing).
/// No entity has a column that could hold a card number, expiry or CVV.
/// </summary>
public sealed class PaymentsDbContext(DbContextOptions<PaymentsDbContext> options, ITenantContext tenant) : TenantDbContext(options, tenant)
{
    protected override string Schema => "payments";

    protected override bool UsesIntegrationEvents => true;

    public DbSet<PaymentIntent> Intents => Set<PaymentIntent>();
    public DbSet<ProviderAccount> ProviderAccounts => Set<ProviderAccount>();
    public DbSet<WebhookEvent> WebhookEvents => Set<WebhookEvent>();
    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();

    protected override void ConfigureModel(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(Assembly.GetExecutingAssembly());
}
