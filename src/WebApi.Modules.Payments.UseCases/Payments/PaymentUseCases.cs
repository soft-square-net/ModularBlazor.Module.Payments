using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Workflows;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Modules.Payments.Core.Contracts;
using soft.square.net.WebApi.Modules.Payments.Core.PaymentAggregate;
using soft.square.net.WebApi.Modules.Payments.UseCases.Providers;
using soft.square.net.WebApi.Modules.Payments.UseCases.Providers.Fake;

namespace soft.square.net.WebApi.Modules.Payments.UseCases.Payments;

/// <summary>Shared helpers of the handlers: audit, events, secrets.</summary>
internal static class PaymentSupport
{
    /// <summary>The purpose of every provider secret this module protects (a value protected for another purpose or tenant is useless there).</summary>
    public const string SecretPurpose = "soft.square.net.Payments.ProviderSecrets.v1";

    public static SecretScope ScopeOf(ITenantContext tenant, string provider) =>
        new(SecretPurpose, tenant.Tenant?.Id ?? throw new InvalidOperationException("No tenant."), provider);

    public static void Publish(IIntegrationEvents events, string type, PaymentIntent i, DateTimeOffset now) =>
        events.Publish(type, new IntentEventData(i.PublicId, new PaymentSource(i.SourceModule, i.SourceKind, i.SourceId), i.TotalMinor, i.Currency, i.ReceiptNumber, now),
            $"payment:{i.PublicId}", i.UnitPath);

    public static string Hash(string body) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(body))).ToLowerInvariant();
}

// ---- create ----

/// <summary>Ask for a payment. The same idempotency key with the same request returns the same payment; with a different one, 409.</summary>
public sealed record CreateIntentCommand(PaymentRequest Request) : ICommand<Result<IntentDto>>;

public sealed class CreateIntentHandler(IRepository<PaymentIntent> intents, IAccessScopes access, TimeProvider clock)
    : ICommandHandler<CreateIntentCommand, Result<IntentDto>>
{
    public async ValueTask<Result<IntentDto>> Handle(CreateIntentCommand command, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me) return Result<IntentDto>.Unauthorized("Sign in first.");
        var r = command.Request;
        var now = clock.GetUtcNow();

        var created = PaymentIntent.Create(me, r.Source.Module, r.Source.Kind, r.Source.Id, r.Currency,
            r.Lines.Select(l => (l.Ref, l.Name, l.Quantity, l.UnitPriceMinor, l.TaxRateBasisPoints)), r.IdempotencyKey,
            r.DescriptionAr, r.DescriptionEn, r.PayerRef, r.ExpiresAt, now, r.UnitPath);

        var existing = await intents.FirstOrDefaultAsync(new IntentByKeySpec(created.IdempotencyKey), ct);
        if (existing is not null)
            return existing.SameRequest(r.Source.Module, r.Source.Kind, r.Source.Id, r.Currency, created.TotalMinor)
                ? IntentDto.From(existing)
                : Result<IntentDto>.Conflict("This idempotency key was used for a different payment.");

        return IntentDto.From(await intents.AddAsync(created, ct));
    }
}

// ---- read ----

/// <summary>One payment by its public id (the payer's link). Open payments past their time expire here.</summary>
public sealed record GetIntentQuery(string Id) : IQuery<Result<IntentDto>>;

public sealed class GetIntentHandler(IRepository<PaymentIntent> intents, IIntegrationEvents events, TimeProvider clock)
    : IQueryHandler<GetIntentQuery, Result<IntentDto>>
{
    public async ValueTask<Result<IntentDto>> Handle(GetIntentQuery query, CancellationToken ct)
    {
        var intent = await intents.FirstOrDefaultAsync(new IntentByPublicIdSpec(query.Id), ct);
        if (intent is null) return Result<IntentDto>.NotFound();
        var now = clock.GetUtcNow();
        if (intent.Expire(now))
        {
            PaymentSupport.Publish(events, PaymentEvents.IntentExpired, intent, now);
            await intents.UpdateAsync(intent, ct);
        }
        return IntentDto.From(intent);
    }
}

