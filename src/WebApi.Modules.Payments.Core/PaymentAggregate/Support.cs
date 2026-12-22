namespace soft.square.net.WebApi.Modules.Payments.Core.PaymentAggregate;

/// <summary>A tenant's connection to one provider: the key, the mode, the methods it serves, and the secret as a protected value only.</summary>
public sealed class ProviderAccount : AggregateRoot<int>, ITenantOwned
{
    public const int KeyLength = 40, HintLength = 8;

    private ProviderAccount() { }

    public string TenantId { get; set; } = "";
    /// <summary>The provider's key: <c>fake</c>, later <c>paymob</c>, <c>kashier</c>, <c>fawry</c>, <c>paypal</c>.</summary>
    public string Provider { get; private set; } = "";
    public bool Live { get; private set; }
    public bool Enabled { get; private set; }
    /// <summary>Comma separated <see cref="PaymentMethods"/>.</summary>
    public string Methods { get; private set; } = "";
    /// <summary>The secret protected by <c>ISecretProtector</c>; never returned by any endpoint.</summary>
    public string? SecretProtected { get; private set; }
    /// <summary>The last characters of the secret, for the screen ("has a value, ends with ...").</summary>
    public string? SecretHint { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public string UpdatedBy { get; private set; } = "";

    public IReadOnlyList<string> MethodList => Methods.Split(',', StringSplitOptions.RemoveEmptyEntries);

    public static ProviderAccount Create(string provider, string by, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(provider) || provider.Length > KeyLength) throw new DomainException("A provider account needs a provider key.");
        return new ProviderAccount { Provider = provider.Trim().ToLowerInvariant(), UpdatedAt = now, UpdatedBy = by };
    }

    public void Configure(bool live, bool enabled, IEnumerable<string> methods, string by, DateTimeOffset now)
    {
        var list = methods.Distinct().ToList();
        if (list.Any(m => !PaymentMethods.All.Contains(m))) throw new DomainException("A method is not known.");
        if (live && Provider == "fake") throw new DomainException("The fake provider is never live.");
        Live = live; Enabled = enabled; Methods = string.Join(',', list); UpdatedBy = by; UpdatedAt = now;
    }

    public void SetSecret(string protectedValue, string hint, string by, DateTimeOffset now)
    {
        SecretProtected = protectedValue;
        SecretHint = hint.Length > HintLength ? hint[^HintLength..] : hint;
        UpdatedBy = by; UpdatedAt = now;
    }
}

/// <summary>A provider report already received. The unique (provider, event id) makes a replay harmless.</summary>
public sealed class WebhookEvent : AggregateRoot<int>, ITenantOwned
{
    private WebhookEvent() { }

    public string TenantId { get; set; } = "";
    public string Provider { get; private set; } = "";
    public string EventId { get; private set; } = "";
    public string BodySha256 { get; private set; } = "";
    public DateTimeOffset ReceivedAt { get; private set; }
    /// <summary>What the module did with it (an <see cref="ApplyOutcome"/> name, or <c>RejectedSignature</c>).</summary>
    public string Outcome { get; private set; } = "";

    public static WebhookEvent Receive(string provider, string eventId, string bodySha256, string outcome, DateTimeOffset now) =>
        new() { Provider = provider, EventId = eventId, BodySha256 = bodySha256, Outcome = outcome, ReceivedAt = now };

    public void SetOutcome(string outcome) => Outcome = outcome;
}

/// <summary>Append-only: who did what to what. Refunds, provider-account edits and manual fixes are always audited.</summary>
public sealed class AuditEntry : AggregateRoot<long>, ITenantOwned
{
    private AuditEntry() { }

    public string TenantId { get; set; } = "";
    public DateTimeOffset At { get; private set; }
    public string Actor { get; private set; } = "";
    public string Action { get; private set; } = "";
    public string Subject { get; private set; } = "";
    /// <summary>A short text; never a secret, never card data.</summary>
    public string Detail { get; private set; } = "";

    public static AuditEntry Record(string actor, string action, string subject, string? detail, DateTimeOffset now) =>
        new() { Actor = actor, Action = action, Subject = subject, Detail = detail is { Length: > 500 } ? detail[..500] : detail ?? "", At = now };
}
