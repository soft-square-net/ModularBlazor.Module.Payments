using Carter;
using soft.square.net.WebApi.Modules.Payments.Web.Payments;

namespace soft.square.net.WebApi.Modules.Payments.Web;

public sealed class PaymentsRoutes : ICarterModule
{
    public void AddRoutes(IEndpointRouteBuilder app)
    {
        // Problem details for domain rules and lost races, on the module's own group (module code, unloads with it).
        var intents = app.MapGroup("/intents").WithTags("Payments").AddEndpointFilter<PaymentsProblemsFilter>();
        CreateIntent.Map(intents);
        ListIntents.Map(intents);
        GetIntent.Map(intents);
        StartAttempt.Map(intents);
        ConfirmPayment.Map(intents);
        RequestRefund.Map(intents);
        ApproveRefund.Map(intents);
        RejectRefund.Map(intents);
        SimulateFake.Map(intents);

        var methods = app.MapGroup("/").WithTags("Payments").AddEndpointFilter<PaymentsProblemsFilter>();
        ListMethods.Map(methods);

        var webhooks = app.MapGroup("/webhooks").WithTags("Webhooks").AddEndpointFilter<PaymentsProblemsFilter>();
        ProviderWebhook.Map(webhooks);

        var reconciliation = app.MapGroup("/reconciliation").WithTags("Reconciliation").AddEndpointFilter<PaymentsProblemsFilter>();
        RunReconciliation.Map(reconciliation);
        ListDifferences.Map(reconciliation);
        ResolveDifference.Map(reconciliation);

        var providers = app.MapGroup("/providers").WithTags("Providers").AddEndpointFilter<PaymentsProblemsFilter>();
        ProviderAccounts.Map(providers);
    }
}
