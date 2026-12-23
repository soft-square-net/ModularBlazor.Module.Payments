using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Contracts.Security;
using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Contracts.Workflows;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Data.Messaging;
using soft.square.net.WebApi.Modules.Payments.Core.Contracts;
using soft.square.net.WebApi.Modules.Payments.Core.PaymentAggregate;
using soft.square.net.WebApi.Modules.Payments.Infrastructure.Data;
using soft.square.net.WebApi.Modules.Payments.UseCases;
using soft.square.net.WebApi.Modules.Payments.UseCases.Payments;
using soft.square.net.WebApi.Modules.Payments.UseCases.Providers;
using soft.square.net.WebApi.Modules.Payments.UseCases.Providers.Fake;
using soft.square.net.WebApi.Modules.Payments.Web;
using soft.square.net.WebApi.Modules.Payments.Web.Configurations;
using soft.square.net.WebApi.Modules.Payments.Web.Payments;

namespace soft.square.net.WebApi.Modules.Payments.WorkflowTests;

/// <summary>
/// The module's real routes on a test server. What the platform's host provides is stood in for: sign-in (a header names
/// the caller), the tenant (<c>X-Tenant</c>), grants, the domain's identity, and the outbox, which here only adds a row to
/// the module's context, so a notice is saved with its change or not at all. The payment provider is the module's fake one.
/// </summary>
public sealed class PaymentsHost : IAsyncDisposable
{
    public const string Engine = "workflow-payments";
    public const string Tenant = "acme";
    public const string Requester = "rita";
    public const string Approver = "dan";
    public const string Admin = "amy";
    public const string Root = "0123456789abcdef0123456789abcdef";
    public const string Unit = "fedcba9876543210fedcba9876543210";
    public const string UnitPath = $"/{Root}/{Unit}";
    public static readonly string UnitScope = $"unit:{Unit}";
    public const string FakeSecret = "test-only-secret-not-a-credential";

    private readonly string _database = Path.Combine(Path.GetTempPath(), $"payments-{Guid.NewGuid():n}.db");
    private WebApplication _app = null!;
    private int _keys;

    public Grants Grants { get; } = new();

    public static async Task<PaymentsHost> StartAsync()
    {
        var host = new PaymentsHost();
        await host.StartCoreAsync();
        return host;
    }

