using System.Security.Cryptography;
using NetMap.Server.Data;

namespace NetMap.Server.Services;

/// <summary>
/// Chave única dos computadores (Configurações → Computadores): uma GPO só instala o coletor e o acesso remoto.
/// Ela é gravada como chave do coletor E do acesso remoto (mesmo hash nos dois campos), então os endpoints
/// /api/inventory/report e /api/remote/* aceitam sem mudar nada. As chaves antigas separadas (atc_/atr_) deixam de valer.
/// </summary>
public static class PcKeys
{
    public const string Prefix = "atp_";

    public static string Issue(Tenant t, DateTimeOffset now)
    {
        var key = Prefix + Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        var hash = Keys.Hash(key);
        t.CollectorKeyHash = hash; t.CollectorKeyPrefix = key[..8]; t.CollectorKeyCreatedAt = now;
        t.RemoteKeyHash = hash; t.RemoteKeyPrefix = key[..8]; t.RemoteKeyCreatedAt = now;
        return key;
    }

    public static bool IsUnified(string? prefix) => prefix?.StartsWith(Prefix, StringComparison.Ordinal) == true;
}
