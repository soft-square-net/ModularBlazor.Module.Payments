using System.Text;
using Microsoft.AspNetCore.Mvc;
using soft.square.net.WebApi.Modules.Payments.Core.Contracts;
using soft.square.net.WebApi.Modules.Payments.UseCases.Payments;

namespace soft.square.net.WebApi.Modules.Payments.Web.Payments;

/// <summary>POST /intents: ask for a payment (idempotent by the request's key); 201 with the payment, or 200 when the key already made one.</summary>
public sealed class CreateIntent : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder g) =>
        g.MapPost("/", HandleAsync).RequirePermission(PaymentsPermissions.Request).WithName("Payments_CreateIntent");

    private static async Task<Results<Created<IntentDto>, ProblemHttpResult>> HandleAsync(PaymentRequest request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new CreateIntentCommand(request), ct)).ToCreatedResult(i => $"intents/{i.Id}");
}

/// <summary>GET /intents/{id}: the payment behind a payer's link. Any signed-in user who has the (unguessable) id.</summary>
public sealed class GetIntent : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder g) =>
        g.MapGet("/{id}", HandleAsync).WithName("Payments_GetIntent");

    private static async Task<Results<Ok<IntentDto>, ProblemHttpResult>> HandleAsync(string id, ISender sender, CancellationToken ct) =>
        (await sender.Send(new GetIntentQuery(id), ct)).ToOkResult();
}

/// <summary>GET /intents?page=&amp;pageSize=&amp;state=: the tenant's payments, newest first.</summary>
public sealed class ListIntents : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder g) =>
        g.MapGet("/", HandleAsync).RequirePermission(PaymentsPermissions.Read).WithName("Payments_ListIntents");

    private static async Task<Results<Ok<IntentPage>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct, int page = 1, int pageSize = 20, string? state = null) =>
        (await sender.Send(new ListIntentsQuery(page, pageSize, state), ct)).ToOkResult();
}

/// <summary>GET /methods: the methods the payer can choose now.</summary>
public sealed class ListMethods : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder g) =>
        g.MapGet("/methods", HandleAsync).WithName("Payments_ListMethods");

    private static async Task<Results<Ok<IReadOnlyList<MethodOption>>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct, string? currency = null) =>
        (await sender.Send(new ListMethodsQuery(currency), ct)).ToOkResult();
}

/// <summary>POST /intents/{id}/attempts: start paying with a method; returns the payment with the attempt (redirect or voucher).</summary>
public sealed class StartAttempt : IEndpoint
{
    public sealed record NewAttempt(string Method, string? ReturnUrl);

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder g) =>
        g.MapPost("/{id}/attempts", HandleAsync).WithName("Payments_StartAttempt");

    private static async Task<Results<Ok<IntentDto>, ProblemHttpResult>> HandleAsync(string id, NewAttempt request, HttpRequest http, ISender sender, CancellationToken ct) =>
        (await sender.Send(new StartAttemptCommand(id, request.Method, SameOriginReturn(request.ReturnUrl, http, id)), ct)).ToOkResult();

    /// <summary>The payer returns to this site only: another host in the return address is replaced by the payment's own page (no open redirect through a payment).</summary>
    internal static string SameOriginReturn(string? returnUrl, HttpRequest http, string id)
    {
        var fallback = $"{http.Scheme}://{http.Host}/payments/pay/{id}/result";
        if (string.IsNullOrWhiteSpace(returnUrl)) return fallback;
        if (returnUrl.StartsWith('/') && !returnUrl.StartsWith("//", StringComparison.Ordinal)) return $"{http.Scheme}://{http.Host}{returnUrl}";
        return Uri.TryCreate(returnUrl, UriKind.Absolute, out var u) && u.Authority.Equals(http.Host.ToString(), StringComparison.OrdinalIgnoreCase) && u.Scheme is "http" or "https" ? returnUrl : fallback;
    }
}

/// <summary>POST /intents/{id}/confirm: the payer came back from the provider; finish or read the payment at the provider (idempotent).</summary>
public sealed class ConfirmPayment : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder g) =>
        g.MapPost("/{id}/confirm", HandleAsync).WithName("Payments_ConfirmPayment");

    private static async Task<Results<Ok<IntentDto>, ProblemHttpResult>> HandleAsync(string id, ISender sender, CancellationToken ct) =>
        (await sender.Send(new ConfirmPaymentCommand(id), ct)).ToOkResult();
}

/// <summary>POST /intents/{id}/refunds: ask for a refund of a paid payment, in full or part. It waits for an approver.</summary>
public sealed class RequestRefund : IEndpoint
{
    public sealed record NewRefund(long AmountMinor, string Reason);

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder g) =>
        g.MapPost("/{id}/refunds", HandleAsync).RequirePermission(PaymentsPermissions.RefundRequest).WithName("Payments_RequestRefund");

    private static async Task<Results<Ok<IntentDto>, ProblemHttpResult>> HandleAsync(string id, NewRefund request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new RequestRefundCommand(id, request.AmountMinor, request.Reason), ct)).ToOkResult();
}

