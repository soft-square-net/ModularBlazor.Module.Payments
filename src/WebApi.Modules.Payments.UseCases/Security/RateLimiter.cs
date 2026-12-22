using System.Collections.Concurrent;

namespace soft.square.net.WebApi.Modules.Payments.UseCases;

/// <summary>
/// A fixed-window counter per key (a caller's address and the thing it calls). It protects the module's public routes from
/// being hammered: a provider's webhook, a payer starting or confirming a payment. The count is kept in this instance's memory:
/// with several instances each allows its own share (a gateway limit is the second line). The address is the connection's own;
/// behind a proxy the host must set the forwarded address first, because a header sent by the caller is never trusted here.
/// </summary>
public sealed class RateLimiter(int limit, TimeSpan window, TimeProvider? clock = null)
{
    private readonly ConcurrentDictionary<string, (DateTimeOffset Start, int Count)> _windows = new();
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private DateTimeOffset _swept;

    /// <summary>True when the call is allowed (and counted); false once the key used its share in the current window.</summary>
    public bool TryAcquire(string key)
    {
        var now = _clock.GetUtcNow();
        Sweep(now);
        var entry = _windows.AddOrUpdate(key, _ => (now, 1),
            (_, old) => now - old.Start >= window ? (now, 1) : (old.Start, old.Count + 1));
        return entry.Count <= limit;
    }

    /// <summary>Seconds until the window of a key ends (for the Retry-After header).</summary>
    public int RetryAfterSeconds(string key) =>
        _windows.TryGetValue(key, out var e) ? Math.Max(1, (int)Math.Ceiling((e.Start + window - _clock.GetUtcNow()).TotalSeconds)) : 1;

    // Forget finished windows now and then, so the table does not grow with every address ever seen.
    private void Sweep(DateTimeOffset now)
    {
        if (now - _swept < window) return;
        _swept = now;
        foreach (var (key, value) in _windows)
            if (now - value.Start >= window) _windows.TryRemove(key, out _);
    }
}
