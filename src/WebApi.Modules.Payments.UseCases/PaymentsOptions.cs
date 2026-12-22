namespace soft.square.net.WebApi.Modules.Payments.UseCases;

/// <summary>Module settings (section <c>Payments</c>; defaults in the manifest, changed on the Host Modules page).</summary>
public sealed class PaymentsOptions
{
    /// <summary>The largest page a list or search returns.</summary>
    public int MaxPageSize { get; set; } = 100;
}
