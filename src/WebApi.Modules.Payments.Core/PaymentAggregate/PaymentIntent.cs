namespace soft.square.net.WebApi.Modules.Payments.Core.PaymentAggregate;

public enum IntentState { Created, AwaitingPayer, Succeeded, Failed, Expired, Cancelled }

public enum AttemptState { Started, Succeeded, Failed, Abandoned }

public enum RefundState { Requested, Completed, Failed }

/// <summary>What happened when a provider report (webhook or status check) was applied to an intent.</summary>
public enum ApplyOutcome
{
    /// <summary>The intent changed.</summary>
    Applied,
    /// <summary>Already known; nothing changed (a replayed webhook).</summary>
    Duplicate,
    /// <summary>Contradicts the intent's state (a "failed" after "succeeded"); recorded by the caller, not applied.</summary>
    Ignored,
    /// <summary>The amount or currency is not the intent's: not applied, needs a person.</summary>
    Mismatch,
    /// <summary>No attempt has this provider reference.</summary>
    UnknownAttempt
}

/// <summary>One line of an intent's order. The tax is computed when the intent is created and kept, so a later rate change does not alter it.</summary>
public sealed class PaymentLine : EntityBase<int>, ITenantOwned
{
    private PaymentLine() { }

    public string TenantId { get; set; } = "";
    public string Ref { get; private set; } = "";
    public string Name { get; private set; } = "";
    public int Quantity { get; private set; }
    public long UnitPriceMinor { get; private set; }
    public int TaxRateBasisPoints { get; private set; }
    public long NetMinor { get; private set; }
    public long TaxMinor { get; private set; }

    internal static PaymentLine Create(string @ref, string name, int quantity, long unitPriceMinor, int taxRateBasisPoints)
    {
        if (string.IsNullOrWhiteSpace(@ref) || @ref.Length > PaymentIntent.RefLength) throw new DomainException("A line needs a reference.");
        if (string.IsNullOrWhiteSpace(name) || name.Length > PaymentIntent.NameLength) throw new DomainException("A line needs a name.");
        if (quantity is < 1 or > 10_000) throw new DomainException("A line's quantity is between 1 and 10000.");
        if (unitPriceMinor is < 0 or > 100_000_000_000) throw new DomainException("A line's price is not valid.");
        if (taxRateBasisPoints is < 0 or > 10_000) throw new DomainException("A tax rate is between 0 and 100 percent.");
        var net = checked(quantity * unitPriceMinor);
        return new PaymentLine
        {
            Ref = @ref.Trim(), Name = name.Trim(), Quantity = quantity, UnitPriceMinor = unitPriceMinor,
            TaxRateBasisPoints = taxRateBasisPoints, NetMinor = net, TaxMinor = Currencies.TaxOf(net, taxRateBasisPoints)
        };
    }
}

/// <summary>
/// One try to pay an intent with one method at one provider. Holds the provider's reference and the raw outcome code
/// (mapped to our states); never anything about a card.
/// </summary>
public sealed class PaymentAttempt : EntityBase<int>, ITenantOwned
{
    private PaymentAttempt() { }

