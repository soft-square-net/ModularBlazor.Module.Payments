using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Contracts.Workflows;
using soft.square.net.WebApi.Contracts.Security;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.Payments.Core.Contracts;
using soft.square.net.WebApi.Modules.Payments.Core.PaymentAggregate;
using soft.square.net.WebApi.Modules.Payments.Infrastructure.Data;
using soft.square.net.WebApi.Modules.Payments.UseCases;
using soft.square.net.WebApi.Modules.Payments.UseCases.Payments;
using soft.square.net.WebApi.Modules.Payments.UseCases.Providers;
using soft.square.net.WebApi.Modules.Payments.UseCases.Providers.Fake;

namespace soft.square.net.WebApi.Modules.Payments.IntegrationTests.Data;

/// <summary>
/// The whole payment path on a real (SQLite) database through the platform's repositories and the real handlers, with the
/// fake provider: create, pay by a signed report, replay, forged report, refund, tenants apart. No network, test secrets only.
/// </summary>
public sealed class PaymentFlowTests : IDisposable
{
    private const string FakeSecret = "test-only-secret-not-a-credential";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly PaymentsDatabase _database = new();
    private readonly Clock _clock = new();
    private readonly Events _events = new();

    public void Dispose() => _database.Dispose();

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Events : IIntegrationEvents
    {
        public List<(string Type, object Data)> Published { get; } = [];
        public List<(string Type, string? UnitPath)> Units { get; } = [];

        public IntegrationEnvelope Publish(string type, object data, string subject, string? unitPath = null, string? orgId = null)
        {
            Published.Add((type, data));
            Units.Add((type, unitPath));
            return new IntegrationEnvelope(Guid.NewGuid(), type, "t", subject, DateTimeOffset.UtcNow, "c", "payments", default);
        }
    }

    /// <summary>A reversible stand-in: "protects" by tagging the scope, so another tenant or purpose cannot read it.</summary>
    private sealed class TestProtector : ISecretProtector
    {
        public string Protect(SecretScope scope, string secret) => $"p|{scope.Purpose}|{scope.TenantId}|{scope.Subject}|{secret}";

        public string Unprotect(SecretScope scope, string protectedValue) =>
            TryUnprotect(scope, protectedValue, out var s) ? s! : throw new System.Security.Cryptography.CryptographicException();

        public bool TryUnprotect(SecretScope scope, string protectedValue, out string? secret)
        {
            var prefix = $"p|{scope.Purpose}|{scope.TenantId}|{scope.Subject}|";
            secret = protectedValue.StartsWith(prefix, StringComparison.Ordinal) ? protectedValue[prefix.Length..] : null;
            return secret is not null;
        }
    }

    private sealed class TestTenantContext(string id) : ITenantContext
    {
        public TenantInfo? Tenant { get; } = new(id, id, TenantStatus.Active, [], "", "");
        public string? ResolvedBy => "test";
    }

    /// <summary>Everything one request would get for one tenant.</summary>
    private sealed class Scope(PaymentsDatabase database, string tenantId, Clock clock, Events events) : IDisposable
    {
        public readonly PaymentsDbContext Db = database.For(tenantId);
        public readonly ITenantContext TenantContext = new TestTenantContext(tenantId);
        public readonly ISecretProtector Secrets = new TestProtector();
        public readonly IAccessScopes Access = Substitute.For<IAccessScopes>();
        public readonly PaymentProviders Providers = new([new FakePaymentProvider()]);

        public EfRepository<PaymentIntent> Intents => new(Db);
        public EfRepository<ProviderAccount> Accounts => new(Db);
        public EfRepository<WebhookEvent> Inbox => new(Db);
        public EfRepository<AuditEntry> Audit => new(Db);
        public EfRepository<WorkflowOccurrence> Occurrences => new(Db);
        public EfRepository<ReconciliationDifference> Differences => new(Db);

        public ExpireStalePaymentsHandler Sweeper => new(Intents, Audit, Access, events, clock);

        public ReconcileHandler Reconciler => new(Intents, Accounts, Differences, Audit, Providers, Secrets, TenantContext, Access, clock);

        public Scope Signed(string user = "admin-1") { Access.UserId.Returns(user); return this; }

        public async Task<IntentDto> CreateAsync(string key = "key-1", long unit = 10_000, string sourceId = "42") =>
            (await new CreateIntentHandler(Intents, Access, clock).Handle(new CreateIntentCommand(new PaymentRequest(
                new PaymentSource("realestate", "deposit", sourceId), "EGP", [new PaymentLineRequest("L1", "Deposit", 1, unit, 0)], key)), Ct)).Value;

