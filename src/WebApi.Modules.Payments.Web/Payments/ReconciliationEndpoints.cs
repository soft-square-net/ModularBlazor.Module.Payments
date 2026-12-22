using soft.square.net.WebApi.Modules.Payments.Core.PaymentAggregate;
using soft.square.net.WebApi.Modules.Payments.UseCases.Payments;
using soft.square.net.WebApi.Modules.Payments.UseCases.Providers;

namespace soft.square.net.WebApi.Modules.Payments.Web.Payments;

/// <summary>
/// POST /reconciliation/runs: compare a provider's report for a time window with our payments. Without <c>lines</c> the module asks the
/// provider for its list (when the adapter can); with <c>lines</c> the report was imported. Differences are recorded, nothing is changed.
/// </summary>
public sealed class RunReconciliation : IEndpoint
{
    public sealed record Line(string ProviderRef, bool Paid, long AmountMinor, string Currency);
    public sealed record Run(string Provider, DateTimeOffset From, DateTimeOffset To, IReadOnlyList<Line>? Lines);

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder g) =>
        g.MapPost("/runs", HandleAsync).RequirePermission(PaymentsPermissions.Reconcile).WithName("Payments_RunReconciliation");

    private static async Task<Results<Ok<ReconcileResultDto>, ProblemHttpResult>> HandleAsync(Run run, ISender sender, CancellationToken ct) =>
        (await sender.Send(new ReconcileCommand(run.Provider, run.From, run.To,
            run.Lines?.Select(l => new ProviderTransaction(l.ProviderRef, l.Paid, l.AmountMinor, l.Currency.ToUpperInvariant())).ToList()), ct)).ToOkResult();
}

/// <summary>GET /reconciliation/differences?page=&amp;pageSize=&amp;state=: what the runs found, newest first.</summary>
public sealed class ListDifferences : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder g) =>
        g.MapGet("/differences", HandleAsync).RequirePermission(PaymentsPermissions.Reconcile).WithName("Payments_ListDifferences");

    private static async Task<Results<Ok<DifferencePage>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct, int page = 1, int pageSize = 20, string? state = null) =>
        (await sender.Send(new ListDifferencesQuery(page, pageSize, state), ct)).ToOkResult();
}

/// <summary>POST /reconciliation/differences/{id}/resolve: close a difference with a note of what was done.</summary>
public sealed class ResolveDifference : IEndpoint
{
    public sealed record Resolution(string Note);

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder g) =>
        g.MapPost("/differences/{id:int}/resolve", HandleAsync).RequirePermission(PaymentsPermissions.Reconcile).WithName("Payments_ResolveDifference");

    private static async Task<Results<Ok<DifferenceDto>, ProblemHttpResult>> HandleAsync(int id, Resolution request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new ResolveDifferenceCommand(id, request.Note), ct)).ToOkResult();
}
