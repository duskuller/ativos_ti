using System.Collections.Concurrent;

namespace NetMap.Agent;

/// <summary>Evita inundar o log com o mesmo aviso (ex.: servidor fora do ar a cada 5 s).</summary>
public sealed class LogThrottle(TimeProvider time, TimeSpan window)
{
    private readonly ConcurrentDictionary<string, DateTimeOffset> _last = new();

    public bool ShouldLog(string key)
    {
        var now = time.GetUtcNow();
        while (true)
        {
            if (!_last.TryGetValue(key, out var prev))
            {
                if (_last.TryAdd(key, now)) return true;
                continue;
            }
            if (now - prev < window) return false;
            if (_last.TryUpdate(key, now, prev)) return true;
        }
    }

    /// <summary>Esquece a chave (ex.: o servidor voltou) para que a próxima falha seja logada na hora.</summary>
    public bool Reset(string key) => _last.TryRemove(key, out _);
}
