using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Contracts.Tenancy;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Modules.Payments.Core.PaymentAggregate;
using soft.square.net.WebApi.Modules.Payments.UseCases.Providers;

namespace soft.square.net.WebApi.Modules.Payments.UseCases.Payments;

public sealed record DifferenceDto(int Id, string Provider, string Kind, string State, string ProviderRef, string? IntentId, long? LocalAmountMinor,
    string? LocalCurrency, long? RemoteAmountMinor, string? RemoteCurrency, DateTimeOffset DetectedAt, string? ResolvedBy, DateTimeOffset? ResolvedAt, string? Note)
{
    public static DifferenceDto From(ReconciliationDifference d) => new(d.Id, d.Provider, d.Kind.ToString(), d.State.ToString(), d.ProviderRef, d.IntentId,
        d.LocalAmountMinor, d.LocalCurrency, d.RemoteAmountMinor, d.RemoteCurrency, d.DetectedAt, d.ResolvedBy, d.ResolvedAt, d.Note);
}

public sealed record DifferencePage(IReadOnlyList<DifferenceDto> Items, int Page, int PageSize, int Total);

/// <param name="Checked">Lines of the provider's report compared.</param>
/// <param name="Found">New differences recorded.</param>
/// <param name="AlreadyOpen">Differences that were found before and are still open (not recorded twice).</param>
public sealed record ReconcileResultDto(int Checked, int Found, int AlreadyOpen);

/// <summary>What a comparison found, before it is stored.</summary>
public sealed record Finding(DifferenceKind Kind, string ProviderRef, string? IntentId, long? LocalAmountMinor, string? LocalCurrency, long? RemoteAmountMinor, string? RemoteCurrency);

/// <summary>The comparison of a provider's report with our payments. Pure: no I/O, so the rules are tested alone.</summary>
public static class Reconciler
{
    /// <param name="intents">Our payments that have an attempt of the provider in the window, plus any the report names.</param>
    /// <param name="windowFrom">The window of the report; our paid attempts made inside it must appear in the report.</param>
    public static IReadOnlyList<Finding> Compare(string provider, IEnumerable<PaymentIntent> intents, IReadOnlyList<ProviderTransaction> report, DateTimeOffset windowFrom, DateTimeOffset windowTo)
    {
        var remote = report.GroupBy(r => r.ProviderRef).ToDictionary(g => g.Key, g => g.Last());
        var local = new Dictionary<string, (PaymentIntent Intent, PaymentAttempt Attempt)>();
        foreach (var intent in intents)
            foreach (var attempt in intent.Attempts.Where(a => a.Provider == provider && a.ProviderRef is not null))
                local[attempt.ProviderRef!] = (intent, attempt);

        var found = new List<Finding>();
        foreach (var (reference, r) in remote)
        {
            if (!local.TryGetValue(reference, out var mine))
            {
                if (r.Paid) found.Add(new Finding(DifferenceKind.UnknownAtProvider, reference, null, null, null, r.AmountMinor, r.Currency));
                continue;
            }
            var paidHere = mine.Attempt.State == AttemptState.Succeeded;
            if (r.Paid && !paidHere)
                found.Add(new Finding(DifferenceKind.PaidOnlyAtProvider, reference, mine.Intent.PublicId, mine.Intent.TotalMinor, mine.Intent.Currency, r.AmountMinor, r.Currency));
            else if (!r.Paid && paidHere)
                found.Add(new Finding(DifferenceKind.PaidOnlyHere, reference, mine.Intent.PublicId, mine.Intent.TotalMinor, mine.Intent.Currency, r.AmountMinor, r.Currency));
            else if (r.Paid && paidHere && (r.AmountMinor != mine.Intent.TotalMinor || !string.Equals(r.Currency, mine.Intent.Currency, StringComparison.OrdinalIgnoreCase)))
                found.Add(new Finding(DifferenceKind.AmountMismatch, reference, mine.Intent.PublicId, mine.Intent.TotalMinor, mine.Intent.Currency, r.AmountMinor, r.Currency));
        }
        // We say paid, the report does not list it at all (only for attempts made inside the window the report covers).
        foreach (var (reference, mine) in local)
            if (mine.Attempt.State == AttemptState.Succeeded && !remote.ContainsKey(reference) && mine.Attempt.CreatedAt >= windowFrom && mine.Attempt.CreatedAt < windowTo)
                found.Add(new Finding(DifferenceKind.PaidOnlyHere, reference, mine.Intent.PublicId, mine.Intent.TotalMinor, mine.Intent.Currency, null, null));
        return found;
    }
}

