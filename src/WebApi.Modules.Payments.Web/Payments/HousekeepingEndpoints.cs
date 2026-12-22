using soft.square.net.WebApi.Modules.Payments.UseCases.Payments;

namespace soft.square.net.WebApi.Modules.Payments.Web.Payments;

/// <summary>POST /housekeeping/expire: close the payments that ran out of time, a batch at a time (<c>more</c> true = call again).</summary>
public sealed class ExpireStalePayments : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder g) =>
        g.MapPost("/expire", HandleAsync).RequirePermission(PaymentsPermissions.Maintain).WithName("Payments_ExpireStale");

    private static async Task<Results<Ok<SweepResultDto>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new ExpireStalePaymentsCommand(), ct)).ToOkResult();
}

/// <summary>GET /privacy/export?payerRef=: the payments held for one payer reference (the payer reference is a query value, never a path).</summary>
public sealed class ExportPayerData : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder g) =>
        g.MapGet("/export", HandleAsync).RequirePermission(PaymentsPermissions.PiiExport).WithName("Payments_ExportPayer");

    private static async Task<Results<Ok<PayerExportDto>, ProblemHttpResult>> HandleAsync(string payerRef, ISender sender, CancellationToken ct) =>
        (await sender.Send(new ExportPayerDataQuery(payerRef), ct)).ToOkResult();
}

/// <summary>POST /privacy/erase: clear one payer reference from their payments; the money records stay. Answers how many payments changed.</summary>
public sealed class ErasePayerData : IEndpoint
{
    public sealed record Erasure(string PayerRef);

    public static RouteHandlerBuilder Map(IEndpointRouteBuilder g) =>
        g.MapPost("/erase", HandleAsync).RequirePermission(PaymentsPermissions.PiiErase).WithName("Payments_ErasePayer");

    private static async Task<Results<Ok<int>, ProblemHttpResult>> HandleAsync(Erasure request, ISender sender, CancellationToken ct) =>
        (await sender.Send(new ErasePayerDataCommand(request.PayerRef), ct)).ToOkResult();
}