        public async Task SetUpFakeAsync() =>
            (await new PutProviderAccountHandler(Accounts, Audit, Providers, Secrets, TenantContext, Access, clock)
                .Handle(new PutProviderAccountCommand("fake", false, true, ["card", "meeza", "fawry"], FakeSecret), Ct)).IsSuccess.ShouldBeTrue();

        public async Task<IntentDto> StartAsync(string id, string method = "card") =>
            (await new StartAttemptHandler(Intents, Accounts, Providers, Secrets, TenantContext, events, clock)
                .Handle(new StartAttemptCommand(id, method, "/back"), Ct)).Value;

        public ProcessWebhookHandler Webhooks => new(Intents, Accounts, Inbox, Audit, Providers, Secrets, TenantContext, events, clock);

        public void Dispose() => Db.Dispose();
    }

    private Scope For(string tenant = "acme") => new Scope(_database, tenant, _clock, _events).Signed();

    private static ProcessWebhookCommand Report(string providerRef, string type, long amount, string eventId = "evt-1", string secret = FakeSecret, string currency = "EGP")
    {
        var body = FakePaymentProvider.Body(eventId, type, providerRef, amount, currency);
        return new ProcessWebhookCommand("fake", body, new Dictionary<string, string> { [FakePaymentProvider.SignatureHeader] = FakePaymentProvider.Sign(secret, body) });
    }

    private async Task<(string Id, string Ref)> StartedAsync(string tenant = "acme", string key = "key-1")
    {
        using var s = For(tenant);
        await s.SetUpFakeAsync();
        var intent = await s.CreateAsync(key);
        var started = await s.StartAsync(intent.Id);
        // The provider's own reference is not in the DTO, so read it from the stored attempt.
        using var read = For(tenant);
        var attempt = (await read.Intents.FirstOrDefaultAsync(new IntentByPublicIdSpec(intent.Id), Ct))!.Attempts.Single();
        started.State.ShouldBe("AwaitingPayer");
        return (intent.Id, attempt.ProviderRef!);
    }

    [Fact]
    public async Task ASignedReportPaysThePaymentOnceAndPublishesOneEvent()
    {
        var (id, reference) = await StartedAsync();

        using (var s = For())
            (await s.Webhooks.Handle(Report(reference, "payment.succeeded", 10_000), Ct)).Value.ShouldBe("Applied");

        using var read = For();
        var paid = (await new GetIntentHandler(read.Intents, _events, _clock).Handle(new GetIntentQuery(id), Ct)).Value;
        paid.State.ShouldBe("Succeeded");
        paid.ReceiptNumber.ShouldStartWith("R-2026-");
        _events.Published.Count(e => e.Type == PaymentEvents.IntentPaid).ShouldBe(1);
    }

    [Fact]
    public async Task ReplayingTheSameReportChangesNothingAndPublishesNothingMore()
    {
        var (_, reference) = await StartedAsync();
        using (var s = For()) await s.Webhooks.Handle(Report(reference, "payment.succeeded", 10_000), Ct);

        using var again = For();
        (await again.Webhooks.Handle(Report(reference, "payment.succeeded", 10_000), Ct)).Value.ShouldBe("Duplicate");

        _events.Published.Count(e => e.Type == PaymentEvents.IntentPaid).ShouldBe(1);
        using var check = For();
        (await check.Db.WebhookEvents.CountAsync(Ct)).ShouldBe(1);
    }

    [Fact]
    public async Task AReportSignedWithAnotherSecretIsRefusedAndAudited()
    {
        var (id, reference) = await StartedAsync();

        using (var s = For())
        {
            var result = await s.Webhooks.Handle(Report(reference, "payment.succeeded", 10_000, secret: "attacker-guess"), Ct);
            result.Status.ShouldBe(Ardalis.Result.ResultStatus.Unauthorized);
        }

        using var read = For();
        (await new GetIntentHandler(read.Intents, _events, _clock).Handle(new GetIntentQuery(id), Ct)).Value.State.ShouldBe("AwaitingPayer");
        (await read.Db.AuditEntries.AnyAsync(a => a.Action == "webhook.rejected", Ct)).ShouldBeTrue();
        _events.Published.ShouldNotContain(e => e.Type == PaymentEvents.IntentPaid);
    }