public sealed record ListIntentsQuery(int Page = 1, int PageSize = 20, string? State = null) : IQuery<Result<IntentPage>>;

public sealed class ListIntentsHandler(IReadRepository<PaymentIntent> intents, IOptions<PaymentsOptions> options)
    : IQueryHandler<ListIntentsQuery, Result<IntentPage>>
{
    public async ValueTask<Result<IntentPage>> Handle(ListIntentsQuery q, CancellationToken ct)
    {
        if (q.Page < 1 || q.PageSize < 1 || q.PageSize > options.Value.MaxPageSize)
            return Result<IntentPage>.Invalid(new ValidationError($"page is 1 or more, pageSize is 1 to {options.Value.MaxPageSize}."));
        IntentState? state = null;
        if (!string.IsNullOrEmpty(q.State))
        {
            if (!Enum.TryParse<IntentState>(q.State, true, out var parsed)) return Result<IntentPage>.Invalid(new ValidationError("Unknown state."));
            state = parsed;
        }
        var items = await intents.ListAsync(new IntentsPageSpec(q.Page, q.PageSize, state), ct);
        var total = await intents.CountAsync(new IntentsPageSpec(q.Page, q.PageSize, state, paging: false), ct);
        return new IntentPage([.. items.Select(IntentSummaryDto.From)], q.Page, q.PageSize, total);
    }
}

/// <summary>The methods the payer can choose: those of every enabled provider account whose adapter is registered.</summary>
public sealed record ListMethodsQuery(string? Currency = null) : IQuery<Result<IReadOnlyList<MethodOption>>>;

public sealed class ListMethodsHandler(IReadRepository<ProviderAccount> accounts, PaymentProviders providers)
    : IQueryHandler<ListMethodsQuery, Result<IReadOnlyList<MethodOption>>>
{
    public async ValueTask<Result<IReadOnlyList<MethodOption>>> Handle(ListMethodsQuery query, CancellationToken ct)
    {
        var list = await accounts.ListAsync(new EnabledAccountsSpec(), ct);
        // With a currency, only the providers that can take it (PayPal does not take EGP).
        IReadOnlyList<MethodOption> options = [.. list.Where(a => providers.Find(a.Provider) is { } p && Takes(p, query.Currency))
            .SelectMany(a => a.MethodList.Select(m => new MethodOption(m, a.Provider)))];
        return Result.Success(options);
    }

    internal static bool Takes(IPaymentProvider provider, string? currency) => currency is null || provider.Currencies is null || provider.Currencies.Contains(currency, StringComparer.Ordinal);
}

// ---- pay ----

/// <summary>Start paying with a method: picks the first enabled account serving it, asks the provider, returns the payment with its new attempt.</summary>
public sealed record StartAttemptCommand(string Id, string Method, string ReturnUrl) : ICommand<Result<IntentDto>>;

