namespace soft.square.net.WebApi.Modules.Payments.UseCases;

public sealed class PaymentsOptions
{
    public int MaxPageSize { get; set; } = 100;

    /// <summary>
    /// Registers the in-process fake provider and its "simulate" endpoint. For development and tests only: it pays
    /// nothing, calls no network and uses no real key. Off by default.
    /// </summary>
    public bool FakeProviderEnabled { get; set; }
}