    public string TenantId { get; set; } = "";
    public string Provider { get; private set; } = "";
    public string Method { get; private set; } = "";
    public AttemptState State { get; private set; }
    public string? ProviderRef { get; private set; }
    /// <summary>The provider's own transaction id once paid (what a refund needs); null until a verified paid report says it.</summary>
    public string? ProviderTxnRef { get; private set; }
    /// <summary>Where to send the payer (hosted page), when the provider uses a redirect.</summary>
    public string? RedirectUrl { get; private set; }
    /// <summary>The reference a payer takes to an outlet (Fawry style), when the provider uses vouchers.</summary>
    public string? VoucherRef { get; private set; }
    public DateTimeOffset? VoucherExpiresAt { get; private set; }
    public string? ProviderCode { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    internal static PaymentAttempt Start(string provider, string method, DateTimeOffset now) =>
        new() { Provider = provider, Method = method, State = AttemptState.Started, CreatedAt = now, UpdatedAt = now };

    internal void SetProviderResult(string providerRef, string? redirectUrl, string? voucherRef, DateTimeOffset? voucherExpiresAt, DateTimeOffset now)
    {
        ProviderRef = providerRef;
        RedirectUrl = redirectUrl;
        VoucherRef = voucherRef;
        VoucherExpiresAt = voucherExpiresAt;
        UpdatedAt = now;
    }

    internal void SetTransaction(string? txnRef)
    {
        if (!string.IsNullOrWhiteSpace(txnRef)) ProviderTxnRef = txnRef.Length > 100 ? txnRef[..100] : txnRef;
    }

    internal void Move(AttemptState state, string? code, DateTimeOffset now)
    {
        State = state;
        if (code is not null) ProviderCode = code.Length > 64 ? code[..64] : code;
        UpdatedAt = now;
    }
}

/// <summary>A full or partial refund of a paid intent. The sum of refunds that are not failed never exceeds what was paid.</summary>
public sealed class Refund : EntityBase<int>, ITenantOwned
{
    private Refund() { }

    public string TenantId { get; set; } = "";
    public long AmountMinor { get; private set; }
    public string Reason { get; private set; } = "";
    public string RequestedBy { get; private set; } = "";
    /// <summary>Who approved or rejected it: always someone other than the requester.</summary>
    public string? DecidedBy { get; private set; }
    public RefundState State { get; private set; }
    public string? ProviderRef { get; private set; }
    /// <summary>The workflow run that decides this refund, when the engine took it up (the payment has a unit).</summary>
    public string? WorkflowRunId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public void AttachRun(string runId)
    {
        if (WorkflowRunId is not null && WorkflowRunId != runId) throw new DomainException("This refund already has a workflow run.");
        WorkflowRunId = runId;
    }

    internal static Refund Request(long amountMinor, string reason, string by, DateTimeOffset now) =>
        new() { AmountMinor = amountMinor, Reason = reason, RequestedBy = by, State = RefundState.Requested, CreatedAt = now, UpdatedAt = now };

    internal void Decide(string by) => DecidedBy = by;

    internal void Move(RefundState state, string? providerRef, DateTimeOffset now)
    {
        State = state;
        if (providerRef is not null) ProviderRef = providerRef;
        UpdatedAt = now;
    }
}

/// <summary>
/// What a payer owes and how far it got. States only move forward by rules: a succeeded intent never becomes failed (a
/// late "failed" report is <see cref="ApplyOutcome.Ignored"/>); money that arrives after the intent expired is still
/// accepted (the payer paid) and flagged <see cref="LatePayment"/>.
/// </summary>
public sealed class PaymentIntent : AggregateRoot<int>, ITenantOwned
{
    public const int RefLength = 100, NameLength = 300, KeyLength = 100, TextLength = 500, MaxLines = 100;
    public static readonly TimeSpan DefaultLifetime = TimeSpan.FromMinutes(30);

    private readonly List<PaymentLine> _lines = [];
    private readonly List<PaymentAttempt> _attempts = [];
    private readonly List<Refund> _refunds = [];

    private PaymentIntent() { } // EF Core

    public string TenantId { get; set; } = "";
    /// <summary>The unguessable id in the payer's link (32 hex characters).</summary>
    public string PublicId { get; private set; } = "";
    public string SourceModule { get; private set; } = "";
    public string SourceKind { get; private set; } = "";
    public string SourceId { get; private set; } = "";
    public string? DescriptionAr { get; private set; }
    public string? DescriptionEn { get; private set; }
    public string Currency { get; private set; } = "";
    public long SubtotalMinor { get; private set; }
    public long TaxMinor { get; private set; }
    public long TotalMinor { get; private set; }
    public IntentState State { get; private set; }
    public string IdempotencyKey { get; private set; } = "";
    public string? PayerRef { get; private set; }
    /// <summary>The organization unit the asking module's record belongs to (<see cref="UnitPathRules"/>); refund approvers are asked there. Null when none.</summary>
    public string? UnitPath { get; private set; }
    public string CreatedBy { get; private set; } = "";
    public DateTimeOffset ExpiresAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? PaidAt { get; private set; }
    public string? ReceiptNumber { get; private set; }
    public long RefundedMinor { get; private set; }
    /// <summary>The payer paid after the intent had expired: a person should look.</summary>
    public bool LatePayment { get; private set; }
    public int Version { get; private set; }

