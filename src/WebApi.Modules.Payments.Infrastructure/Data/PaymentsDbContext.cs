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
    public DbSet<ReconciliationDifference> Differences => Set<ReconciliationDifference>();
    public DbSet<WorkflowOccurrence> WorkflowOccurrences => Set<WorkflowOccurrence>();
    public DbSet<WorkflowCommandRecord> WorkflowCommands => Set<WorkflowCommandRecord>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(Assembly.GetExecutingAssembly());
        // SQLite (the tests' database) cannot compare or order a DateTimeOffset in SQL; stored as a number it can, as on the real engines.
        if (Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite")
            foreach (var property in modelBuilder.Model.GetEntityTypes().SelectMany(t => t.GetProperties())
                         .Where(p => p.ClrType == typeof(DateTimeOffset) || p.ClrType == typeof(DateTimeOffset?)))
                property.SetValueConverter(new Microsoft.EntityFrameworkCore.Storage.ValueConversion.DateTimeOffsetToBinaryConverter());
    }
}
