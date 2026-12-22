namespace soft.square.net.WebApi.Modules.Payments.UseCases.Providers;

/// <summary>The adapters registered in the module's container, by key.</summary>
public sealed class PaymentProviders(IEnumerable<IPaymentProvider> all)
{
    private readonly Dictionary<string, IPaymentProvider> _byKey = all.ToDictionary(p => p.Key, StringComparer.Ordinal);

    public IPaymentProvider? Find(string key) => _byKey.GetValueOrDefault(key);

    public IReadOnlyCollection<string> Keys => _byKey.Keys;
}