public sealed class StartAttemptHandler(IRepository<PaymentIntent> intents, IReadRepository<ProviderAccount> accounts, PaymentProviders providers,
    ISecretProtector secrets, ITenantContext tenant, IIntegrationEvents events, TimeProvider clock) : ICommandHandler<StartAttemptCommand, Result<IntentDto>>
{
    public async ValueTask<Result<IntentDto>> Handle(StartAttemptCommand command, CancellationToken ct)
    {
        var intent = await intents.FirstOrDefaultAsync(new IntentByPublicIdSpec(command.Id), ct);
        if (intent is null) return Result<IntentDto>.NotFound();
        var now = clock.GetUtcNow();
        if (intent.Expire(now))
        {
            PaymentSupport.Publish(events, PaymentEvents.IntentExpired, intent, now);
            await intents.UpdateAsync(intent, ct);
            return Result<IntentDto>.Conflict("This payment has expired.");
        }

        var enabled = await accounts.ListAsync(new EnabledAccountsSpec(), ct);
        var account = enabled.FirstOrDefault(a => a.MethodList.Contains(command.Method) && providers.Find(a.Provider) is { } p && ListMethodsHandler.Takes(p, intent.Currency));
        if (account is null) return Result<IntentDto>.Invalid(new ValidationError("This payment method is not available."));
        var provider = providers.Find(account.Provider)!;
        if (account.SecretProtected is null || !secrets.TryUnprotect(PaymentSupport.ScopeOf(tenant, account.Provider), account.SecretProtected, out var secret) || secret is null)
            return Result<IntentDto>.Error("The payment provider is not set up.");

        var attempt = intent.BeginAttempt(account.Provider, command.Method, now); // throws a DomainException (409) when paid, cancelled or expired
        try
        {
            var start = await provider.CreateAttemptAsync(new AttemptRequest(intent.PublicId, command.Method, intent.TotalMinor, intent.Currency,
                $"{intent.PublicId}:attempt:{intent.Attempts.Count}", command.ReturnUrl), secret, ct);
            intent.RecordProviderResult(attempt, start.ProviderRef, start.RedirectUrl, start.VoucherRef, start.VoucherExpiresAt, now);
        }
        catch (Exception e) when (e is HttpRequestException or TimeoutException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            intent.FailAttempt(attempt, "provider-unavailable", now);
            await intents.UpdateAsync(intent, ct);
            return Result<IntentDto>.Unavailable("The payment provider did not answer; try again.");
        }
        await intents.UpdateAsync(intent, ct);
        return IntentDto.From(intent);
    }
}

// ---- after the payer returns ----

/// <summary>
/// The payer came back from the provider's page: ask the provider to finish or report the payment (PayPal: capture the
/// approved order). Safe to repeat (the provider call carries a fixed key, and a payment that is already paid stays paid).
/// The browser's return is never proof by itself; only the provider's own answer to this server call changes the state.
/// </summary>
public sealed record ConfirmPaymentCommand(string Id) : ICommand<Result<IntentDto>>;

public sealed class ConfirmPaymentHandler(IRepository<PaymentIntent> intents, IReadRepository<ProviderAccount> accounts, IRepository<AuditEntry> audit,
    PaymentProviders providers, ISecretProtector secrets, ITenantContext tenant, IIntegrationEvents events, TimeProvider clock)
    : ICommandHandler<ConfirmPaymentCommand, Result<IntentDto>>
{
    public async ValueTask<Result<IntentDto>> Handle(ConfirmPaymentCommand command, CancellationToken ct)
    {
        var intent = await intents.FirstOrDefaultAsync(new IntentByPublicIdSpec(command.Id), ct);
        if (intent is null) return Result<IntentDto>.NotFound();
        var attempt = intent.Attempts.LastOrDefault(a => a.State == AttemptState.Started && a.ProviderRef is not null);
        if (intent.State != IntentState.AwaitingPayer || attempt is null) return IntentDto.From(intent); // nothing waiting

        var provider = providers.Find(attempt.Provider);
        var account = await accounts.FirstOrDefaultAsync(new AccountByProviderSpec(attempt.Provider), ct);
        if (provider is null || account?.SecretProtected is null ||
            !secrets.TryUnprotect(PaymentSupport.ScopeOf(tenant, account.Provider), account.SecretProtected, out var secret) || secret is null)
            return Result<IntentDto>.Error("The payment provider is not set up.");

        WebhookParse? report;
        try { report = await provider.ConfirmAsync(new ConfirmRequest(attempt.ProviderRef!, $"{intent.PublicId}:attempt:{intent.Attempts.Count}"), secret, ct); }
        catch (Exception e) when (e is HttpRequestException or TimeoutException)
        {
            return Result<IntentDto>.Unavailable("The payment provider did not answer; try again.");
        }
        if (report is not { Valid: true }) return IntentDto.From(intent); // no such step, or still waiting

        var now = clock.GetUtcNow();
        var outcome = report.Kind switch
        {
            WebhookKind.PaymentSucceeded => intent.ApplySucceeded(report.ProviderRef, report.AmountMinor, report.Currency, report.Code, now, report.TransactionRef),
            WebhookKind.PaymentFailed => intent.ApplyFailed(report.ProviderRef, report.Code, now),
            _ => ApplyOutcome.Ignored
        };
        if (outcome == ApplyOutcome.Applied)
        {
            if (report.Kind == WebhookKind.PaymentSucceeded) PaymentSupport.Publish(events, PaymentEvents.IntentPaid, intent, now);
            else if (intent.State == IntentState.Failed) PaymentSupport.Publish(events, PaymentEvents.IntentFailed, intent, now);
            await intents.UpdateAsync(intent, ct);
        }
        if (outcome == ApplyOutcome.Mismatch)
            await audit.AddAsync(AuditEntry.Record("provider:" + attempt.Provider, "confirm.mismatch", intent.PublicId, report.Kind.ToString(), now), ct);
        return IntentDto.From(intent);
    }
}