    [Fact]
    public async Task AWrongAmountIsAMismatchNotAPayment()
    {
        var (id, reference) = await StartedAsync();
        using (var s = For()) (await s.Webhooks.Handle(Report(reference, "payment.succeeded", 1), Ct)).Value.ShouldBe("Mismatch");

        using var read = For();
        (await new GetIntentHandler(read.Intents, _events, _clock).Handle(new GetIntentQuery(id), Ct)).Value.State.ShouldBe("AwaitingPayer");
    }

    [Fact]
    public async Task TheSameRequestKeyReturnsTheSamePaymentAndADifferentRequestIsAConflict()
    {
        using var s = For();
        var a = await s.CreateAsync("key-9", 5_000);
        var b = await s.CreateAsync("key-9", 5_000);
        b.Id.ShouldBe(a.Id);

        var other = await new CreateIntentHandler(s.Intents, s.Access, _clock).Handle(new CreateIntentCommand(new PaymentRequest(
            new PaymentSource("realestate", "deposit", "42"), "EGP", [new PaymentLineRequest("L1", "Deposit", 1, 6_000, 0)], "key-9")), Ct);
        other.Status.ShouldBe(Ardalis.Result.ResultStatus.Conflict);
        (await s.Db.Intents.CountAsync(Ct)).ShouldBe(1);
    }

    [Fact]
    public async Task ARefundWaitsForAnotherPersonAndOnlyThenGoesToTheProvider()
    {
        var (id, reference) = await StartedAsync();
        using (var s = For()) await s.Webhooks.Handle(Report(reference, "payment.succeeded", 10_000), Ct);

        // Admin asks; nothing is sent to the provider and nothing is refunded yet.
        int refundId;
        using (var ask = For())
        {
            var requested = await new RequestRefundHandler(ask.Intents, ask.Audit, ask.Occurrences, ask.Access, _events, _clock).Handle(new RequestRefundCommand(id, 4_000, "damaged"), Ct);
            requested.IsSuccess.ShouldBeTrue();
            requested.Value.RefundedMinor.ShouldBe(0);
            requested.Value.Refunds.Single().State.ShouldBe("Requested");
            refundId = requested.Value.Refunds.Single().Id;
        }
        _events.Published.Count(e => e.Type == PaymentEvents.RefundRequested).ShouldBe(1);

        ApproveRefundHandler Approver(Scope x) => new(x.Intents, x.Accounts, x.Audit, x.Providers, x.Secrets, x.TenantContext, x.Access, _events, _clock);

        // The requester cannot approve their own refund.
        using (var self = For()) await Should.ThrowAsync<DomainException>(async () => await Approver(self).Handle(new ApproveRefundCommand(id, refundId), Ct));

        // Someone else approves: it goes through the provider and completes.
        using (var other = For().Signed("approver-2"))
        {
            var done = await Approver(other).Handle(new ApproveRefundCommand(id, refundId), Ct);
            done.IsSuccess.ShouldBeTrue();
            done.Value.RefundedMinor.ShouldBe(4_000);
            done.Value.Refunds.Single().State.ShouldBe("Completed");
            done.Value.Refunds.Single().DecidedBy.ShouldBe("approver-2");
        }
        _events.Published.Count(e => e.Type == PaymentEvents.RefundCompleted).ShouldBe(1);

        // More than what is left is refused at request time; a settled refund cannot be approved again.
        using var more = For();
        await Should.ThrowAsync<DomainException>(async () => await new RequestRefundHandler(more.Intents, more.Audit, more.Occurrences, more.Access, _events, _clock)
            .Handle(new RequestRefundCommand(id, 6_001, "too much"), Ct));
        using (var again = For().Signed("approver-3")) await Should.ThrowAsync<DomainException>(async () => await Approver(again).Handle(new ApproveRefundCommand(id, refundId), Ct));

        using var audit = For();
        foreach (var action in new[] { "refund.requested", "refund.approved", "refund.completed" })
            (await audit.Db.AuditEntries.AnyAsync(a => a.Action == action, Ct)).ShouldBeTrue(action);
    }