    public IReadOnlyList<PaymentLine> Lines => _lines;
    public IReadOnlyList<PaymentAttempt> Attempts => _attempts;
    public IReadOnlyList<Refund> Refunds => _refunds;

    public static PaymentIntent Create(string createdBy, string sourceModule, string sourceKind, string sourceId, string currency,
        IEnumerable<(string Ref, string Name, int Quantity, long UnitPriceMinor, int TaxRateBasisPoints)> lines, string idempotencyKey,
        string? descriptionAr, string? descriptionEn, string? payerRef, DateTimeOffset? expiresAt, DateTimeOffset now, string? unitPath = null)
    {
        if (string.IsNullOrWhiteSpace(createdBy)) throw new DomainException("A payment is asked for by someone.");
        if (!Currencies.IsSupported(currency)) throw new DomainException($"The currency {currency} is not supported.");
        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > KeyLength) throw new DomainException("A payment request needs an idempotency key.");
        if (string.IsNullOrWhiteSpace(sourceModule) || string.IsNullOrWhiteSpace(sourceKind) || string.IsNullOrWhiteSpace(sourceId))
            throw new DomainException("A payment request says what it is for (module, kind, id).");
        if (descriptionAr?.Length > TextLength || descriptionEn?.Length > TextLength) throw new DomainException($"A description is at most {TextLength} characters.");

        var intent = new PaymentIntent
        {
            PublicId = Guid.NewGuid().ToString("N"), CreatedBy = createdBy, SourceModule = sourceModule.Trim(), SourceKind = sourceKind.Trim(),
            SourceId = sourceId.Trim(), Currency = currency, IdempotencyKey = idempotencyKey.Trim(), DescriptionAr = descriptionAr,
            DescriptionEn = descriptionEn, PayerRef = payerRef, UnitPath = UnitPathRules.Require(unitPath), State = IntentState.Created, CreatedAt = now, UpdatedAt = now,
            ExpiresAt = expiresAt ?? now + DefaultLifetime
        };
        foreach (var l in lines) intent._lines.Add(PaymentLine.Create(l.Ref, l.Name, l.Quantity, l.UnitPriceMinor, l.TaxRateBasisPoints));
        if (intent._lines.Count is 0 or > MaxLines) throw new DomainException($"A payment has 1 to {MaxLines} lines.");
        intent.SubtotalMinor = intent._lines.Sum(l => l.NetMinor);
        intent.TaxMinor = intent._lines.Sum(l => l.TaxMinor);
        intent.TotalMinor = checked(intent.SubtotalMinor + intent.TaxMinor);
        if (intent.TotalMinor <= 0) throw new DomainException("A payment's total is more than zero.");
        if (intent.ExpiresAt <= now) throw new DomainException("A payment cannot already be expired.");
        return intent;
    }

    /// <summary>True when the same request is made again: the same source, currency and total (the idempotency check).</summary>
    public bool SameRequest(string sourceModule, string sourceKind, string sourceId, string currency, long totalMinor) =>
        SourceModule == sourceModule.Trim() && SourceKind == sourceKind.Trim() && SourceId == sourceId.Trim() && Currency == currency && TotalMinor == totalMinor;

    public bool IsOpen(DateTimeOffset now) => State is IntentState.Created or IntentState.AwaitingPayer && ExpiresAt > now;