// ---- provider reports ----

/// <summary>
/// A provider's report (webhook) as it came: the raw body and the headers. Checked with the account's secret, written to
/// the inbox once (a replay is a no-op), applied to the payment. A bad signature answers 401 with no detail.
/// </summary>
public sealed record ProcessWebhookCommand(string Provider, string RawBody, IReadOnlyDictionary<string, string> Headers) : ICommand<Result<string>>
{
    // The body and headers are not printed: a logged message must never carry what a provider sent.
    private bool PrintMembers(System.Text.StringBuilder builder) { builder.Append("Provider = ").Append(Provider); return true; }
}

public sealed class ProcessWebhookHandler(IRepository<PaymentIntent> intents, IReadRepository<ProviderAccount> accounts, IRepository<WebhookEvent> inbox,
    IRepository<AuditEntry> audit, PaymentProviders providers, ISecretProtector secrets, ITenantContext tenant, IIntegrationEvents events, TimeProvider clock)
    : ICommandHandler<ProcessWebhookCommand, Result<string>>
{
    public const int MaxBodyBytes = 64 * 1024;

    public async ValueTask<Result<string>> Handle(ProcessWebhookCommand command, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (command.RawBody.Length > MaxBodyBytes) return Result<string>.Invalid(new ValidationError("The report is too large."));
        var provider = providers.Find(command.Provider);
        var account = await accounts.FirstOrDefaultAsync(new AccountByProviderSpec(command.Provider), ct);
        if (provider is null || account is not { SecretProtected: not null } ||
            !secrets.TryUnprotect(PaymentSupport.ScopeOf(tenant, account.Provider), account.SecretProtected, out var secret) || secret is null)
            return Result<string>.Unauthorized(); // same answer as a bad signature: nothing to learn

        var parsed = await provider.VerifyWebhookAsync(command.RawBody, command.Headers, secret, ct);
        if (!parsed.Valid)
        {
            await audit.AddAsync(AuditEntry.Record("provider:" + command.Provider, "webhook.rejected", command.Provider, "signature or body not accepted", now), ct);
            return Result<string>.Unauthorized();
        }

        if (await inbox.FirstOrDefaultAsync(new WebhookByEventSpec(command.Provider, parsed.EventId), ct) is not null)
            return nameof(ApplyOutcome.Duplicate);
        var record = await inbox.AddAsync(WebhookEvent.Receive(command.Provider, parsed.EventId, PaymentSupport.Hash(command.RawBody), "Received", now), ct);

        var intent = await intents.FirstOrDefaultAsync(new IntentByProviderRefSpec(parsed.ProviderRef), ct);
        var outcome = intent is null ? ApplyOutcome.UnknownAttempt : Apply(intent, parsed, now);
        record.SetOutcome(outcome.ToString());
        await inbox.UpdateAsync(record, ct);

        if (intent is not null && outcome == ApplyOutcome.Applied)
        {
            if (parsed.Kind == WebhookKind.PaymentSucceeded) PaymentSupport.Publish(events, PaymentEvents.IntentPaid, intent, now);
            else if (parsed.Kind == WebhookKind.PaymentFailed && intent.State == IntentState.Failed) PaymentSupport.Publish(events, PaymentEvents.IntentFailed, intent, now);
            await intents.UpdateAsync(intent, ct);
        }
        // Something a person must look at is recorded in the audit trail, not silently dropped.
        if (outcome is ApplyOutcome.Mismatch or ApplyOutcome.Ignored or ApplyOutcome.UnknownAttempt || intent is { LatePayment: true })
            await audit.AddAsync(AuditEntry.Record("provider:" + command.Provider, "webhook." + outcome.ToString().ToLowerInvariant(), intent?.PublicId ?? parsed.ProviderRef, parsed.Kind.ToString(), now), ct);
        return outcome.ToString();
    }

    private static ApplyOutcome Apply(PaymentIntent intent, WebhookParse report, DateTimeOffset now) => report.Kind switch
    {
        WebhookKind.PaymentSucceeded => intent.ApplySucceeded(report.ProviderRef, report.AmountMinor, report.Currency, report.Code, now, report.TransactionRef),
        WebhookKind.PaymentFailed => intent.ApplyFailed(report.ProviderRef, report.Code, now),
        _ => ApplyOutcome.Ignored // refund reports are handled with refund approval (T4)
    };
}

