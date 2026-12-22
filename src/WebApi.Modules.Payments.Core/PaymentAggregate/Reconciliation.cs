namespace soft.square.net.WebApi.Modules.Payments.Core.PaymentAggregate;

/// <summary>How our records and a provider's report disagree.</summary>
public enum DifferenceKind
{
    /// <summary>The provider reports a paid payment that we have no payment for.</summary>
    UnknownAtProvider,
    /// <summary>The provider says paid, we say not (a webhook was lost, or the payment is still waiting).</summary>
    PaidOnlyAtProvider,
    /// <summary>We say paid, the provider does not list it as paid.</summary>
    PaidOnlyHere,
    /// <summary>Both say paid, but the amount or the currency differs.</summary>
    AmountMismatch
}

public enum DifferenceState { Open, Resolved }

/// <summary>
/// One disagreement found by a reconciliation run. It is a record for a person to review: the run never changes a payment.
/// A run that finds the same difference again does not add a second one while the first is open.
/// </summary>
public sealed class ReconciliationDifference : AggregateRoot<int>, ITenantOwned
{
    public const int NoteLength = 300;

    private ReconciliationDifference() { }

    public string TenantId { get; set; } = "";
    public string Provider { get; private set; } = "";
    public DifferenceKind Kind { get; private set; }
    public DifferenceState State { get; private set; }
    public string ProviderRef { get; private set; } = "";
    /// <summary>Our payment's public id, when we have one for the reference.</summary>
    public string? IntentId { get; private set; }
    public long? LocalAmountMinor { get; private set; }
    public long? RemoteAmountMinor { get; private set; }
    public string? LocalCurrency { get; private set; }
    public string? RemoteCurrency { get; private set; }
    public DateTimeOffset DetectedAt { get; private set; }
    public string DetectedBy { get; private set; } = "";
    public string? ResolvedBy { get; private set; }
    public DateTimeOffset? ResolvedAt { get; private set; }
    public string? Note { get; private set; }

    public static ReconciliationDifference Found(string provider, DifferenceKind kind, string providerRef, string? intentId,
        long? localAmount, string? localCurrency, long? remoteAmount, string? remoteCurrency, string by, DateTimeOffset now) =>
        new()
        {
            Provider = provider, Kind = kind, ProviderRef = providerRef, IntentId = intentId, LocalAmountMinor = localAmount, LocalCurrency = localCurrency,
            RemoteAmountMinor = remoteAmount, RemoteCurrency = remoteCurrency, DetectedAt = now, DetectedBy = by
        };

    /// <summary>Close the difference after a person looked at it. The reason is required: "fixed at the provider", "refunded by hand"...</summary>
    public void Resolve(string by, string note, DateTimeOffset now)
    {
        if (State == DifferenceState.Resolved) throw new DomainException("The difference is already resolved.");
        if (string.IsNullOrWhiteSpace(note)) throw new DomainException("Say what was done about the difference.");
        State = DifferenceState.Resolved;
        ResolvedBy = by; ResolvedAt = now;
        Note = note.Trim().Length > NoteLength ? note.Trim()[..NoteLength] : note.Trim();
    }
}
