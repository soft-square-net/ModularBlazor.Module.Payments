using System.Net.Http.Json;
using soft.square.net.WebApi.Contracts;
using soft.square.net.WebApi.Contracts.Workflows;
using soft.square.net.WebApi.Modules.Payments.UseCases;
using soft.square.net.WebApi.Modules.Payments.Web;
using soft.square.net.WebApi.Workflows.Testing;

namespace soft.square.net.WebApi.Modules.Payments.WorkflowTests;

/// <summary>The platform's contract test kit, over the module's real refund routes: once per action and per event.</summary>
public sealed class ContractTests : IAsyncLifetime
{
    private PaymentsHost _host = null!;

    public async ValueTask InitializeAsync() => _host = await PaymentsHost.StartAsync();

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Theory]
    [InlineData(PaymentsWorkflowNames.ApproveAction)]
    [InlineData(PaymentsWorkflowNames.RejectAction)]
    public Task AnActionMeetsTheCommandContract(string action) =>
        WorkflowCommandContract.VerifyAsync(new DecideHarness(_host, action), TestContext.Current.CancellationToken);

    [Fact]
    public Task TheApproversRouteMeetsItsContract() =>
        WorkflowApproversContract.VerifyAsync(new ApproversHarness(_host), TestContext.Current.CancellationToken);

    [Fact]
    public Task TheRequestedEventMeetsTheEventContract() =>
        WorkflowEventContract.VerifyAsync(new EventHarness(_host), TestContext.Current.CancellationToken);

    private static async Task<string> SnapshotOf(PaymentsHost host, string record)
    {
        var refund = await host.ReadAsync(int.Parse(record.Split(':')[2]));
        return $"{refund.State}/{refund.WorkflowRunId}/{refund.DecidedBy}";
    }

    private sealed class ApproversHarness(PaymentsHost host) : IWorkflowApproversHarness
    {
        public ModuleManifest Manifest => PaymentsModule.Declared;
        public string ActionKey => PaymentsWorkflowNames.ApproveAction;
        public int ActionVersion => 1;
        public string EngineId => PaymentsHost.Engine;

        public async Task<WorkflowApproversContractCase> ArrangeAsync(CancellationToken ct)
        {
            host.Reset();
            var (_, refund, run) = await host.StartedAsync();
            var (_, other, _) = await host.StartedAsync();
            return new(PaymentsWorkflowNames.Record(refund.Id), run, PaymentsHost.UnitScope, PaymentsWorkflowNames.Record(other.Id), "unit:other",
                [PaymentsHost.Requester]);
        }

        public async Task<WorkflowApproversReply> SendAsync(string callerId, WorkflowApproversRequest request, CancellationToken ct)
        {
            var answer = await host.ApproversAsync(request, callerId);
            return new((int)answer.StatusCode, answer.IsSuccessStatusCode
                ? await answer.Content.ReadFromJsonAsync<WorkflowApproversResponse>(ct)
                : null);
        }

        public Task<string> SnapshotAsync(string record, CancellationToken ct) => SnapshotOf(host, record);

        public Task RevokeEngineAsync(WorkflowApproversContractCase @case, CancellationToken ct)
        {
            host.Grants.Remove(PaymentsHost.Tenant, PaymentsHost.Engine, PaymentsWorkflowNames.Command);
            return Task.CompletedTask;
        }
    }

    private sealed class DecideHarness(PaymentsHost host, string action) : IWorkflowCommandHarness
    {
        public ModuleManifest Manifest => PaymentsModule.Declared;
        public string ActionKey => action;
        public int ActionVersion => 1;
        public string EngineId => PaymentsHost.Engine;

        public async Task<WorkflowContractCase> ArrangeAsync(CancellationToken ct)
        {
            host.Reset();
            var (payment, refund, run) = await host.StartedAsync();
            var (_, other, _) = await host.StartedAsync();
            return new(PaymentsHost.Decision(payment, refund, run), PaymentsWorkflowNames.Record(other.Id), "unit:other", "olga");
        }

        public async Task<WorkflowContractReply> SendAsync(string callerId, WorkflowCommandEnvelope command, CancellationToken ct)
        {
            var answer = await host.CommandAsync(command, callerId, action: action);
            return new((int)answer.StatusCode, answer.IsSuccessStatusCode
                ? await answer.Content.ReadFromJsonAsync<WorkflowCommandResponse>(ct)
                : null);
        }

        public Task<string> SnapshotAsync(string record, CancellationToken ct) => SnapshotOf(host, record);

        public Task RevokeDeciderAsync(WorkflowContractCase @case, CancellationToken ct)
        {
            host.Grants.Remove(PaymentsHost.Tenant, PaymentsHost.Approver, PaymentsPermissions.RefundApprove);
            return Task.CompletedTask;
        }

        public Task RevokeEngineAsync(WorkflowContractCase @case, CancellationToken ct)
        {
            host.Grants.Remove(PaymentsHost.Tenant, PaymentsHost.Engine, PaymentsWorkflowNames.Command);
            return Task.CompletedTask;
        }
    }

    private sealed class EventHarness(PaymentsHost host) : IWorkflowEventHarness
    {
        public ModuleManifest Manifest => PaymentsModule.Declared;
        public string EventKey => PaymentsWorkflowNames.Requested;
        public int EventVersion => 1;
        public string EngineId => PaymentsHost.Engine;

        public async Task<WorkflowEventContractCase> ArrangeAsync(CancellationToken ct)
        {
            host.Reset();
            var (_, refund) = await host.RequestedAsync();
            var (_, another) = await host.RequestedAsync();
            return new(await host.NoticeAsync(refund.Id, EventKey), null, PaymentsWorkflowNames.Record(another.Id), "unit:other");
        }

        public async Task<WorkflowEventReply> SendAsync(string callerId, WorkflowEventConfirmRequest request, CancellationToken ct)
        {
            // The route's id is the record's, also when the request names something the module does not have.
            var id = request.Record.Split(':')[2];
            var answer = await host.SendAsync(HttpMethod.Post, $"workflow/refunds/{id}/{EventKey}", callerId, request);
            return new((int)answer.StatusCode, answer.IsSuccessStatusCode
                ? await answer.Content.ReadFromJsonAsync<WorkflowEventConfirmation>(ct)
                : null);
        }

        public Task<string> SnapshotAsync(string record, CancellationToken ct) => SnapshotOf(host, record);

        public Task RevokeEngineAsync(WorkflowEventContractCase @case, CancellationToken ct)
        {
            host.Grants.Remove(PaymentsHost.Tenant, PaymentsHost.Engine, PaymentsWorkflowNames.Command);
            return Task.CompletedTask;
        }
    }
}