/// <summary>
/// Development only (fake provider enabled): the fake provider "reports" a result for a payment's latest attempt. It builds a
/// report signed with the account's secret and sends it through <see cref="ProcessWebhookCommand"/>, the real path.
/// </summary>
public sealed record SimulateFakePaymentCommand(string Id, bool Succeed) : ICommand<Result<IntentDto>>;

public sealed class SimulateFakePaymentHandler(IRepository<PaymentIntent> intents, IReadRepository<ProviderAccount> accounts, ISecretProtector secrets,
    ITenantContext tenant, ISender sender, IOptions<PaymentsOptions> options) : ICommandHandler<SimulateFakePaymentCommand, Result<IntentDto>>
{
    public async ValueTask<Result<IntentDto>> Handle(SimulateFakePaymentCommand command, CancellationToken ct)
    {
        if (!options.Value.FakeProviderEnabled) return Result<IntentDto>.NotFound();
        var intent = await intents.FirstOrDefaultAsync(new IntentByPublicIdSpec(command.Id), ct);
        var attempt = intent?.Attempts.LastOrDefault(a => a.Provider == FakePaymentProvider.ProviderKey && a.State == AttemptState.Started && a.ProviderRef is not null);
        if (intent is null || attempt is null) return Result<IntentDto>.NotFound();
        var account = await accounts.FirstOrDefaultAsync(new AccountByProviderSpec(FakePaymentProvider.ProviderKey), ct);
        if (account?.SecretProtected is null || !secrets.TryUnprotect(PaymentSupport.ScopeOf(tenant, FakePaymentProvider.ProviderKey), account.SecretProtected, out var secret) || secret is null)
            return Result<IntentDto>.Error("The fake provider has no secret.");

        var body = FakePaymentProvider.Body(Guid.NewGuid().ToString("N"), command.Succeed ? "payment.succeeded" : "payment.failed",
            attempt.ProviderRef!, intent.TotalMinor, intent.Currency, command.Succeed ? "approved" : "declined");
        var headers = new Dictionary<string, string> { [FakePaymentProvider.SignatureHeader] = FakePaymentProvider.Sign(secret, body) };
        var result = await sender.Send(new ProcessWebhookCommand(FakePaymentProvider.ProviderKey, body, headers), ct);
        if (!result.IsSuccess) return Result<IntentDto>.Error("The fake report was not accepted.");
        return await sender.Send(new GetIntentQuery(command.Id), ct);
    }
}

// ---- refund ----

/// <summary>
/// Ask for a refund of a paid payment, in full or part. Nothing goes to the provider yet: the refund waits as
/// <c>Requested</c> until someone else approves it (<see cref="ApproveRefundCommand"/>) or turns it down. The event
/// <c>payments.refund-requested.v1</c> lets an approval workflow pick it up.
/// </summary>
public sealed record RequestRefundCommand(string Id, long AmountMinor, string Reason) : ICommand<Result<IntentDto>>;