    [Fact]
    public async Task ARejectedRefundNeverReachesTheProviderAndFreesTheAmount()
    {
        var (id, reference) = await StartedAsync();
        using (var s = For()) await s.Webhooks.Handle(Report(reference, "payment.succeeded", 10_000), Ct);
        int refundId;
        using (var ask = For())
            refundId = (await new RequestRefundHandler(ask.Intents, ask.Audit, ask.Occurrences, ask.Access, _events, _clock).Handle(new RequestRefundCommand(id, 10_000, "changed mind"), Ct)).Value.Refunds.Single().Id;

        using var no = For().Signed("approver-2");
        var rejected = await new RejectRefundHandler(no.Intents, no.Audit, no.Access, _clock).Handle(new RejectRefundCommand(id, refundId, "not eligible"), Ct);
        rejected.Value.Refunds.Single().State.ShouldBe("Failed");
        rejected.Value.RefundedMinor.ShouldBe(0);
        _events.Published.Count(e => e.Type == PaymentEvents.RefundCompleted).ShouldBe(0);

        // The whole amount can be asked for again.
        using var ask2 = For();
        (await new RequestRefundHandler(ask2.Intents, ask2.Audit, ask2.Occurrences, ask2.Access, _events, _clock).Handle(new RequestRefundCommand(id, 10_000, "again"), Ct)).IsSuccess.ShouldBeTrue();
    }

    /// <summary>A provider that needs the "payer came back" step: the fake one, plus a confirm answer we choose.</summary>
    private sealed class ConfirmingProvider(Func<string, WebhookParse?> answer) : IPaymentProvider
    {
        private readonly FakePaymentProvider _inner = new();
        public string Key => _inner.Key;
        public IReadOnlyList<string> Methods => _inner.Methods;
        public Task<AttemptStart> CreateAttemptAsync(AttemptRequest request, string secret, CancellationToken ct) => _inner.CreateAttemptAsync(request, secret, ct);
        public WebhookParse VerifyWebhook(string rawBody, IReadOnlyDictionary<string, string> headers, string secret) => _inner.VerifyWebhook(rawBody, headers, secret);
        public Task<RefundOutcome> RefundAsync(RefundRequest request, string secret, CancellationToken ct) => _inner.RefundAsync(request, secret, ct);
        public Task<WebhookParse?> ConfirmAsync(ConfirmRequest request, string secret, CancellationToken ct) => Task.FromResult(answer(request.ProviderRef));
    }

    [Fact]
    public async Task ConfirmingAfterThePayerReturnsPaysThePaymentOnceAndKeepsTheTransactionId()
    {
        var (id, reference) = await StartedAsync();
        var paid = new ConfirmingProvider(r => new WebhookParse(true, "", WebhookKind.PaymentSucceeded, r, 10_000, "EGP", "COMPLETED", "txn-1"));
        var waiting = new ConfirmingProvider(r => new WebhookParse(true, "", WebhookKind.Unknown, r));

        ConfirmPaymentHandler Confirmer(Scope x, IPaymentProvider p) => new(x.Intents, x.Accounts, x.Audit, new PaymentProviders([p]), x.Secrets, x.TenantContext, _events, _clock);

        using (var s = For()) (await Confirmer(s, waiting).Handle(new ConfirmPaymentCommand(id), Ct)).Value.State.ShouldBe("AwaitingPayer"); // not approved yet
        using (var s = For()) (await Confirmer(s, paid).Handle(new ConfirmPaymentCommand(id), Ct)).Value.State.ShouldBe("Succeeded");
        using (var s = For()) (await Confirmer(s, paid).Handle(new ConfirmPaymentCommand(id), Ct)).Value.State.ShouldBe("Succeeded"); // repeat: no second payment

        _events.Published.Count(e => e.Type == PaymentEvents.IntentPaid).ShouldBe(1);
        using var read = For();
        (await read.Intents.FirstOrDefaultAsync(new IntentByPublicIdSpec(id), Ct))!.Attempts.Single().ProviderTxnRef.ShouldBe("txn-1");
    }

    [Fact]
    public async Task APaymentWithAnotherAmountFromTheProviderIsNotPaid()
    {
        var (id, _) = await StartedAsync();
        var wrong = new ConfirmingProvider(r => new WebhookParse(true, "", WebhookKind.PaymentSucceeded, r, 1, "EGP", "COMPLETED", "txn-2"));
        using var s = For();
        var result = await new ConfirmPaymentHandler(s.Intents, s.Accounts, s.Audit, new PaymentProviders([wrong]), s.Secrets, s.TenantContext, _events, _clock).Handle(new ConfirmPaymentCommand(id), Ct);
        result.Value.State.ShouldBe("AwaitingPayer");
        (await s.Db.AuditEntries.AnyAsync(a => a.Action == "confirm.mismatch", Ct)).ShouldBeTrue();
    }