/// <summary>POST /intents/{id}/refunds/{refundId}/approve: approve a requested refund (not your own) and send it to the provider.</summary>
public sealed class ApproveRefund : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder g) =>
        g.MapPost("/{id}/refunds/{refundId:int}/approve", HandleAsync).RequirePermission(PaymentsPermissions.RefundApprove).WithName("Payments_ApproveRefund");

    private static async Task<Results<Ok<IntentDto>, ProblemHttpResult>> HandleAsync(string id, int refundId, ISender sender, CancellationToken ct) =>
        (await sender.Send(new ApproveRefundCommand(id, refundId), ct)).ToOkResult();
}

/// <summary>POST /intents/{id}/refunds/{refundId}/reject: turn a requested refund down.</summary>
public sealed class RejectRefund : IEndpoint
{
    public sealed record Rejection(string? Reason);

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder g) =>
        g.MapPost("/{id}/refunds/{refundId:int}/reject", HandleAsync).RequirePermission(PaymentsPermissions.RefundApprove).WithName("Payments_RejectRefund");

    private static async Task<Results<Ok<IntentDto>, ProblemHttpResult>> HandleAsync(string id, int refundId, Rejection request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new RejectRefundCommand(id, refundId, request.Reason), ct)).ToOkResult();
}

/// <summary>POST /intents/{id}/fake-report?succeed=true: development only (fake provider on), else 404.</summary>
public sealed class SimulateFake : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder g) =>
        g.MapPost("/{id}/fake-report", HandleAsync).WithName("Payments_FakeReport");

    private static async Task<Results<Ok<IntentDto>, ProblemHttpResult>> HandleAsync(string id, ISender sender, CancellationToken ct, bool succeed = true) =>
        (await sender.Send(new SimulateFakePaymentCommand(id, succeed), ct)).ToOkResult();
}

/// <summary>GET /providers and PUT /providers/{provider}: the connected providers (no secrets) and their set-up.</summary>
public sealed class ProviderAccounts : IEndpoint
{
    public sealed record AccountBody(bool Live, bool Enabled, IReadOnlyList<string> Methods, string? Secret);

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder g)
    {
        g.MapPut("/{provider}", PutAsync).RequirePermission(PaymentsPermissions.ProvidersManage).WithName("Payments_PutProvider");
        g.MapGet("/available", AvailableAsync).RequirePermission(PaymentsPermissions.ProvidersManage).WithName("Payments_ListAvailableProviders");
        return g.MapGet("/", ListAsync).RequirePermission(PaymentsPermissions.ProvidersManage).WithName("Payments_ListProviders");
    }

    private static async Task<Results<Ok<IReadOnlyList<ProviderInfoDto>>, ProblemHttpResult>> AvailableAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new ListAvailableProvidersQuery(), ct)).ToOkResult();

    private static async Task<Results<Ok<IReadOnlyList<ProviderAccountDto>>, ProblemHttpResult>> ListAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new ListProviderAccountsQuery(), ct)).ToOkResult();

    private static async Task<Results<Ok<ProviderAccountDto>, ProblemHttpResult>> PutAsync(string provider, AccountBody body, ISender sender, CancellationToken ct) =>
        (await sender.Send(new PutProviderAccountCommand(provider, body.Live, body.Enabled, body.Methods, body.Secret), ct)).ToOkResult();
}

/// <summary>
/// POST /webhooks/{provider}: a provider's report (public: the signature is the credential). The raw body is read as sent
/// (64 KB at most), the query's <c>hmac</c> (Paymob puts its signature there) is handed on with the headers, a wrong
/// signature or an unknown provider answers 401 with no detail, and a valid report answers 200 fast.
/// </summary>
public sealed class ProviderWebhook : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder g) =>
        g.MapPost("/{provider}", HandleAsync).AllowAnonymous().ExcludeFromDescription().WithName("Payments_ProviderWebhook");

    private static async Task<IResult> HandleAsync(string provider, HttpRequest request, ISender sender, CancellationToken ct)
    {
        if (request.ContentLength is > ProcessWebhookHandler.MaxBodyBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        using var reader = new StreamReader(request.Body, Encoding.UTF8);
        var buffer = new char[ProcessWebhookHandler.MaxBodyBytes + 1];
        var read = await reader.ReadBlockAsync(buffer, ct);
        if (read > ProcessWebhookHandler.MaxBodyBytes) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);

        var headers = request.Headers.ToDictionary(h => h.Key.ToLowerInvariant(), h => h.Value.ToString());
        if (request.Query.TryGetValue("hmac", out var hmac)) headers["hmac"] = hmac.ToString();
        var result = await sender.Send(new ProcessWebhookCommand(provider.ToLowerInvariant(), new string(buffer, 0, read), headers), ct);
        return result.IsSuccess ? Results.Ok() : Results.StatusCode(result.Status == Ardalis.Result.ResultStatus.Invalid ? 400 : 401);
    }
}