public sealed class RequestRefundHandler(IRepository<PaymentIntent> intents, IRepository<AuditEntry> audit, IRepository<WorkflowOccurrence> occurrences,
    IAccessScopes access, IIntegrationEvents events, TimeProvider clock)
    : ICommandHandler<RequestRefundCommand, Result<IntentDto>>
{
    public async ValueTask<Result<IntentDto>> Handle(RequestRefundCommand command, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me) return Result<IntentDto>.Unauthorized("Sign in first.");
        var intent = await intents.FirstOrDefaultAsync(new IntentByPublicIdSpec(command.Id), ct);
        if (intent is null) return Result<IntentDto>.NotFound();
        var now = clock.GetUtcNow();

        var refund = intent.RequestRefund(command.AmountMinor, command.Reason, me, now); // 409 when more than is left
        await intents.UpdateAsync(intent, ct);
        events.Publish(PaymentEvents.RefundRequested, new RefundRequestedData(intent.PublicId, refund.Id, new PaymentSource(intent.SourceModule, intent.SourceKind, intent.SourceId),
            refund.AmountMinor, intent.Currency, me, now), $"payment:{intent.PublicId}:refund:{refund.Id}", intent.UnitPath);

        // A payment that belongs to a unit has its refund decided by the workflow engine: only a notice here (which event, of which
        // record, in which unit); the engine asks the confirm route for the rest. A payment without a unit keeps the page approval.
        if (PaymentsWorkflowNames.NearestFirst(intent.UnitPath) is [var area, ..])
        {
            var occurrence = WorkflowOccurrence.Raise(refund.Id, PaymentsWorkflowNames.Requested);
            await occurrences.AddAsync(occurrence, ct);
            var record = PaymentsWorkflowNames.Record(refund.Id);
            events.Publish(WorkflowSignal.TypeOf(PaymentsWorkflowNames.ModuleId),
                new WorkflowSignal(PaymentsWorkflowNames.Requested, 1, record, area, occurrence.PublicId), record, intent.UnitPath);
        }
        // Last on purpose: publishing only stages the outbox rows in the context, and this save writes them. A publish after the
        // final save would be lost (the workflow notice was, until the contract tests caught it).
        await audit.AddAsync(AuditEntry.Record(me, "refund.requested", intent.PublicId, $"{refund.AmountMinor} {intent.Currency}: {command.Reason}", now), ct);
        return IntentDto.From(intent);
    }
}

/// <summary>Approve a requested refund (not your own) and send it to the provider.</summary>
/// <param name="DecidedBy">Set only by the workflow route, after the platform's guard checked that this person holds the approve permission; otherwise the signed-in user.</param>
public sealed record ApproveRefundCommand(string Id, int RefundId, string? DecidedBy = null) : ICommand<Result<IntentDto>>;