    [Fact]
    public async Task APaymentExpiresWhenItsTimeIsOverAndTakesNoAttempt()
    {
        string id;
        using (var s = For()) { await s.SetUpFakeAsync(); id = (await s.CreateAsync()).Id; }
        _clock.Now = _clock.Now.AddHours(1);

        using var late = For();
        var result = await new StartAttemptHandler(late.Intents, late.Accounts, late.Providers, late.Secrets, late.TenantContext, _events, _clock)
            .Handle(new StartAttemptCommand(id, "card", "/back"), Ct);

        result.Status.ShouldBe(Ardalis.Result.ResultStatus.Conflict);
        using var read = For();
        (await new GetIntentHandler(read.Intents, _events, _clock).Handle(new GetIntentQuery(id), Ct)).Value.State.ShouldBe("Expired");
        _events.Published.ShouldContain(e => e.Type == PaymentEvents.IntentExpired);
    }

    [Fact]
    public async Task TenantsDoNotSeeEachOthersPaymentsOrProviderSecrets()
    {
        var (id, _) = await StartedAsync("acme");

        using var globex = For("globex");
        (await new GetIntentHandler(globex.Intents, _events, _clock).Handle(new GetIntentQuery(id), Ct)).Status.ShouldBe(Ardalis.Result.ResultStatus.NotFound);
        (await new ListProviderAccountsHandler(globex.Accounts).Handle(new ListProviderAccountsQuery(), Ct)).Value.ShouldBeEmpty();
    }

    [Fact]
    public async Task TheProviderAccountNeverReturnsOrStoresThePlainSecret()
    {
        using var s = For();
        await s.SetUpFakeAsync();

        var account = (await new ListProviderAccountsHandler(s.Accounts).Handle(new ListProviderAccountsQuery(), Ct)).Value.Single();
        account.HasSecret.ShouldBeTrue();
        account.SecretHint.ShouldBe(FakeSecret[^4..]);
        System.Text.Json.JsonSerializer.Serialize(account).ShouldNotContain(FakeSecret);

        var stored = await s.Db.ProviderAccounts.SingleAsync(Ct);
        stored.SecretProtected.ShouldNotBeNull();
        // A value protected for tenant acme cannot be opened under tenant globex.
        new TestProtector().TryUnprotect(new SecretScope("soft.square.net.Payments.ProviderSecrets.v1", "globex", "fake"), stored.SecretProtected!, out _).ShouldBeFalse();
    }

    [Fact]
    public async Task AnAccountCannotBeEnabledWithoutASecret()
    {
        using var s = For();
        var result = await new PutProviderAccountHandler(s.Accounts, s.Audit, s.Providers, s.Secrets, s.TenantContext, s.Access, _clock)
            .Handle(new PutProviderAccountCommand("fake", false, true, ["card"], null), Ct);
        result.Status.ShouldBe(Ardalis.Result.ResultStatus.Invalid);
    }

    [Fact]
    public async Task TheProvidersThisHostCanTalkToAreListedWithTheirMethods()
    {
        using var s = For();
        var result = await new ListAvailableProvidersHandler(s.Providers).Handle(new ListAvailableProvidersQuery(), Ct);
        result.IsSuccess.ShouldBeTrue();
        var fake = result.Value.ShouldHaveSingleItem();
        fake.Key.ShouldBe("fake");
        fake.Methods.ShouldBe(new FakePaymentProvider().Methods);
    }

    private static ReconcileCommand Run(params ProviderTransaction[] lines) =>
        new("fake", new DateTimeOffset(2026, 12, 22, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, 23, 0, 0, 0, TimeSpan.Zero), lines);

    [Fact]
    public async Task AReportThatSaysPaidWhenWeSawNoWebhookIsRecordedForReviewAndChangesNothing()
    {
        var (id, reference) = await StartedAsync();

        using (var s = For())
            (await s.Reconciler.Handle(Run(new ProviderTransaction(reference, true, 10_000, "EGP")), Ct)).Value.ShouldBe(new ReconcileResultDto(1, 1, 0));
        // The same report again: the open difference is not recorded twice.
        using (var s = For())
            (await s.Reconciler.Handle(Run(new ProviderTransaction(reference, true, 10_000, "EGP")), Ct)).Value.ShouldBe(new ReconcileResultDto(1, 0, 1));

        using var read = For();
        var difference = await read.Db.Differences.SingleAsync(Ct);
        difference.Kind.ShouldBe(DifferenceKind.PaidOnlyAtProvider);
        difference.IntentId.ShouldBe(id);
        difference.LocalAmountMinor.ShouldBe(10_000);
        // Never a silent fix: the payment still waits.
        (await new GetIntentHandler(read.Intents, _events, _clock).Handle(new GetIntentQuery(id), Ct)).Value.State.ShouldBe("AwaitingPayer");
        _events.Published.ShouldNotContain(e => e.Type == PaymentEvents.IntentPaid);
    }