    private async Task StartCoreAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        var services = builder.Services;
        services.AddHttpContextAccessor();
        services.AddAuthentication("test").AddScheme<AuthenticationSchemeOptions, HeaderSignIn>("test", null);
        services.AddAuthorization();
        services.AddSingleton(Grants);
        services.AddScoped<IAuthorizationHandler, PermissionHandler>();
        services.AddScoped<ITenantContext, HeaderTenant>();
        services.AddScoped<IAccessScopes, TestAccess>();
        services.AddScoped<IGrantStore, TestGrantStore>();
        services.AddSingleton<IWorkflowIdentities, PaymentsIdentity>();
        services.AddSingleton<ISecretProtector, TestProtector>();
        services.AddSingleton(TimeProvider.System);
        services.AddDbContext<PaymentsDbContext>(options => options.UseSqlite($"Data Source={_database};Default Timeout=30"));
        services.AddScoped<DbContext>(sp => sp.GetRequiredService<PaymentsDbContext>());
        services.AddScoped(typeof(IRepository<>), typeof(EfRepository<>));
        services.AddScoped(typeof(IReadRepository<>), typeof(EfRepository<>));
        services.AddScoped<IIntegrationEvents, OutboxRows>();
        services.Configure<PaymentsOptions>(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["FakeProviderEnabled"] = "true", ["MaxPageSize"] = "100"
        }).Build());
        services.AddSingleton<IPaymentProvider, FakePaymentProvider>();
        services.AddScoped<PaymentProviders>();
        services.AddScoped<PaymentsWorkflowRecords>();
        services.AddScoped<WorkflowCommandGuard>();
        services.AddScoped<WorkflowEventGuard>();
        services.AddScoped<WorkflowApproversGuard>();
        services.AddMediatorSourceGen();

        _app = builder.Build();
        _app.UseAuthentication();
        _app.UseAuthorization();
        new PaymentsRoutes().AddRoutes(_app.MapGroup("/api/payments"));
        await _app.StartAsync();

        await InDatabaseAsync(async db =>
        {
            await db.Database.EnsureCreatedAsync();
            return await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;");
        });

        Reset();
        // The tenant's fake provider account, set up the way an administrator does.
        (await SendAsync(HttpMethod.Put, "providers/fake", Admin,
            new ProviderAccounts.AccountBody(false, true, ["card"], FakeSecret))).EnsureSuccessStatusCode();
    }

    /// <summary>The rights of the happy path, in the tenant: whatever an earlier check took away comes back.</summary>
    public void Reset()
    {
        Grants.Add(Tenant, Engine, PaymentsWorkflowNames.Command, AccessScope.Tenant);
        Grants.Add(Tenant, Admin, PaymentsPermissions.ProvidersManage, AccessScope.Tenant);
        Grants.Add(Tenant, Admin, PaymentsPermissions.Request, AccessScope.Tenant);
        Grants.Add(Tenant, Requester, PaymentsPermissions.RefundRequest, AccessScope.Tenant);
        Grants.Add(Tenant, Approver, PaymentsPermissions.RefundApprove, UnitScope);
    }

    public async ValueTask DisposeAsync()
    {
        await _app.DisposeAsync();
        SqliteConnection.ClearAllPools();
        File.Delete(_database);
    }

    public async Task<T> InDatabaseAsync<T>(Func<PaymentsDbContext, Task<T>> work, string tenant = Tenant)
    {
        await using var scope = _app.Services.CreateAsyncScope();
        var db = new PaymentsDbContext(scope.ServiceProvider.GetRequiredService<DbContextOptions<PaymentsDbContext>>(), new FixedTenant(tenant));
        return await work(db);
    }

    public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, string? caller, object? body = null,
        string tenant = Tenant, string? actor = null)
    {
        using var client = _app.GetTestClient();
        var request = new HttpRequestMessage(method, $"/api/payments/{path}");
        if (caller is not null) request.Headers.Add("X-Test-User", caller);
        if (actor is not null) request.Headers.Add("X-Test-Actor", actor);
        request.Headers.Add("X-Tenant", tenant);
        if (body is not null) request.Content = JsonContent.Create(body);
        return await client.SendAsync(request);
    }

    private async Task<IntentDto> ReadIntentAsync(HttpResponseMessage answer)
    {
        answer.EnsureSuccessStatusCode();
        return (await answer.Content.ReadFromJsonAsync<IntentDto>(JsonSerializerOptions.Web))!;
    }

    /// <summary>A paid payment of a unit's (by the fake provider's signed report), ready to be refunded.</summary>
    public async Task<IntentDto> PaidAsync(string? unitPath = UnitPath)
    {
        var request = new PaymentRequest(new("realestate", "deposit", "42"), "EGP", [new("L1", "Deposit", 1, 10_000, 0)],
            $"key-{Interlocked.Increment(ref _keys)}", UnitPath: unitPath);
        var intent = await ReadIntentAsync(await SendAsync(HttpMethod.Post, "intents", Admin, request));
        await ReadIntentAsync(await SendAsync(HttpMethod.Post, $"intents/{intent.Id}/attempts", Requester,
            new StartAttempt.NewAttempt("card", "/back")));
        return await ReadIntentAsync(await SendAsync(HttpMethod.Post, $"intents/{intent.Id}/fake-report?succeed=true", Requester));
    }

    /// <summary>A refund asked for by <see cref="Requester"/>, as the page does; the module puts a notice in its outbox.</summary>
    public async Task<(IntentDto Payment, RefundDto Refund)> RequestedAsync(string? unitPath = UnitPath)
    {
        var paid = await PaidAsync(unitPath);
        var after = await ReadIntentAsync(await SendAsync(HttpMethod.Post, $"intents/{paid.Id}/refunds", Requester,
            new RequestRefund.NewRefund(2_000, "Customer changed their mind")));
        return (after, after.Refunds.Single());
    }

    /// <summary>The notice the module put in its outbox for a refund's happening.</summary>
    public async Task<WorkflowSignal> NoticeAsync(int refundId, string happening, string tenant = Tenant)
    {
        var rows = await InDatabaseAsync(db => db.Set<OutboxMessage>().AsNoTracking().ToListAsync(), tenant);
        return rows.Select(r => IntegrationEnvelope.Parse(r.Envelope))
            .Where(e => e.TenantId == tenant && e.Type == WorkflowSignal.TypeOf(PaymentsWorkflowNames.ModuleId))
            .Select(e => e.DataAs<WorkflowSignal>())
            .Single(n => n.Event == happening && n.Record == PaymentsWorkflowNames.Record(refundId));
    }

    public Task<HttpResponseMessage> ConfirmAsync(WorkflowSignal notice, string runId, string caller = Engine,
        string tenant = Tenant, string? area = null) =>
        SendAsync(HttpMethod.Post, $"workflow/refunds/{notice.Record.Split(':')[2]}/{notice.Event}", caller,
            new WorkflowEventConfirmRequest(notice.Occurrence, runId, notice.Record, area ?? notice.Area), tenant);

    /// <summary>A requested refund whose start the engine confirmed.</summary>
    public async Task<(IntentDto Payment, RefundDto Refund, string RunId)> StartedAsync()
    {
        var (payment, refund) = await RequestedAsync();
        var runId = NewRunId();
        (await ConfirmAsync(await NoticeAsync(refund.Id, PaymentsWorkflowNames.Requested), runId)).EnsureSuccessStatusCode();
        return (payment, refund, runId);
    }

    public static string NewRunId() => "wr" + Guid.NewGuid().ToString("n");

    public static WorkflowCommandEnvelope Decision(IntentDto payment, RefundDto refund, string runId, string person = Approver,
        long version = 1, string? note = null) =>
        new(Guid.NewGuid().ToString("n"), runId, PaymentsWorkflowNames.Record(refund.Id), UnitScope, version,
            new(person, "task1"), note is null ? null : JsonSerializer.SerializeToElement(new { note }));

    public Task<HttpResponseMessage> CommandAsync(WorkflowCommandEnvelope command, string caller = Engine,
        string tenant = Tenant, string action = PaymentsWorkflowNames.ApproveAction) =>
        SendAsync(HttpMethod.Post, $"workflow/refunds/{command.Record.Split(':')[2]}/{action}", caller, command, tenant);

    public Task<HttpResponseMessage> ApproversAsync(WorkflowApproversRequest asked, string caller = Engine,
        string tenant = Tenant) =>
        SendAsync(HttpMethod.Post, $"workflow/refunds/{asked.Record.Split(':')[2]}/approvers", caller, asked, tenant);

    public Task<Refund> ReadAsync(int refundId) =>
        InDatabaseAsync(async db => (await db.Intents.AsNoTracking().Include(i => i.Refunds)
            .SingleAsync(i => i.Refunds.Any(r => r.Id == refundId))).Refunds.Single(r => r.Id == refundId));

    private sealed class HeaderSignIn(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync() =>
            Task.FromResult(Request.Headers["X-Test-User"].ToString() is { Length: > 0 } user
                ? AuthenticateResult.Success(new(new ClaimsPrincipal(
                    new ClaimsIdentity([new Claim("sub", user)], "test")), "test"))
                : AuthenticateResult.NoResult());
    }

    private sealed class HeaderTenant(IHttpContextAccessor http) : ITenantContext
    {
        public TenantInfo? Tenant => http.HttpContext?.Request.Headers["X-Tenant"].ToString() is { Length: > 0 } id
            ? new FixedTenant(id).Tenant
            : null;

        public string? ResolvedBy => "header";
    }

    private sealed class FixedTenant(string id) : ITenantContext
    {
        public TenantInfo? Tenant { get; } = new(id, id, TenantStatus.Active, [], "test", id);
        public string? ResolvedBy => "test";
    }

    private sealed class PaymentsIdentity : IWorkflowIdentities
    {
        public string? ClientIdOf(string domain) => domain == PaymentsWorkflowNames.Domain ? Engine : null;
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

    private sealed class TestAccess(IHttpContextAccessor http, ITenantContext tenant, Grants grants) : IAccessScopes
    {
        public string? UserId => http.HttpContext?.User.FindFirst("sub")?.Value;

        public string? ActorId => http.HttpContext?.Request.Headers["X-Test-Actor"].ToString() is { Length: > 0 } actor
            ? actor
            : null;

        private string Here => tenant.Tenant!.Id;

        public Task<bool> HasPermissionAsync(string permission, CancellationToken ct = default) =>
            Task.FromResult(grants.Scopes(Here, UserId, permission).Any());

        public Task<bool> HasPermissionAsync(string permission, IReadOnlyCollection<string> resourceScopes,
            CancellationToken ct = default) => UserHasPermissionAsync(UserId!, permission, resourceScopes, ct);

        public Task<IReadOnlyList<string>> ScopesAsync(string permission, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<string>>([.. grants.Scopes(Here, UserId, permission)]);

        public Task<IReadOnlyCollection<string>> PermissionsAsync(CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<bool> UserHasPermissionAsync(string userId, string permission,
            IReadOnlyCollection<string> resourceScopes, CancellationToken ct = default) =>
            Task.FromResult(grants.Scopes(Here, userId, permission)
                .Any(scope => scope == AccessScope.Tenant || resourceScopes.Contains(scope)));
    }

    /// <summary>The platform's grant store, for the one thing the module does with it: reading a user's grants.</summary>
    private sealed class TestGrantStore(ITenantContext tenant, Grants grants) : IGrantStore
    {
        public Task<IReadOnlyList<AccessGrant>> ListAsync(string? userId = null, string? source = null,
            CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<AccessGrant>>([.. grants.Of(tenant.Tenant!.Id, userId!).Select(g =>
                new AccessGrant(Guid.NewGuid(), tenant.Tenant!.Id, userId!, g.Permission, g.Scope, null, null,
                    GrantSources.Standing, DateTimeOffset.UtcNow, null))]);

        public Task<AccessGrant> AddAsync(NewGrant grant, string source = GrantSources.Standing,
            CancellationToken ct = default) => throw new NotSupportedException();

        public Task<bool> RevokeAsync(Guid id, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<int> EndAsync(string userId, string source, DateTimeOffset at, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task ReplaceSourceAsync(string source, IReadOnlyCollection<NewGrant> grants1,
            CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class PermissionHandler(IAccessScopes access) : AuthorizationHandler<PermissionRequirement>
    {
        protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context,
            PermissionRequirement requirement)
        {
            foreach (var permission in requirement.AnyOf)
                if (await access.HasPermissionAsync(permission))
                {
                    context.Succeed(requirement);
                    return;
                }
        }
    }

    private sealed class OutboxRows(PaymentsDbContext db, ITenantContext tenant) : IIntegrationEvents
    {
        public IntegrationEnvelope Publish(string type, object data, string subject, string? unitPath = null,
            string? orgId = null)
        {
            var envelope = new IntegrationEnvelope(Guid.NewGuid(), type, tenant.Tenant!.Id, subject, DateTimeOffset.UtcNow,
                Guid.NewGuid().ToString("n"), PaymentsWorkflowNames.ModuleId,
                JsonSerializer.SerializeToElement(data, IntegrationEnvelope.JsonOptions), orgId, unitPath);
            db.Set<OutboxMessage>().Add(new OutboxMessage
            {
                Id = envelope.Id, Type = type, TenantId = envelope.TenantId, OccurredAt = envelope.OccurredAt,
                Envelope = JsonSerializer.Serialize(envelope, IntegrationEnvelope.JsonOptions)
            });
            return envelope;
        }
    }
}

public sealed class Grants
{
    private readonly ConcurrentDictionary<(string Tenant, string User, string Permission, string Scope), bool> _all = new();

    public void Add(string tenant, string user, string permission, string scope) => _all[(tenant, user, permission, scope)] = true;

    public void Remove(string tenant, string user, string permission)
    {
        foreach (var key in _all.Keys.Where(k => k.Tenant == tenant && k.User == user && k.Permission == permission))
            _all.TryRemove(key, out _);
    }

    public IEnumerable<(string Permission, string Scope)> Of(string tenant, string user) =>
        _all.Keys.Where(k => k.Tenant == tenant && k.User == user).Select(k => (k.Permission, k.Scope));

    public IEnumerable<string> Scopes(string tenant, string? user, string permission) =>
        _all.Keys.Where(k => k.Tenant == tenant && k.User == user && k.Permission == permission).Select(k => k.Scope);
}
