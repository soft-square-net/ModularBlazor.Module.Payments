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