public sealed class ApproveRefundHandler(IRepository<PaymentIntent> intents, IReadRepository<ProviderAccount> accounts, IRepository<AuditEntry> audit,
    PaymentProviders providers, ISecretProtector secrets, ITenantContext tenant, IAccessScopes access, IIntegrationEvents events, TimeProvider clock)
    : ICommandHandler<ApproveRefundCommand, Result<IntentDto>>
{
    public async ValueTask<Result<IntentDto>> Handle(ApproveRefundCommand command, CancellationToken ct)
    {
        if ((command.DecidedBy ?? access.UserId) is not { Length: > 0 } me) return Result<IntentDto>.Unauthorized("Sign in first.");
        var intent = await intents.FirstOrDefaultAsync(new IntentByPublicIdSpec(command.Id), ct);
        var refund = intent?.Refunds.FirstOrDefault(r => r.Id == command.RefundId);
        if (intent is null || refund is null) return Result<IntentDto>.NotFound();
        var now = clock.GetUtcNow();

        var paid = intent.Attempts.FirstOrDefault(a => a.State == AttemptState.Succeeded);
        var account = paid is null ? null : await accounts.FirstOrDefaultAsync(new AccountByProviderSpec(paid.Provider), ct);
        var provider = paid is null ? null : providers.Find(paid.Provider);
        if (paid?.ProviderRef is null || account?.SecretProtected is null || provider is null ||
            !secrets.TryUnprotect(PaymentSupport.ScopeOf(tenant, account.Provider), account.SecretProtected, out var secret) || secret is null)
            return Result<IntentDto>.Error("The payment's provider is not set up for refunds.");

        intent.ApproveRefund(refund, me); // 409 for the requester, or when already settled
        await intents.UpdateAsync(intent, ct); // saved first: the approval exists even if the provider call dies
        await audit.AddAsync(AuditEntry.Record(me, "refund.approved", intent.PublicId, $"refund {refund.Id}", now), ct);
        RefundOutcome outcome;
        try
        {
            // The same key on every retry of this refund: the provider must not refund twice.
            outcome = await provider.RefundAsync(new RefundRequest(paid.ProviderTxnRef ?? paid.ProviderRef, refund.AmountMinor, intent.Currency,
                $"{intent.PublicId}:refund:{refund.Id}", refund.Reason), secret, ct);
        }
        catch (Exception e) when (e is HttpRequestException or TimeoutException)
        {
            // Outcome unknown: the refund stays Requested and approved; approving again retries with the same key.
            await audit.AddAsync(AuditEntry.Record(me, "refund.unknown", intent.PublicId, $"refund {refund.Id}", now), ct);
            return Result<IntentDto>.Unavailable("The provider did not answer. The refund is pending; approve it again to retry.");
        }

        if (outcome.Completed)
        {
            intent.CompleteRefund(refund, outcome.ProviderRef, now);
            events.Publish(PaymentEvents.RefundCompleted, new RefundEventData(intent.PublicId, new PaymentSource(intent.SourceModule, intent.SourceKind, intent.SourceId),
                refund.AmountMinor, intent.RefundedMinor, intent.Currency, now), $"payment:{intent.PublicId}:refund:{refund.Id}", intent.UnitPath);
        }
        else intent.FailRefund(refund, now);
        await intents.UpdateAsync(intent, ct);
        await audit.AddAsync(AuditEntry.Record(me, outcome.Completed ? "refund.completed" : "refund.failed", intent.PublicId,
            $"{refund.AmountMinor} {intent.Currency}{(outcome.Code is null ? "" : " (" + outcome.Code + ")")}", now), ct);
        return IntentDto.From(intent);
    }
}

/// <summary>Turn a requested refund down. No provider call; the amount can be asked for again.</summary>
public sealed record RejectRefundCommand(string Id, int RefundId, string? Reason, string? DecidedBy = null) : ICommand<Result<IntentDto>>;

public sealed class RejectRefundHandler(IRepository<PaymentIntent> intents, IRepository<AuditEntry> audit, IAccessScopes access, TimeProvider clock)
    : ICommandHandler<RejectRefundCommand, Result<IntentDto>>
{
    public async ValueTask<Result<IntentDto>> Handle(RejectRefundCommand command, CancellationToken ct)
    {
        if ((command.DecidedBy ?? access.UserId) is not { Length: > 0 } me) return Result<IntentDto>.Unauthorized("Sign in first.");
        var intent = await intents.FirstOrDefaultAsync(new IntentByPublicIdSpec(command.Id), ct);
        var refund = intent?.Refunds.FirstOrDefault(r => r.Id == command.RefundId);
        if (intent is null || refund is null) return Result<IntentDto>.NotFound();
        var now = clock.GetUtcNow();
        intent.RejectRefund(refund, me, now);
        await intents.UpdateAsync(intent, ct);
        var why = command.Reason is { Length: > 0 } r ? (r.Length > 200 ? r[..200] : r) : "";
        await audit.AddAsync(AuditEntry.Record(me, "refund.rejected", intent.PublicId, $"refund {refund.Id}: {why}", now), ct);
        return IntentDto.From(intent);
    }
}

// ---- provider accounts ----