/// <summary>
/// Compare a provider's report for a time window with our payments and record every disagreement for review. The report comes
/// from the provider when the adapter can list transactions, or is imported (a person pastes or uploads the lines). Nothing is
/// changed in any payment: a difference is only a record until someone resolves it.
/// </summary>
public sealed record ReconcileCommand(string Provider, DateTimeOffset From, DateTimeOffset To, IReadOnlyList<ProviderTransaction>? Report) : ICommand<Result<ReconcileResultDto>>;

public sealed class ReconcileHandler(IReadRepository<PaymentIntent> intents, IReadRepository<ProviderAccount> accounts, IRepository<ReconciliationDifference> differences,
    IRepository<AuditEntry> audit, PaymentProviders providers, ISecretProtector secrets, ITenantContext tenant, IAccessScopes access, TimeProvider clock)
    : ICommandHandler<ReconcileCommand, Result<ReconcileResultDto>>
{
    public const int MaxWindowDays = 31, MaxLines = 10_000, BatchSize = 400;

    public async ValueTask<Result<ReconcileResultDto>> Handle(ReconcileCommand command, CancellationToken ct)
    {
        var provider = providers.Find(command.Provider);
        if (provider is null) return Result<ReconcileResultDto>.NotFound();
        if (command.To <= command.From || command.To - command.From > TimeSpan.FromDays(MaxWindowDays))
            return Result<ReconcileResultDto>.Invalid(new ValidationError($"The window is at most {MaxWindowDays} days and ends after it starts."));
        if (command.Report is { Count: > MaxLines })
            return Result<ReconcileResultDto>.Invalid(new ValidationError($"A report has at most {MaxLines} lines."));
        if (command.Report?.Any(r => string.IsNullOrWhiteSpace(r.ProviderRef) || r.ProviderRef.Length > 200 || r.AmountMinor < 0 || r.Currency is not { Length: 3 }) == true)
            return Result<ReconcileResultDto>.Invalid(new ValidationError("A line needs a reference (up to 200 characters), an amount of 0 or more and a 3 letter currency."));

        var report = command.Report;
        if (report is null)
        {
            var account = await accounts.FirstOrDefaultAsync(new AccountByProviderSpec(command.Provider), ct);
            if (account?.SecretProtected is null ||
                !secrets.TryUnprotect(PaymentSupport.ScopeOf(tenant, account.Provider), account.SecretProtected, out var secret) || secret is null)
                return Result<ReconcileResultDto>.Error("The payment provider is not set up.");
            try { report = await provider.ListTransactionsAsync(command.From, command.To, secret, ct); }
            catch (Exception e) when (e is HttpRequestException or TimeoutException)
            {
                return Result<ReconcileResultDto>.Unavailable("The payment provider did not answer; try again.");
            }
            if (report is null) return Result<ReconcileResultDto>.Invalid(new ValidationError("This provider cannot list its payments: import its report."));
        }

        var local = await intents.ListAsync(new IntentsWithAttemptsInSpec(command.Provider, command.From, command.To), ct);
        // Lines naming a payment made before the window still match it, so they are not reported as unknown.
        var known = local.SelectMany(i => i.Attempts).Select(a => a.ProviderRef).Where(r => r is not null).ToHashSet();
        var others = report.Select(r => r.ProviderRef).Distinct().Where(r => !known.Contains(r)).ToList();
        var all = local.ToList();
        foreach (var chunk in others.Chunk(BatchSize))
            all.AddRange(await intents.ListAsync(new IntentsByProviderRefsSpec(command.Provider, chunk), ct));

        var now = clock.GetUtcNow();
        var me = access.UserId is { Length: > 0 } u ? u : "system";
        int created = 0, existing = 0;
        foreach (var f in Reconciler.Compare(command.Provider, all.DistinctBy(i => i.PublicId), report, command.From, command.To))
        {
            if (await differences.AnyAsync(new OpenDifferenceSpec(command.Provider, f.ProviderRef, f.Kind), ct)) { existing++; continue; }
            await differences.AddAsync(ReconciliationDifference.Found(command.Provider, f.Kind, f.ProviderRef, f.IntentId, f.LocalAmountMinor, f.LocalCurrency,
                f.RemoteAmountMinor, f.RemoteCurrency, me, now), ct);
            created++;
        }
        await audit.AddAsync(AuditEntry.Record(me, "reconcile.run", command.Provider, $"{report.Count} lines, {created} new, {existing} already open", now), ct);
        return new ReconcileResultDto(report.Count, created, existing);
    }
}

