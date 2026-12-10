using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using NetMap.Server.Data;

namespace NetMap.Server.Services;

public static class Claims
{
    public const string Tenant = "tenant";
}

/// <summary>
/// Resolve a empresa da requisição: pelo usuário logado ou, para o agente, pela chave
/// (definida em <see cref="AgentKeyMiddleware"/>). Fora de requisição HTTP, pode ser
/// fixada manualmente com <see cref="Use"/> (serviços em segundo plano).
/// </summary>
public sealed class TenantContext(IHttpContextAccessor http) : ITenantContext
{
    private Guid? _override;

    public Guid? TenantId
    {
        get
        {
            if (_override is not null) return _override;
            var ctx = http.HttpContext;
            if (ctx is null) return null;
            if (ctx.Items.TryGetValue(Claims.Tenant, out var t) && t is Guid g) return g;
            var claim = ctx.User.FindFirstValue(Claims.Tenant);
            // Requisição sem login: um GUID vazio garante que nada vaze.
            return Guid.TryParse(claim, out var id) ? id : Guid.Empty;
        }
    }

    public void Use(Guid tenantId) => _override = tenantId;
}

public static class Keys
{
    public static string NewAgentKey() =>
        "nmk_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();

    /// <summary>Chave do coletor de SO/atualizações (vai em todos os PCs; só grava o inventário).</summary>
    /// <summary>Chave dos instaladores do acesso remoto nos PCs.</summary>
    public static string NewRemoteKey() =>
        "atr_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();

    public static string NewCollectorKey() =>
        "atc_" + Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();

    /// <summary>Token do link do modo TV (192 bits aleatórios).</summary>
    public static string NewTvToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();

    public static string Hash(string key) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))).ToLowerInvariant();
}
