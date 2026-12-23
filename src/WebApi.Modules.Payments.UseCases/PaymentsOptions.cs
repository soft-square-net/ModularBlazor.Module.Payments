namespace soft.square.net.WebApi.Modules.Payments.UseCases;

public sealed class PaymentsOptions
{
    public int MaxPageSize { get; set; } = 100;

    /// <summary>
    /// Registers the in-process fake provider and its "simulate" endpoint. For development and tests only: it pays
    /// nothing, calls no network and uses no real key. Off by default.
    /// </summary>
    public bool FakeProviderEnabled { get; set; }

    /// <summary>
    /// How often the module closes the payments that ran out of time, for every active tenant (the same sweep the staff
    /// "sweep" route runs). 0 turns the schedule off; the route still works. A minute after the module loads, then every interval.
    /// </summary>
    public int SweepIntervalMinutes { get; set; } = 5;

    public TimeSpan SweepInterval => TimeSpan.FromMinutes(Math.Max(0, SweepIntervalMinutes));
}