    [Fact]
    public async Task DifferencesInAmountMissingAndUnknownPaymentsAreFound()
    {
        var (_, paidRef) = await StartedAsync(key: "k-paid");
        using (var s = For()) await s.Webhooks.Handle(Report(paidRef, "payment.succeeded", 10_000, "evt-a"), Ct);
        string otherRef;
        using (var s = For())
        {
            var other = await s.CreateAsync("k-other", 5_000, "43");
            await s.StartAsync(other.Id);
            otherRef = (await s.Intents.FirstOrDefaultAsync(new IntentByPublicIdSpec(other.Id), Ct))!.Attempts.Single().ProviderRef!;
            await s.Webhooks.Handle(Report(otherRef, "payment.succeeded", 5_000, "evt-b"), Ct);
        }

        using (var s = For())
            // paidRef: the provider took another amount; otherRef: not in the report at all; fake_unknown: a payment we never made.
            (await s.Reconciler.Handle(Run(new ProviderTransaction(paidRef, true, 9_000, "EGP"), new ProviderTransaction("fake_unknown", true, 700, "EGP")), Ct))
                .Value.ShouldBe(new ReconcileResultDto(2, 3, 0));

        using var read = For();
        var kinds = (await read.Db.Differences.ToListAsync(Ct)).ToDictionary(d => d.ProviderRef, d => d.Kind);
        kinds[paidRef].ShouldBe(DifferenceKind.AmountMismatch);
        kinds[otherRef].ShouldBe(DifferenceKind.PaidOnlyHere);
        kinds["fake_unknown"].ShouldBe(DifferenceKind.UnknownAtProvider);
    }

    [Fact]
    public async Task ADifferenceIsResolvedOnceWithANoteAndAudited()
    {
        var (_, reference) = await StartedAsync();
        using (var s = For()) await s.Reconciler.Handle(Run(new ProviderTransaction(reference, true, 10_000, "EGP")), Ct);
        int id;
        using (var s = For()) id = (await s.Db.Differences.SingleAsync(Ct)).Id;

        using (var s = For("acme"))
        {
            var handler = new ResolveDifferenceHandler(s.Differences, s.Audit, s.Access, _clock);
            (await handler.Handle(new ResolveDifferenceCommand(id, "Checked at the provider; the payer paid, payment confirmed by hand."), Ct)).Value.State.ShouldBe("Resolved");
            await Should.ThrowAsync<DomainException>(async () => await handler.Handle(new ResolveDifferenceCommand(id, "again"), Ct));
        }
        using var read = For();
        (await read.Db.AuditEntries.AnyAsync(a => a.Action == "difference.resolved", Ct)).ShouldBeTrue();
        // A resolved difference no longer blocks a new one for the same payment.
        using (var s = For()) (await s.Reconciler.Handle(Run(new ProviderTransaction(reference, true, 10_000, "EGP")), Ct)).Value.Found.ShouldBe(1);
    }

    [Fact]
    public async Task WithoutLinesAProviderThatCannotListAsksForAnImport()
    {
        await StartedAsync();
        using var s = For();
        var result = await s.Reconciler.Handle(new ReconcileCommand("fake", new DateTimeOffset(2026, 12, 22, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, 23, 0, 0, 0, TimeSpan.Zero), null), Ct);
        result.Status.ShouldBe(Ardalis.Result.ResultStatus.Invalid);
    }

    [Fact]
    public async Task ADifferenceBelongsToOneTenant()
    {
        var (_, reference) = await StartedAsync("acme");
        using (var s = For("acme")) await s.Reconciler.Handle(Run(new ProviderTransaction(reference, true, 10_000, "EGP")), Ct);

        using var globex = For("globex");
        (await globex.Db.Differences.CountAsync(Ct)).ShouldBe(0);
    }

