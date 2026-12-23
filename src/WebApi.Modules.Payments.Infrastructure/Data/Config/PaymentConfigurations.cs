using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using soft.square.net.WebApi.Modules.Payments.Core.PaymentAggregate;

namespace soft.square.net.WebApi.Modules.Payments.Infrastructure.Data.Config;

/// <summary>Column sizes shared by the mappings.</summary>
public static class DataSchemaConstants
{
    public const int UserIdLength = 128;
    public const int ProviderRefLength = 200;
}

public sealed class PaymentIntentConfiguration : IEntityTypeConfiguration<PaymentIntent>
{
    public void Configure(EntityTypeBuilder<PaymentIntent> i)
    {
        i.ToTable("intents");
        i.Property(x => x.PublicId).HasMaxLength(32);
        i.Property(x => x.SourceModule).HasMaxLength(100);
        i.Property(x => x.SourceKind).HasMaxLength(100);
        i.Property(x => x.SourceId).HasMaxLength(200);
        i.Property(x => x.DescriptionAr).HasMaxLength(PaymentIntent.TextLength);
        i.Property(x => x.DescriptionEn).HasMaxLength(PaymentIntent.TextLength);
        i.Property(x => x.Currency).HasMaxLength(3);
        i.Property(x => x.State).HasConversion<string>().HasMaxLength(20);
        i.Property(x => x.IdempotencyKey).HasMaxLength(PaymentIntent.KeyLength);
        i.Property(x => x.PayerRef).HasMaxLength(200);
        i.Property(x => x.UnitPath).HasMaxLength(UnitPathRules.MaxLength);
        i.Property(x => x.CreatedBy).HasMaxLength(DataSchemaConstants.UserIdLength);
        i.Property(x => x.ReceiptNumber).HasMaxLength(40);
        i.Property(x => x.Version).IsConcurrencyToken();
        i.HasIndex(x => x.PublicId).IsUnique();
        // One payment per request key and tenant: the idempotency guarantee holds even when two requests race.
        i.HasIndex(x => new { x.TenantId, x.IdempotencyKey }).IsUnique();
        i.HasIndex(x => new { x.State, x.CreatedAt });
        i.HasIndex(x => new { x.SourceModule, x.SourceKind, x.SourceId });
        i.Navigation(x => x.Lines).UsePropertyAccessMode(PropertyAccessMode.Field);
        i.Navigation(x => x.Attempts).UsePropertyAccessMode(PropertyAccessMode.Field);
        i.Navigation(x => x.Refunds).UsePropertyAccessMode(PropertyAccessMode.Field);
        i.HasMany(x => x.Lines).WithOne().OnDelete(DeleteBehavior.Cascade);
        i.HasMany(x => x.Attempts).WithOne().OnDelete(DeleteBehavior.Cascade);
        i.HasMany(x => x.Refunds).WithOne().OnDelete(DeleteBehavior.Cascade);
    }
}

public sealed class PaymentLineConfiguration : IEntityTypeConfiguration<PaymentLine>
{
    public void Configure(EntityTypeBuilder<PaymentLine> l)
    {
        l.ToTable("intent_lines");
        l.Property(x => x.Ref).HasMaxLength(PaymentIntent.RefLength);
        l.Property(x => x.Name).HasMaxLength(PaymentIntent.NameLength);
    }
}

public sealed class PaymentAttemptConfiguration : IEntityTypeConfiguration<PaymentAttempt>
{
    public void Configure(EntityTypeBuilder<PaymentAttempt> a)
    {
        a.ToTable("attempts");
        a.Property(x => x.Provider).HasMaxLength(ProviderAccount.KeyLength);
        a.Property(x => x.Method).HasMaxLength(20);
        a.Property(x => x.State).HasConversion<string>().HasMaxLength(20);
        a.Property(x => x.ProviderRef).HasMaxLength(DataSchemaConstants.ProviderRefLength);
        a.Property(x => x.ProviderTxnRef).HasMaxLength(100);
        a.Property(x => x.RedirectUrl).HasMaxLength(1000);
        a.Property(x => x.VoucherRef).HasMaxLength(100);
        a.Property(x => x.ProviderCode).HasMaxLength(64);
        a.HasIndex(x => x.ProviderRef);
    }
}

public sealed class RefundConfiguration : IEntityTypeConfiguration<Refund>
{
    public void Configure(EntityTypeBuilder<Refund> r)
    {
        r.ToTable("refunds");
        r.Property(x => x.Reason).HasMaxLength(PaymentIntent.TextLength);
        r.Property(x => x.RequestedBy).HasMaxLength(DataSchemaConstants.UserIdLength);
        r.Property(x => x.DecidedBy).HasMaxLength(DataSchemaConstants.UserIdLength);
        r.Property(x => x.State).HasConversion<string>().HasMaxLength(20);
        r.Property(x => x.ProviderRef).HasMaxLength(DataSchemaConstants.ProviderRefLength);
        r.Property(x => x.WorkflowRunId).HasMaxLength(128);
    }
}

