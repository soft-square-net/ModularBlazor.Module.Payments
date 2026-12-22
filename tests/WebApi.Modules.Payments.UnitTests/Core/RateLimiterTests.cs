using soft.square.net.WebApi.Modules.Payments.UseCases;

namespace soft.square.net.WebApi.Modules.Payments.UnitTests.Core;

public sealed class RateLimiterTests
{
    [Fact]
    public void ACallerIsAllowedItsShareThenRefusedUntilTheWindowEnds()
    {
        var clock = new TestClock();
        var limiter = new RateLimiter(3, TimeSpan.FromMinutes(1), clock);

        limiter.TryAcquire("a").ShouldBeTrue();
        limiter.TryAcquire("a").ShouldBeTrue();
        limiter.TryAcquire("a").ShouldBeTrue();
        limiter.TryAcquire("a").ShouldBeFalse();
        limiter.RetryAfterSeconds("a").ShouldBeInRange(1, 60);

        clock.Advance(TimeSpan.FromSeconds(61));
        limiter.TryAcquire("a").ShouldBeTrue();
    }

    [Fact]
    public void CallersAreCountedApart()
    {
        var limiter = new RateLimiter(1, TimeSpan.FromMinutes(1), new TestClock());
        limiter.TryAcquire("ip1|pay1").ShouldBeTrue();
        limiter.TryAcquire("ip1|pay1").ShouldBeFalse();
        limiter.TryAcquire("ip2|pay1").ShouldBeTrue();
        limiter.TryAcquire("ip1|pay2").ShouldBeTrue();
    }
}
