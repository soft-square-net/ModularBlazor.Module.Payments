namespace soft.square.net.WebApi.Modules.Payments.Core.PaymentAggregate;

/// <summary>
/// A happening the module announced to the workflow engine (a refund was requested), saved with the change that caused
/// it. The engine asks the confirm route about it and the module answers only for what it raised.
/// </summary>
public sealed class WorkflowOccurrence : AggregateRoot<long>, ITenantOwned
{
    private WorkflowOccurrence() { }

    public string TenantId { get; set; } = "";
    /// <summary>The id the engine echoes back (32 hex characters).</summary>
    public string PublicId { get; private set; } = "";
    public int RefundId { get; private set; }
    public string Event { get; private set; } = "";
    /// <summary>For a start: the run it was given, the same ever after. Of two confirmations at once, one stores it and the other finds the row changed.</summary>
    public string? RunId { get; set; }

    public static WorkflowOccurrence Raise(int refundId, string happening) =>
        new() { PublicId = Guid.NewGuid().ToString("N"), RefundId = refundId, Event = happening };
}

/// <summary>A workflow command carried out, saved with its change, so sending it again gets the same answer.</summary>
public sealed class WorkflowCommandRecord : AggregateRoot<long>, ITenantOwned
{
    private WorkflowCommandRecord() { }

    public string TenantId { get; set; } = "";
    public string CommandId { get; private set; } = "";
    public string RequestHash { get; private set; } = "";
    /// <summary>The <c>WorkflowCommandResponse</c> as JSON.</summary>
    public string Response { get; private set; } = "";
    public DateTimeOffset AppliedAt { get; private set; }

    public static WorkflowCommandRecord Applied(string commandId, string requestHash, string response, DateTimeOffset now) =>
        new() { CommandId = commandId, RequestHash = requestHash, Response = response, AppliedAt = now };
}