public sealed class WorkflowOccurrenceConfiguration : IEntityTypeConfiguration<WorkflowOccurrence>
{
    public void Configure(EntityTypeBuilder<WorkflowOccurrence> o)
    {
        o.ToTable("workflow_occurrences");
        o.Property(x => x.PublicId).HasMaxLength(32);
        o.Property(x => x.Event).HasMaxLength(64);
        o.Property(x => x.RunId).HasMaxLength(128).IsConcurrencyToken();
        o.HasIndex(x => new { x.TenantId, x.PublicId }).IsUnique();
    }
}

public sealed class WorkflowCommandRecordConfiguration : IEntityTypeConfiguration<WorkflowCommandRecord>
{
    public void Configure(EntityTypeBuilder<WorkflowCommandRecord> c)
    {
        c.ToTable("workflow_commands");
        c.Property(x => x.CommandId).HasMaxLength(128);
        c.Property(x => x.RequestHash).HasMaxLength(64);
        c.HasIndex(x => new { x.TenantId, x.CommandId }).IsUnique();
    }
}

public sealed class ProviderAccountConfiguration : IEntityTypeConfiguration<ProviderAccount>
{
    public void Configure(EntityTypeBuilder<ProviderAccount> a)
    {
        a.ToTable("provider_accounts");
        a.Property(x => x.Provider).HasMaxLength(ProviderAccount.KeyLength);
        a.Property(x => x.Methods).HasMaxLength(200);
        // The protected value only (Data Protection output); bounded so every engine stores an ordinary string column.
        a.Property(x => x.SecretProtected).HasMaxLength(2000);
        a.Property(x => x.SecretHint).HasMaxLength(ProviderAccount.HintLength);
        a.Property(x => x.UpdatedBy).HasMaxLength(DataSchemaConstants.UserIdLength);
        a.Ignore(x => x.MethodList);
        a.HasIndex(x => new { x.TenantId, x.Provider }).IsUnique();
    }
}

public sealed class WebhookEventConfiguration : IEntityTypeConfiguration<WebhookEvent>
{
    public void Configure(EntityTypeBuilder<WebhookEvent> w)
    {
        w.ToTable("webhook_events");
        w.Property(x => x.Provider).HasMaxLength(ProviderAccount.KeyLength);
        w.Property(x => x.EventId).HasMaxLength(200);
        w.Property(x => x.BodySha256).HasMaxLength(64);
        w.Property(x => x.Outcome).HasMaxLength(40);
        w.HasIndex(x => new { x.TenantId, x.Provider, x.EventId }).IsUnique();
    }
}

public sealed class AuditEntryConfiguration : IEntityTypeConfiguration<AuditEntry>
{
    public void Configure(EntityTypeBuilder<AuditEntry> a)
    {
        a.ToTable("audit");
        a.Property(x => x.Actor).HasMaxLength(DataSchemaConstants.UserIdLength + 20);
        a.Property(x => x.Action).HasMaxLength(60);
        a.Property(x => x.Subject).HasMaxLength(200);
        a.Property(x => x.Detail).HasMaxLength(500);
        a.HasIndex(x => x.At);
    }
}

public sealed class ReconciliationDifferenceConfiguration : IEntityTypeConfiguration<ReconciliationDifference>
{
    public void Configure(EntityTypeBuilder<ReconciliationDifference> d)
    {
        d.ToTable("differences");
        d.Property(x => x.Provider).HasMaxLength(ProviderAccount.KeyLength);
        d.Property(x => x.Kind).HasConversion<string>().HasMaxLength(30);
        d.Property(x => x.State).HasConversion<string>().HasMaxLength(20);
        d.Property(x => x.ProviderRef).HasMaxLength(DataSchemaConstants.ProviderRefLength);
        d.Property(x => x.IntentId).HasMaxLength(32);
        d.Property(x => x.LocalCurrency).HasMaxLength(3);
        d.Property(x => x.RemoteCurrency).HasMaxLength(3);
        d.Property(x => x.DetectedBy).HasMaxLength(DataSchemaConstants.UserIdLength + 20);
        d.Property(x => x.ResolvedBy).HasMaxLength(DataSchemaConstants.UserIdLength);
        d.Property(x => x.Note).HasMaxLength(ReconciliationDifference.NoteLength);
        d.HasIndex(x => new { x.State, x.DetectedAt });
        d.HasIndex(x => new { x.Provider, x.ProviderRef, x.Kind });
    }
}
