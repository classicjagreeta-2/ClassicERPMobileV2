namespace Mobile.Common;

// Phone ID helpers and the phone secret hash (no table access; MOBILE_AUDIT was removed 09-Dec-2026).
// (09-Dec-2026: the older app's activation codes and MOBILE_DEVICE / MOBILE_ACTIVATION code were removed; phones are rows of MOBILE_CONTROL.)
public static class DeviceRepository
{
    // "E10F 575B-..." and "e10f575b..." are the same phone
    public static string DeviceKey(string id) => new string(id.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();

    public static string NewSecret() => Hashing.NewApiKey();
    public static string SecretHash(string secret) => Hashing.HashApiKey(secret);

}

// Counts failures per key (device + address) in memory: 5 failures lock that key for 15 minutes. Keyed by device / address, never by the shared
// app login, so one noisy phone cannot lock out the others.
public class FailGate
{
    readonly System.Collections.Concurrent.ConcurrentDictionary<string, (int Fails, DateTime Until)> _m = new();
    readonly int _max; readonly TimeSpan _lock;
    public FailGate(int max = 5, int lockMinutes = 15) { _max = max; _lock = TimeSpan.FromMinutes(lockMinutes); }
    public bool IsLocked(string key) => _m.TryGetValue(key, out var v) && v.Until > DateTime.UtcNow;
    public void Fail(string key) => _m.AddOrUpdate(key, _ => (1, DateTime.MinValue), (_, v) =>
    {
        var n = (v.Until != DateTime.MinValue && v.Until <= DateTime.UtcNow) ? 1 : v.Fails + 1;   // an old lock has run out: count again
        return (n, n >= _max ? DateTime.UtcNow + _lock : DateTime.MinValue);
    });
    public void Clear(string key) => _m.TryRemove(key, out _);
}