    /// <summary>Starts a try with a method at a provider. Earlier open tries are abandoned. Refused when paid, cancelled or expired.</summary>
    public PaymentAttempt BeginAttempt(string provider, string method, DateTimeOffset now)
    {
        if (!PaymentMethods.All.Contains(method)) throw new DomainException($"The method {method} is not known.");
        if (State is IntentState.Succeeded) throw new DomainException("This payment is already paid.");
        if (State is IntentState.Cancelled) throw new DomainException("This payment was cancelled.");
        if (ExpiresAt <= now) { Expire(now); throw new DomainException("This payment has expired."); }

        foreach (var open in _attempts.Where(a => a.State == AttemptState.Started)) open.Move(AttemptState.Abandoned, null, now);
        var attempt = PaymentAttempt.Start(provider, method, now);
        _attempts.Add(attempt);
        State = IntentState.AwaitingPayer;
        Touch(now);
        return attempt;
    }

    /// <summary>Saves what the provider answered to a started attempt (its reference and where to send the payer).</summary>
    public void RecordProviderResult(PaymentAttempt attempt, string providerRef, string? redirectUrl, string? voucherRef, DateTimeOffset? voucherExpiresAt, DateTimeOffset now)
    {
        if (!_attempts.Contains(attempt)) throw new DomainException("This attempt is not of this payment.");
        if (string.IsNullOrWhiteSpace(providerRef)) throw new DomainException("The provider gave no reference.");
        attempt.SetProviderResult(providerRef, redirectUrl, voucherRef, voucherExpiresAt, now);
        Touch(now);
    }

    /// <summary>The provider could not be reached or refused the attempt: the attempt failed, the payer may try again.</summary>
    public void FailAttempt(PaymentAttempt attempt, string code, DateTimeOffset now)
    {
        if (!_attempts.Contains(attempt)) throw new DomainException("This attempt is not of this payment.");
        attempt.Move(AttemptState.Failed, code, now);
        if (State == IntentState.AwaitingPayer && _attempts.All(a => a.State != AttemptState.Started)) State = IntentState.Failed;
        Touch(now);
    }

    /// <summary>Applies a provider's "paid" report for the attempt with <paramref name="providerRef"/>.</summary>
    public ApplyOutcome ApplySucceeded(string providerRef, long amountMinor, string currency, string? code, DateTimeOffset now, string? transactionRef = null)
    {
        var attempt = _attempts.FirstOrDefault(a => a.ProviderRef == providerRef);
        if (attempt is null) return ApplyOutcome.UnknownAttempt;
        if (State == IntentState.Succeeded) return ApplyOutcome.Duplicate;
        if (State == IntentState.Cancelled) return ApplyOutcome.Ignored;
        if (amountMinor != TotalMinor || !string.Equals(currency, Currency, StringComparison.Ordinal)) return ApplyOutcome.Mismatch;

        LatePayment = State == IntentState.Expired || ExpiresAt <= now;
        attempt.Move(AttemptState.Succeeded, code, now);
        attempt.SetTransaction(transactionRef);
        State = IntentState.Succeeded;
        PaidAt = now;
        ReceiptNumber = $"R-{now.Year}-{Id:D6}";
        Touch(now);
        return ApplyOutcome.Applied;
    }

    /// <summary>Applies a provider's "failed" report. After success it is <see cref="ApplyOutcome.Ignored"/>.</summary>
    public ApplyOutcome ApplyFailed(string providerRef, string? code, DateTimeOffset now)
    {
        var attempt = _attempts.FirstOrDefault(a => a.ProviderRef == providerRef);
        if (attempt is null) return ApplyOutcome.UnknownAttempt;
        if (State == IntentState.Succeeded) return ApplyOutcome.Ignored;
        if (attempt.State == AttemptState.Failed) return ApplyOutcome.Duplicate;
        attempt.Move(AttemptState.Failed, code, now);
        // The payer may try again with another method until the intent expires: it stays open, the attempt failed.
        if (State == IntentState.AwaitingPayer && _attempts.All(a => a.State != AttemptState.Started)) State = IntentState.Failed;
        Touch(now);
        return ApplyOutcome.Applied;
    }

