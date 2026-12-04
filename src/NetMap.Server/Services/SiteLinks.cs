using Microsoft.EntityFrameworkCore;
using NetMap.Server.Data;
using NetMap.Shared;

namespace NetMap.Server.Services;

/// <summary>
/// Links (portas de entrada) das filiais, a partir dos equipamentos marcados com <see cref="Device.IsLink"/>.
/// Montado uma vez por consulta (<see cref="LoadAsync"/>); os demais métodos não acessam o banco.
/// </summary>
public sealed class SiteLinks
{
    private readonly Dictionary<Guid, List<Device>> _all;
    private readonly Dictionary<Guid, List<Device>> _monitored;
    private readonly Dictionary<Guid, Device> _byId;

    /// <param name="links">Equipamentos com IsLink (ordem livre).</param>
    /// <param name="isMonitored">Se o link entra na verificação (escopo "O que monitorar" + ativado).</param>
    public SiteLinks(IEnumerable<Device> links, Func<Device, bool> isMonitored)
    {
        // Ordem estável: principais primeiro, depois por nome.
        var list = links.Where(d => d.IsLink)
            .OrderBy(d => d.LinkRole == LinkRole.Primary ? 0 : 1)
            .ThenBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(d => d.Id)
            .ToList();
        _byId = list.ToDictionary(d => d.Id);
        _all = list.GroupBy(d => d.SiteId).ToDictionary(g => g.Key, g => g.ToList());
        _monitored = list.Where(isMonitored).GroupBy(d => d.SiteId).ToDictionary(g => g.Key, g => g.ToList());
    }

    /// <summary>Carrega os links da empresa (de todas as filiais, ou só das indicadas), com a operadora.</summary>
    public static async Task<SiteLinks> LoadAsync(AppDb db, Guid tenantId, IEnumerable<Guid>? siteIds, MonitoringScope scope,
        CancellationToken ct = default)
    {
        var q = db.Devices.AsNoTracking().Include(d => d.LinkProvider).Where(d => d.TenantId == tenantId && d.IsLink);
        if (siteIds is not null)
        {
            var ids = siteIds.ToList();
            q = q.Where(d => ids.Contains(d.SiteId));
        }
        return new SiteLinks(await q.ToListAsync(ct), scope.IsMonitored);
    }

    /// <summary>Links MONITORADOS da filial (principais primeiro, por nome).</summary>
    public IReadOnlyList<Device> LinksOf(Guid siteId) => _monitored.TryGetValue(siteId, out var l) ? l : [];

    /// <summary>Todos os links da filial, inclusive desativados/fora do escopo (cadastro e relatórios).</summary>
    public IReadOnlyList<Device> AllLinksOf(Guid siteId) => _all.TryGetValue(siteId, out var l) ? l : [];

    /// <summary>O equipamento é um link (monitorado ou não)?</summary>
    public bool IsLink(Guid deviceId) => _byId.ContainsKey(deviceId);

    /// <summary>
    /// Status combinado dos links monitorados da filial (<see cref="SiteRules.CombinedLink"/>); null = sem link
    /// monitorado. <paramref name="statusOf"/> devolve o status atual do equipamento (null = desconhecido).
    /// </summary>
    public DeviceStatus? Combined(Guid siteId, Func<Guid, DeviceStatus?> statusOf) =>
        SiteRules.CombinedLink(LinksOf(siteId).Select(d => statusOf(d.Id) ?? DeviceStatus.Unknown).ToList());

    /// <summary>
    /// Link principal da filial: o primeiro Principal por nome; senão o primeiro link. Considera todos os links
    /// (como o antigo GatewayDeviceId). Usado no <c>SiteDto.gatewayDeviceId</c> de compatibilidade.
    /// </summary>
    public Guid? PrimaryLinkId(Guid siteId) => AllLinksOf(siteId).FirstOrDefault()?.Id;

    /// <summary>Nome da operadora cadastrada do link (null se não tiver).</summary>
    public string? ProviderName(Guid deviceId) => _byId.GetValueOrDefault(deviceId)?.LinkProvider?.Name;
}
