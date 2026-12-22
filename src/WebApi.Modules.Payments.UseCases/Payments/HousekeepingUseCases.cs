using System.Security.Cryptography;
using System.Text;
using soft.square.net.WebApi.Modules.Payments.Core.Contracts;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Payments.Core.PaymentAggregate;

namespace soft.square.net.WebApi.Modules.Payments.UseCases.Payments;

public sealed record SweepResultDto(int Expired, bool More);

/// <summary>
/// Close the payments that ran out of time (what the checkout page does for one payment when it is opened, for all of them):
/// each becomes expired, its open attempts abandoned, and <c>payments.intent-expired.v1</c> is published so the module that
/// asked can let go of the order. A batch at a time; <c>More</c> says to call again. Safe to repeat and to run from a scheduler.
/// </summary>
public sealed record ExpireStalePaymentsCommand : ICommand<Result<SweepResultDto>>;

public sealed class ExpireStalePaymentsHandler(IRepository<PaymentIntent> intents, IRepository<AuditEntry> audit, IAccessScopes access, IIntegrationEvents events, TimeProvider clock)
    : ICommandHandler<ExpireStalePaymentsCommand, Result<SweepResultDto>>
{
    public const int BatchSize = 100;

    public async ValueTask<Result<SweepResultDto>> Handle(ExpireStalePaymentsCommand command, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var batch = await intents.ListAsync(new ExpirableIntentsSpec(now, BatchSize), ct);
        var expired = 0;
        foreach (var intent in batch)
        {
            if (!intent.Expire(now)) continue;
            PaymentSupport.Publish(events, PaymentEvents.IntentExpired, intent, now);
            await intents.UpdateAsync(intent, ct);
            expired++;
        }
        if (expired > 0)
            await audit.AddAsync(AuditEntry.Record(access.UserId is { Length: > 0 } u ? u : "system", "sweep.expired", "payments", $"{expired} payments", now), ct);
        return new SweepResultDto(expired, batch.Count == BatchSize);
    }
}

public sealed record PayerExportDto(string PayerRef, IReadOnlyList<IntentSummaryDto> Payments);

/// <summary>The payments held for one payer reference (at most 500, newest first). The export is audited: who looked, not what.</summary>
public sealed record ExportPayerDataQuery(string PayerRef) : IQuery<Result<PayerExportDto>>;

public sealed class ExportPayerDataHandler(IReadRepository<PaymentIntent> intents, IRepository<AuditEntry> audit, IAccessScopes access, TimeProvider clock)
    : IQueryHandler<ExportPayerDataQuery, Result<PayerExportDto>>
{
    public const int MaxPayments = 500;

    public async ValueTask<Result<PayerExportDto>> Handle(ExportPayerDataQuery q, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(q.PayerRef) || q.PayerRef.Length > 200) return Result<PayerExportDto>.Invalid(new ValidationError("A payer reference is needed (up to 200 characters)."));
        var found = await intents.ListAsync(new IntentsByPayerSpec(q.PayerRef, MaxPayments), ct);
        await audit.AddAsync(AuditEntry.Record(access.UserId is { Length: > 0 } u ? u : "system", "pii.export", Fingerprint(q.PayerRef), $"{found.Count} payments", clock.GetUtcNow()), ct);
        return new PayerExportDto(q.PayerRef, [.. found.Select(IntentSummaryDto.From)]);
    }

    /// <summary>What the audit keeps of a payer reference: a short hash, never the reference itself (it is the personal data being asked about).</summary>
    internal static string Fingerprint(string payerRef) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payerRef)))[..12].ToLowerInvariant();
}

/// <summary>Erase one payer's reference from all their payments. Amounts, lines, receipts, attempts and refunds stay.</summary>
public sealed record ErasePayerDataCommand(string PayerRef) : ICommand<Result<int>>;

public sealed class ErasePayerDataHandler(IRepository<PaymentIntent> intents, IRepository<AuditEntry> audit, IAccessScopes access, TimeProvider clock)
    : ICommandHandler<ErasePayerDataCommand, Result<int>>
{
    public async ValueTask<Result<int>> Handle(ErasePayerDataCommand command, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(command.PayerRef) || command.PayerRef.Length > 200) return Result<int>.Invalid(new ValidationError("A payer reference is needed (up to 200 characters)."));
        var now = clock.GetUtcNow();
        var found = await intents.ListAsync(new IntentsByPayerSpec(command.PayerRef, ExportPayerDataHandler.MaxPayments), ct);
        var cleared = 0;
        foreach (var intent in found)
            if (intent.AnonymizePayer(now)) { await intents.UpdateAsync(intent, ct); cleared++; }
        await audit.AddAsync(AuditEntry.Record(access.UserId is { Length: > 0 } u ? u : "system", "pii.erase", ExportPayerDataHandler.Fingerprint(command.PayerRef), $"{cleared} payments", now), ct);
        return cleared;
    }
}