    [Fact]
    public async Task TheSweepExpiresPaymentsPastTheirTimeOnceAndPublishesOneEventEach()
    {
        var (open, _) = await StartedAsync(key: "k-open");
        using (var s = For())
        {
            await s.CreateAsync("k-fresh", 100, "99");
        }
        _clock.Now += TimeSpan.FromDays(3);
        using (var s = For()) // a payment made after the jump is not expired
            await s.CreateAsync("k-late", 100, "100");

        using (var s = For()) (await s.Sweeper.Handle(new ExpireStalePaymentsCommand(), Ct)).Value.ShouldBe(new SweepResultDto(2, false));
        using (var s = For()) (await s.Sweeper.Handle(new ExpireStalePaymentsCommand(), Ct)).Value.ShouldBe(new SweepResultDto(0, false));

        using var read = For();
        (await read.Db.Intents.CountAsync(i => i.State == IntentState.Expired, Ct)).ShouldBe(2);
        (await read.Db.Intents.CountAsync(i => i.State == IntentState.Created, Ct)).ShouldBe(1);
        _events.Published.Count(e => e.Type == PaymentEvents.IntentExpired).ShouldBe(2);
        (await read.Db.AuditEntries.CountAsync(a => a.Action == "sweep.expired", Ct)).ShouldBe(1);
        (await new GetIntentHandler(read.Intents, _events, _clock).Handle(new GetIntentQuery(open), Ct)).Value.State.ShouldBe("Expired");
    }

    [Fact]
    public async Task ErasingAPayerClearsTheirReferenceButKeepsTheMoneyRecordsAndAuditsOnlyAFingerprint()
    {
        using (var s = For())
        {
            await new CreateIntentHandler(s.Intents, s.Access, _clock).Handle(new CreateIntentCommand(new PaymentRequest(
                new PaymentSource("realestate", "deposit", "7"), "EGP", [new PaymentLineRequest("L1", "Deposit", 1, 10_000, 0)], "k-payer", PayerRef: "user-ahmed@example.test")), Ct);
            await new CreateIntentHandler(s.Intents, s.Access, _clock).Handle(new CreateIntentCommand(new PaymentRequest(
                new PaymentSource("realestate", "deposit", "8"), "EGP", [new PaymentLineRequest("L1", "Deposit", 1, 5_000, 0)], "k-other", PayerRef: "someone-else")), Ct);
        }

        using (var s = For())
        {
            var export = (await new ExportPayerDataHandler(s.Intents, s.Audit, s.Access, _clock).Handle(new ExportPayerDataQuery("user-ahmed@example.test"), Ct)).Value;
            export.Payments.Count.ShouldBe(1);
        }
        using (var s = For())
            (await new ErasePayerDataHandler(s.Intents, s.Audit, s.Access, _clock).Handle(new ErasePayerDataCommand("user-ahmed@example.test"), Ct)).Value.ShouldBe(1);

        using var read = For();
        var intents = await read.Db.Intents.OrderBy(i => i.Id).ToListAsync(Ct);
        intents[0].PayerRef.ShouldBeNull();
        intents[0].TotalMinor.ShouldBe(10_000);       // the money record stays
        intents[1].PayerRef.ShouldBe("someone-else"); // another payer untouched
        var audit = await read.Db.AuditEntries.Where(a => a.Action.StartsWith("pii.")).ToListAsync(Ct);
        audit.Count.ShouldBe(2);
        audit.ShouldAllBe(a => !a.Subject.Contains("ahmed") && !a.Detail.Contains("ahmed"));
        (await new ExportPayerDataHandler(read.Intents, read.Audit, read.Access, _clock).Handle(new ExportPayerDataQuery("user-ahmed@example.test"), Ct)).Value.Payments.ShouldBeEmpty();
    }

    private const string Unit = "/aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa/bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    [Fact]
    public async Task AUnitPathIsStoredAndTravelsOnTheEvents()
    {
        string id;
        using (var s = For())
        {
            await s.SetUpFakeAsync();
            var created = (await new CreateIntentHandler(s.Intents, s.Access, _clock).Handle(new CreateIntentCommand(new PaymentRequest(
                new PaymentSource("realestate", "deposit", "9"), "EGP", [new PaymentLineRequest("L1", "Deposit", 1, 10_000, 0)], "k-unit", UnitPath: Unit)), Ct)).Value;
            created.UnitPath.ShouldBe(Unit);
            id = created.Id;
            var started = await s.StartAsync(id);
        }
        string reference;
        using (var s = For()) reference = (await s.Intents.FirstOrDefaultAsync(new IntentByPublicIdSpec(id), Ct))!.Attempts.Single().ProviderRef!;
        using (var s = For()) await s.Webhooks.Handle(Report(reference, "payment.succeeded", 10_000), Ct);

        _events.Units.ShouldContain((PaymentEvents.IntentPaid, Unit));
    }

