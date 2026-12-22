using soft.square.net.WebApi.Modules.Payments.Core.PaymentAggregate;

namespace soft.square.net.WebApi.Modules.Payments.UnitTests.Core;

public sealed class UnitPathRulesTests
{
    private const string A = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", B = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    [Fact]
    public void ScopesAreTheUnitAndEveryAncestorRootFirst() =>
        UnitPathRules.Scopes($"/{A}/{B}").ShouldBe([$"unit:{A}", $"unit:{B}"]);

    [Fact]
    public void NoPathMeansNoScopesAndNothingStored()
    {
        UnitPathRules.Scopes(null).ShouldBeEmpty();
        UnitPathRules.Require(null).ShouldBeNull();
        UnitPathRules.Require("  ").ShouldBeNull();
    }

    [Fact]
    public void APathIsTrimmedAndKept() => UnitPathRules.Require($"  /{A}  ").ShouldBe($"/{A}");

    [Fact]
    public void ATooLongPathIsRefused() =>
        Should.Throw<DomainException>(() => UnitPathRules.Require(string.Concat(Enumerable.Repeat($"/{A}", 16))));
}
