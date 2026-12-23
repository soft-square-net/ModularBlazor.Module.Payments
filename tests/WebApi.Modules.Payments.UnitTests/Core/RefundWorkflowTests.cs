using soft.square.net.WebApi.Modules.Payments.UseCases;

namespace soft.square.net.WebApi.Modules.Payments.UnitTests.Core;

public sealed class RefundWorkflowTests
{
    private const string A = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", B = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    [Fact]
    public void ApproversAreAskedInTheNearestUnitFirst() =>
        PaymentsWorkflowNames.NearestFirst($"/{A}/{B}").ShouldBe([$"unit:{B}", $"unit:{A}"]);

    [Fact]
    public void WithoutAUnitThereAreNoLevelsAndSoNoWorkflow() => PaymentsWorkflowNames.NearestFirst(null).ShouldBeEmpty();

    [Fact]
    public void TheRecordIsTheRefundsIdInThisModule() => PaymentsWorkflowNames.Record(42).ShouldBe("payments:refund:42");

    [Fact]
    public void TheCommandPermissionIsDeclaredAndBlockedWhileActing() =>
        PaymentsPermissions.All.ShouldContain(p => p.Name == "payments.workflow.command" && p.BlockedWhileActing);
}
