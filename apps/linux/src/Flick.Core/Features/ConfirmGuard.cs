using System.Security.Cryptography;

namespace Flick;

/// <summary>
/// The double-Enter guard of <c>syscmd</c> and <c>ports</c>: a first request is answered with a token bound to what it would do and
/// valid for <see cref="WindowMs"/>; the second request must bring that token back in time. A token works once, whether or not it
/// matches, and only for the key it was issued for.
/// </summary>
/// <param name="clock">Monotonic milliseconds; a test passes its own.</param>
internal sealed class ConfirmGuard(Func<long> clock)
{
    /// <summary>How long the second Enter has.</summary>
    public const ulong WindowMs = 3000;

    private readonly Lock gate = new();
    private readonly Dictionary<string, (string Key, long Expiry)> pending = [];

    /// <summary>A guard on the real clock.</summary>
    public static ConfirmGuard OnRealClock() => new(() => Environment.TickCount64);

    /// <summary>Issues a token for <paramref name="key"/> and drops the expired ones.</summary>
    public Outcome Issue(string key)
    {
        var token = RandomNumberGenerator.GetHexString(32, lowercase: true);
        var now = clock();
        lock (gate)
        {
            foreach (var stale in pending.Where(entry => entry.Value.Expiry <= now).Select(entry => entry.Key).ToList())
            {
                pending.Remove(stale);
            }

            pending[token] = (key, now + (long)WindowMs);
        }

        return new Outcome.NeedsConfirm(token, WindowMs);
    }

    /// <summary>True when <paramref name="token"/> was issued for <paramref name="key"/> and has not expired. The token is spent either way.</summary>
    public bool Consume(string? token, string key)
    {
        if (token is null)
        {
            return false;
        }

        lock (gate)
        {
            return pending.Remove(token, out var hit) && hit.Key == key && hit.Expiry > clock();
        }
    }

    /// <summary>Forgets every token (the feature stopped).</summary>
    public void Clear()
    {
        lock (gate)
        {
            pending.Clear();
        }
    }
}