/// <summary>Connect or change a provider account. <c>Secret</c> null keeps the saved one; a value is protected and never shown again.</summary>
public sealed record PutProviderAccountCommand(string Provider, bool Live, bool Enabled, IReadOnlyList<string> Methods, string? Secret) : ICommand<Result<ProviderAccountDto>>
{
    // The secret is never printed.
    private bool PrintMembers(System.Text.StringBuilder builder) { builder.Append("Provider = ").Append(Provider); return true; }
}

public sealed class PutProviderAccountHandler(IRepository<ProviderAccount> accounts, IRepository<AuditEntry> audit, PaymentProviders providers,
    ISecretProtector secrets, ITenantContext tenant, IAccessScopes access, TimeProvider clock) : ICommandHandler<PutProviderAccountCommand, Result<ProviderAccountDto>>
{
    public async ValueTask<Result<ProviderAccountDto>> Handle(PutProviderAccountCommand c, CancellationToken ct)
    {
        if (access.UserId is not { Length: > 0 } me) return Result<ProviderAccountDto>.Unauthorized("Sign in first.");
        var key = c.Provider.Trim().ToLowerInvariant();
        if (providers.Find(key) is null) return Result<ProviderAccountDto>.Invalid(new ValidationError("This provider is not available."));
        var now = clock.GetUtcNow();

        var account = await accounts.FirstOrDefaultAsync(new AccountByProviderSpec(key), ct);
        var isNew = account is null;
        account ??= ProviderAccount.Create(key, me, now);
        account.Configure(c.Live, c.Enabled, c.Methods, me, now);
        if (!string.IsNullOrEmpty(c.Secret))
            account.SetSecret(secrets.Protect(PaymentSupport.ScopeOf(tenant, key), c.Secret), c.Secret[^Math.Min(4, c.Secret.Length)..], me, now);
        if (account.Enabled && account.SecretProtected is null) return Result<ProviderAccountDto>.Invalid(new ValidationError("Set the provider's secret before enabling it."));

        if (isNew) await accounts.AddAsync(account, ct); else await accounts.UpdateAsync(account, ct);
        // The audit line says what changed, never the secret itself.
        await audit.AddAsync(AuditEntry.Record(me, "provider.configured", key, $"live={account.Live} enabled={account.Enabled} secretChanged={!string.IsNullOrEmpty(c.Secret)}", now), ct);
        return Dto(account);
    }

    internal static ProviderAccountDto Dto(ProviderAccount a) => new(a.Provider, a.Live, a.Enabled, a.MethodList, a.SecretProtected is not null, a.SecretHint, a.UpdatedAt);
}

/// <summary>The providers this host has adapters for (not the tenant's accounts): the keys a staff member may connect.</summary>
public sealed record ListAvailableProvidersQuery : IQuery<Result<IReadOnlyList<ProviderInfoDto>>>;

public sealed class ListAvailableProvidersHandler(PaymentProviders providers) : IQueryHandler<ListAvailableProvidersQuery, Result<IReadOnlyList<ProviderInfoDto>>>
{
    public ValueTask<Result<IReadOnlyList<ProviderInfoDto>>> Handle(ListAvailableProvidersQuery query, CancellationToken ct) =>
        ValueTask.FromResult(Result.Success<IReadOnlyList<ProviderInfoDto>>(
            [.. providers.Keys.Order(StringComparer.Ordinal).Select(k => new ProviderInfoDto(k, providers.Find(k)!.Methods))]));
}

public sealed record ListProviderAccountsQuery : IQuery<Result<IReadOnlyList<ProviderAccountDto>>>;

public sealed class ListProviderAccountsHandler(IReadRepository<ProviderAccount> accounts) : IQueryHandler<ListProviderAccountsQuery, Result<IReadOnlyList<ProviderAccountDto>>>
{
    public async ValueTask<Result<IReadOnlyList<ProviderAccountDto>>> Handle(ListProviderAccountsQuery query, CancellationToken ct) =>
        Result.Success<IReadOnlyList<ProviderAccountDto>>([.. (await accounts.ListAsync(new AccountsSpec(), ct)).Select(PutProviderAccountHandler.Dto)]);
}
