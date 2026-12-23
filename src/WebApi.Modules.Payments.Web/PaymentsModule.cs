using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;
using soft.square.net.WebApi.Contracts;
using soft.square.net.WebApi.Contracts.Workflows;
using soft.square.net.WebApi.Modules.Payments.UseCases;
using soft.square.net.WebApi.Modules.Payments.Web.Configurations;

namespace soft.square.net.WebApi.Modules.Payments.Web;

/// <summary>
/// The module: its manifest (id, name, version, route prefix, default settings, permissions) and its services.
/// This is the composition root (the Ardalis template's Program.cs): the runtime creates it, reads the manifest and
/// calls <see cref="ConfigureServices"/> on the module's own container; the endpoints are in
/// <see cref="PaymentsRoutes"/>, mapped under <c>/api/payments</c>. Tenant data, schema "payments".
/// </summary>
public sealed class PaymentsModule : IRuntimeModule
{
    public ModuleManifest Manifest => Declared;

    public static ModuleManifest Declared { get; } = new("payments", "Payments", "0.2.0", "payments")
    {
        Description = "Online payments: payment requests from other modules, hosted checkout, provider adapters, refunds. Card data is never stored.",
        DefaultSettings = new Dictionary<string, string?> { ["Payments:MaxPageSize"] = "100", ["Payments:FakeProviderEnabled"] = "false", ["Payments:SweepIntervalMinutes"] = "5" },
        Permissions = PaymentsPermissions.All,
        Workflows = new(new(PaymentsWorkflowNames.Domain, Titles("Payments", "المدفوعات")), PaymentsWorkflowNames.Command)
        {
            RecordTypes = [new(PaymentsWorkflowNames.RecordType, Titles("Refund request", "طلب استرداد"))],
            Actions =
            [
                Decision(PaymentsWorkflowNames.ApproveAction, "approved", Titles("Approve the refund and send it to the provider", "اعتماد الاسترداد وإرساله لمزود الدفع"), Titles("Approved", "معتمد")) with
                {
                    // Who may decide: "Ask user" in a workflow names this action ("Approvers of this record").
                    ApproversPath = "workflow/refunds/{id}/approvers"
                },
                Decision(PaymentsWorkflowNames.RejectAction, "rejected", Titles("Reject the refund request", "رفض طلب الاسترداد"), Titles("Rejected", "مرفوض"))
            ],
            Events =
            [
                new(PaymentsWorkflowNames.Requested, 1, PaymentsWorkflowNames.RecordType, WorkflowEventKinds.Start, "workflow/refunds/{id}/requested",
                    Titles("Refund requested", "طُلب استرداد"))
                {
                    PayloadSchema = Schema("""{ "type": "object", "required": ["version"], "properties": { "version": { "type": "integer" } } }""")
                }
            ],
            DefaultWorkflows = ["Workflows/refund-approval.v1.json"]
        }
    };

    public void ConfigureServices(IServiceCollection services, IConfiguration settings) => services.AddServiceConfigs(settings);

    /// <summary>An action that records a person's decision. Both need the refund approve permission.</summary>
    private static WorkflowActionDefinition Decision(string key, string outcome, Dictionary<string, string> titles, Dictionary<string, string> outcomeTitles) =>
        new(key, 1, PaymentsWorkflowNames.RecordType, $"workflow/refunds/{{id}}/{key}", titles, [new(outcome, outcomeTitles)])
        {
            DecisionPermission = PaymentsPermissions.RefundApprove,
            DecisionRequired = true,
            InputSchema = Schema("""{ "type": "object", "properties": { "note": { "type": "string", "maxLength": 500, "x-titles": { "en": "Note", "ar": "ملاحظة" } } } }""")
        };

    private static Dictionary<string, string> Titles(string en, string ar) => new() { ["en"] = en, ["ar"] = ar };

    // Cloned: the host copies the declaration after the document that read it is gone.
    private static JsonElement Schema(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