    /// <summary>An open intent past its time becomes expired. True when it changed.</summary>
    public bool Expire(DateTimeOffset now)
    {
        if (State is not (IntentState.Created or IntentState.AwaitingPayer or IntentState.Failed) || ExpiresAt > now) return false;
        foreach (var open in _attempts.Where(a => a.State == AttemptState.Started)) open.Move(AttemptState.Abandoned, null, now);
        State = IntentState.Expired;
        Touch(now);
        return true;
    }

    /// <summary>
    /// Erase the payer's reference (personal data) and keep everything financial: amounts, lines, receipt, attempts and refunds
    /// stay, because retention rules for money records outlive a payer's request. True when something was cleared.
    /// </summary>
    public bool AnonymizePayer(DateTimeOffset now)
    {
        if (PayerRef is null) return false;
        PayerRef = null;
        Touch(now);
        return true;
    }

    public void Cancel(DateTimeOffset now)
    {
        if (State == IntentState.Succeeded) throw new DomainException("A paid payment cannot be cancelled; refund it.");
        if (State == IntentState.Cancelled) return;
        foreach (var open in _attempts.Where(a => a.State == AttemptState.Started)) open.Move(AttemptState.Abandoned, null, now);
        State = IntentState.Cancelled;
        Touch(now);
    }

    public long RefundableMinor => State == IntentState.Succeeded ? TotalMinor - _refunds.Where(r => r.State != RefundState.Failed).Sum(r => r.AmountMinor) : 0;

    public Refund RequestRefund(long amountMinor, string reason, string by, DateTimeOffset now)
    {
        if (State != IntentState.Succeeded) throw new DomainException("Only a paid payment can be refunded.");
        if (string.IsNullOrWhiteSpace(by)) throw new DomainException("A refund is requested by someone.");
        if (string.IsNullOrWhiteSpace(reason) || reason.Length > TextLength) throw new DomainException("A refund needs a reason.");
        if (amountMinor <= 0 || amountMinor > RefundableMinor) throw new DomainException("The refund is more than what can still be refunded.");
        var refund = Refund.Request(amountMinor, reason.Trim(), by, now);
        _refunds.Add(refund);
        Touch(now);
        return refund;
    }

    /// <summary>
    /// Records who approved a requested refund. Four eyes: the requester never approves their own refund. Approving again
    /// (a retry after the provider did not answer) keeps the first approver.
    /// </summary>
    public void ApproveRefund(Refund refund, string by)
    {
        if (!_refunds.Contains(refund)) throw new DomainException("This refund is not of this payment.");
        if (refund.State != RefundState.Requested) throw new DomainException("This refund is already settled.");
        if (string.IsNullOrWhiteSpace(by)) throw new DomainException("A refund is approved by someone.");
        if (string.Equals(refund.RequestedBy, by, StringComparison.Ordinal)) throw new DomainException("A refund cannot be approved by the person who requested it.");
        if (refund.DecidedBy is null) refund.Decide(by);
    }

    /// <summary>Turns a requested refund down: it becomes failed and frees its amount.</summary>
    public void RejectRefund(Refund refund, string by, DateTimeOffset now)
    {
        if (!_refunds.Contains(refund)) throw new DomainException("This refund is not of this payment.");
        if (refund.State != RefundState.Requested) throw new DomainException("This refund is already settled.");
        if (string.IsNullOrWhiteSpace(by)) throw new DomainException("A refund is decided by someone.");
        refund.Decide(by);
        refund.Move(RefundState.Failed, null, now);
        Touch(now);
    }

    public void CompleteRefund(Refund refund, string? providerRef, DateTimeOffset now)
    {
        if (refund.State != RefundState.Requested) throw new DomainException("This refund is already settled.");
        refund.Move(RefundState.Completed, providerRef, now);
        RefundedMinor += refund.AmountMinor;
        Touch(now);
    }

    public void FailRefund(Refund refund, DateTimeOffset now)
    {
        if (refund.State != RefundState.Requested) throw new DomainException("This refund is already settled.");
        refund.Move(RefundState.Failed, null, now);
        Touch(now);
    }

    private void Touch(DateTimeOffset now) { UpdatedAt = now; Version++; }
}
