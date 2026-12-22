namespace soft.square.net.WebApi.Modules.Payments.Core.PaymentAggregate;

public sealed class IntentByPublicIdSpec : Specification<PaymentIntent>
{
    public IntentByPublicIdSpec(string publicId) =>
        Query.Where(i => i.PublicId == publicId).Include(i => i.Lines).Include(i => i.Attempts).Include(i => i.Refunds);
}

public sealed class IntentByKeySpec : Specification<PaymentIntent>
{
    public IntentByKeySpec(string key) =>
        Query.Where(i => i.IdempotencyKey == key).Include(i => i.Lines).Include(i => i.Attempts).Include(i => i.Refunds);
}

/// <summary>One page of intents, newest first, optionally of one state.</summary>
public sealed class IntentsPageSpec : Specification<PaymentIntent>
{
    public IntentsPageSpec(int page, int pageSize, IntentState? state = null, bool paging = true)
    {
        Query.Where(i => state == null || i.State == state).OrderByDescending(i => i.CreatedAt).ThenByDescending(i => i.Id);
        if (paging) Query.Skip((page - 1) * pageSize).Take(pageSize);
    }
}

public sealed class AccountsSpec : Specification<ProviderAccount>
{
    public AccountsSpec() => Query.OrderBy(a => a.Provider);
}

public sealed class AccountByProviderSpec : Specification<ProviderAccount>
{
    public AccountByProviderSpec(string provider) => Query.Where(a => a.Provider == provider);
}

public sealed class EnabledAccountsSpec : Specification<ProviderAccount>
{
    public EnabledAccountsSpec() => Query.Where(a => a.Enabled).OrderBy(a => a.Provider);
}

public sealed class WebhookByEventSpec : Specification<WebhookEvent>
{
    public WebhookByEventSpec(string provider, string eventId) => Query.Where(w => w.Provider == provider && w.EventId == eventId);
}

public sealed class IntentByProviderRefSpec : Specification<PaymentIntent>
{
    public IntentByProviderRefSpec(string providerRef) =>
        Query.Where(i => i.Attempts.Any(a => a.ProviderRef == providerRef)).Include(i => i.Lines).Include(i => i.Attempts).Include(i => i.Refunds);
}

/// <summary>Payments with an attempt of one provider made in a time window (the local side of a reconciliation).</summary>
public sealed class IntentsWithAttemptsInSpec : Specification<PaymentIntent>
{
    public IntentsWithAttemptsInSpec(string provider, DateTimeOffset from, DateTimeOffset to) =>
        Query.Where(i => i.Attempts.Any(a => a.Provider == provider && a.CreatedAt >= from && a.CreatedAt < to)).Include(i => i.Attempts);
}

public sealed class DifferencesPageSpec : Specification<ReconciliationDifference>
{
    public DifferencesPageSpec(int page, int pageSize, DifferenceState? state, bool paging = true)
    {
        Query.Where(d => state == null || d.State == state).OrderByDescending(d => d.DetectedAt).ThenByDescending(d => d.Id);
        if (paging) Query.Skip((page - 1) * pageSize).Take(pageSize);
    }
}

public sealed class OpenDifferenceSpec : Specification<ReconciliationDifference>
{
    public OpenDifferenceSpec(string provider, string providerRef, DifferenceKind kind) =>
        Query.Where(d => d.Provider == provider && d.ProviderRef == providerRef && d.Kind == kind && d.State == DifferenceState.Open);
}

public sealed class IntentsByProviderRefsSpec : Specification<PaymentIntent>
{
    public IntentsByProviderRefsSpec(string provider, IReadOnlyCollection<string> refs) =>
        Query.Where(i => i.Attempts.Any(a => a.Provider == provider && a.ProviderRef != null && refs.Contains(a.ProviderRef))).Include(i => i.Attempts);
}

/// <summary>Open payments past their time, oldest first, a batch at a time (the sweep).</summary>
public sealed class ExpirableIntentsSpec : Specification<PaymentIntent>
{
    public ExpirableIntentsSpec(DateTimeOffset now, int take) =>
        Query.Where(i => (i.State == IntentState.Created || i.State == IntentState.AwaitingPayer || i.State == IntentState.Failed) && i.ExpiresAt <= now)
            .OrderBy(i => i.ExpiresAt).Include(i => i.Attempts).Take(take);
}

/// <summary>Everything one payer reference is on (the export and the erase of their personal data).</summary>
public sealed class IntentsByPayerSpec : Specification<PaymentIntent>
{
    public IntentsByPayerSpec(string payerRef, int take) =>
        Query.Where(i => i.PayerRef == payerRef).OrderByDescending(i => i.CreatedAt).Take(take);
}
