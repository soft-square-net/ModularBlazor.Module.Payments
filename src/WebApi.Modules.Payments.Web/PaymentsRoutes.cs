using Carter;
using soft.square.net.WebApi.Modules.Payments.Web.Extensions;
using soft.square.net.WebApi.Modules.Payments.Web.Payments;

namespace soft.square.net.WebApi.Modules.Payments.Web;

public sealed class PaymentsRoutes : ICarterModule
{
    // Shares of one caller (its address and the payment or provider it calls) per minute on the public routes.
    private static readonly RateLimiter PayerLimit = new(30, TimeSpan.FromMinutes(1));
    private static readonly RateLimiter WebhookLimit = new(120, TimeSpan.FromMinutes(1));

    public void AddRoutes(IEndpointRouteBuilder app)
    {
        // Problem details for domain rules and lost races, on the module's own group (module code, unloads with it).
        var intents = app.MapGroup("/intents").WithTags("Payments").AddEndpointFilter<PaymentsProblemsFilter>();
        CreateIntent.Map(intents);
        ListIntents.Map(intents);
        GetIntent.Map(intents);
        StartAttempt.Map(intents).AddEndpointFilter(new RateLimitFilter("attempt", PayerLimit));
        ConfirmPayment.Map(intents).AddEndpointFilter(new RateLimitFilter("confirm", PayerLimit));
        RequestRefund.Map(intents);
        ApproveRefund.Map(intents);
        RejectRefund.Map(intents);
        SimulateFake.Map(intents);

        var methods = app.MapGroup("/").WithTags("Payments").AddEndpointFilter<PaymentsProblemsFilter>();
        ListMethods.Map(methods);

        var webhooks = app.MapGroup("/webhooks").WithTags("Webhooks").AddEndpointFilter<PaymentsProblemsFilter>();
        ProviderWebhook.Map(webhooks).AddEndpointFilter(new RateLimitFilter("webhook", WebhookLimit));

        var reconciliation = app.MapGroup("/reconciliation").WithTags("Reconciliation").AddEndpointFilter<PaymentsProblemsFilter>();
        RunReconciliation.Map(reconciliation);
        ListDifferences.Map(reconciliation);
        ResolveDifference.Map(reconciliation);

        // The same problem filter as the other groups: a copy of a command that loses a race (a concurrency conflict) answers 409, not 500.
        var workflow = app.MapGroup("/workflow").WithTags("Workflow").AddEndpointFilter<PaymentsProblemsFilter>();
        WorkflowEndpoints.Map(workflow);

        var housekeeping = app.MapGroup("/housekeeping").WithTags("Housekeeping").AddEndpointFilter<PaymentsProblemsFilter>();
        ExpireStalePayments.Map(housekeeping);

        var privacy = app.MapGroup("/privacy").WithTags("Privacy").AddEndpointFilter<PaymentsProblemsFilter>();
        ExportPayerData.Map(privacy);
        ErasePayerData.Map(privacy);

        var providers = app.MapGroup("/providers").WithTags("Providers").AddEndpointFilter<PaymentsProblemsFilter>();
        ProviderAccounts.Map(providers);
    }
}