/// <summary>The differences, newest first, optionally only the open or the resolved ones.</summary>
public sealed record ListDifferencesQuery(int Page, int PageSize, string? State) : IQuery<Result<DifferencePage>>;

public sealed class ListDifferencesHandler(IReadRepository<ReconciliationDifference> differences, IOptions<PaymentsOptions> options)
    : IQueryHandler<ListDifferencesQuery, Result<DifferencePage>>
{
    public async ValueTask<Result<DifferencePage>> Handle(ListDifferencesQuery q, CancellationToken ct)
    {
        if (q.Page < 1 || q.PageSize < 1 || q.PageSize > options.Value.MaxPageSize)
            return Result<DifferencePage>.Invalid(new ValidationError($"page is 1 or more, pageSize is 1 to {options.Value.MaxPageSize}."));
        DifferenceState? state = null;
        if (!string.IsNullOrEmpty(q.State))
        {
            if (!Enum.TryParse<DifferenceState>(q.State, true, out var parsed)) return Result<DifferencePage>.Invalid(new ValidationError("Unknown state."));
            state = parsed;
        }
        var items = await differences.ListAsync(new DifferencesPageSpec(q.Page, q.PageSize, state), ct);
        var total = await differences.CountAsync(new DifferencesPageSpec(q.Page, q.PageSize, state, paging: false), ct);
        return new DifferencePage([.. items.Select(DifferenceDto.From)], q.Page, q.PageSize, total);
    }
}

/// <summary>Close a difference after looking into it. The note says what was done; it is audited.</summary>
public sealed record ResolveDifferenceCommand(int Id, string Note) : ICommand<Result<DifferenceDto>>;

public sealed class ResolveDifferenceHandler(IRepository<ReconciliationDifference> differences, IRepository<AuditEntry> audit, IAccessScopes access, TimeProvider clock)
    : ICommandHandler<ResolveDifferenceCommand, Result<DifferenceDto>>
{
    public async ValueTask<Result<DifferenceDto>> Handle(ResolveDifferenceCommand command, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me) return Result<DifferenceDto>.Unauthorized("Sign in first.");
        var difference = await differences.GetByIdAsync(command.Id, ct);
        if (difference is null) return Result<DifferenceDto>.NotFound();
        var now = clock.GetUtcNow();
        difference.Resolve(me, command.Note, now); // 409 when already resolved, 400 without a note
        await differences.UpdateAsync(difference, ct);
        await audit.AddAsync(AuditEntry.Record(me, "difference.resolved", difference.ProviderRef, $"{difference.Kind}: {command.Note}", now), ct);
        return DifferenceDto.From(difference);
    }
}