    [Theory]
    [InlineData("not-a-path")]
    [InlineData("/ABCDEFABCDEFABCDEFABCDEFABCDEFAB")]
    [InlineData("/aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa/short")]
    public async Task ABadUnitPathIsRefused(string path)
    {
        using var s = For();
        await Should.ThrowAsync<DomainException>(async () => await new CreateIntentHandler(s.Intents, s.Access, _clock).Handle(new CreateIntentCommand(new PaymentRequest(
            new PaymentSource("realestate", "deposit", "9"), "EGP", [new PaymentLineRequest("L1", "Deposit", 1, 10_000, 0)], "k-bad", UnitPath: path)), Ct));
    }

    private async Task<string> PaidAsync(string? unitPath, string key)
    {
        string id;
        using (var s = For())
        {
            await s.SetUpFakeAsync();
            id = (await new CreateIntentHandler(s.Intents, s.Access, _clock).Handle(new CreateIntentCommand(new PaymentRequest(
                new PaymentSource("realestate", "deposit", key), "EGP", [new PaymentLineRequest("L1", "Deposit", 1, 10_000, 0)], key, UnitPath: unitPath)), Ct)).Value.Id;
            await s.StartAsync(id);
        }
        string reference;
        using (var s = For()) reference = (await s.Intents.FirstOrDefaultAsync(new IntentByPublicIdSpec(id), Ct))!.Attempts.Single().ProviderRef!;
        using (var s = For()) await s.Webhooks.Handle(Report(reference, "payment.succeeded", 10_000), Ct);
        return id;
    }

    [Fact]
    public async Task ARefundOfAPaymentInAUnitIsAnnouncedToTheWorkflowEngineWithItsUnit()
    {
        var id = await PaidAsync(Unit, "wf-1");
        using (var ask = For())
            (await new RequestRefundHandler(ask.Intents, ask.Audit, ask.Occurrences, ask.Access, _events, _clock).Handle(new RequestRefundCommand(id, 4_000, "damaged"), Ct)).IsSuccess.ShouldBeTrue();

        var signal = _events.Published.Single(e => e.Type == WorkflowSignal.TypeOf("payments")).Data.ShouldBeOfType<WorkflowSignal>();
        signal.Event.ShouldBe("requested");
        signal.Area.ShouldBe("unit:bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb"); // the payment's own unit, the nearest
        _events.Units.ShouldContain((WorkflowSignal.TypeOf("payments"), Unit));
        using var read = For();
        read.Db.WorkflowOccurrences.Single().PublicId.ShouldBe(signal.Occurrence);
    }

    [Fact]
    public async Task ARefundOfAPaymentWithoutAUnitStaysWithThePageApproval()
    {
        var id = await PaidAsync(null, "wf-2");
        using (var ask = For())
            (await new RequestRefundHandler(ask.Intents, ask.Audit, ask.Occurrences, ask.Access, _events, _clock).Handle(new RequestRefundCommand(id, 4_000, "damaged"), Ct)).IsSuccess.ShouldBeTrue();

        _events.Published.ShouldNotContain(e => e.Type == WorkflowSignal.TypeOf("payments"));
        using var read = For();
        read.Db.WorkflowOccurrences.ShouldBeEmpty();
    }

    [Fact]
    public async Task TheWorkflowDecidesInTheNameOfTheApproverNotOfItsOwnClient()
    {
        var id = await PaidAsync(Unit, "wf-3");
        int refundId;
        using (var ask = For())
            refundId = (await new RequestRefundHandler(ask.Intents, ask.Audit, ask.Occurrences, ask.Access, _events, _clock).Handle(new RequestRefundCommand(id, 4_000, "damaged"), Ct)).Value.Refunds.Single().Id;

        ApproveRefundHandler Approver(Scope x) => new(x.Intents, x.Accounts, x.Audit, x.Providers, x.Secrets, x.TenantContext, x.Access, _events, _clock);
        // The caller is the workflow's client; the person who answered is named by the guarded route.
        using (var self = For().Signed("workflow-client")) await Should.ThrowAsync<DomainException>(async () => await Approver(self).Handle(new ApproveRefundCommand(id, refundId, "admin-1"), Ct));
        using (var ok = For().Signed("workflow-client"))
        {
            var done = await Approver(ok).Handle(new ApproveRefundCommand(id, refundId, "approver-9"), Ct);
            done.IsSuccess.ShouldBeTrue();
            done.Value.Refunds.Single().DecidedBy.ShouldBe("approver-9");
            done.Value.Refunds.Single().State.ShouldBe("Completed");
        }
    }
}
