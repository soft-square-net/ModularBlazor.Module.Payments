using soft.square.net.WebApi.Modules.Payments.UseCases;

namespace soft.square.net.WebApi.Modules.Payments.UnitTests.Core;

public class PaymentsOptionsTests
{
    [Fact]
    public void TheExpirySweepRunsEveryFiveMinutesUnlessTheSettingSaysOtherwise() =>
        new PaymentsOptions().SweepInterval.ShouldBe(TimeSpan.FromMinutes(5));

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public void ZeroOrLessTurnsTheScheduleOff(int minutes) =>
        new PaymentsOptions { SweepIntervalMinutes = minutes }.SweepInterval.ShouldBe(TimeSpan.Zero);
}
