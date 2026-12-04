using Microsoft.EntityFrameworkCore;
using NetMap.Server.Data;
using NetMap.Shared;

namespace NetMap.Server.Services;

/// <summary>Um "grupo" do painel: um tipo padrão (Impressoras...) ou um grupo criado pela empresa.</summary>
public sealed record GroupDef(string Key, string Label, string Icon, bool Custom);

/// <summary>O que a empresa escolheu monitorar (Configurações → O que monitorar).</summary>
public sealed class MonitoringScope
{
    private readonly HashSet<DeviceCategory> _disabled;
    private readonly Dictionary<Guid, DeviceGroup> _groups;
    private readonly Dictionary<DeviceCategory, string> _labels;

    public MonitoringScope(IEnumerable<string> disabledCategories, IEnumerable<DeviceGroup> groups,
        IEnumerable<CategoryLabel>? labels = null)
    {
        _labels = (labels ?? []).Where(l => !string.IsNullOrWhiteSpace(l.Label))
            .GroupBy(l => l.Category).ToDictionary(g => g.Key, g => g.First().Label);
        _disabled = disabledCategories.Select(c => Enum.TryParse<DeviceCategory>(c, out var v) ? v : (DeviceCategory?)null)
            .Where(c => c is not null).Select(c => c!.Value).ToHashSet();
        _groups = groups.ToDictionary(g => g.Id);
    }

    public static async Task<MonitoringScope> LoadAsync(AppDb db, Guid tenantId, CancellationToken ct = default)
    {
        var disabled = await db.Tenants.Where(t => t.Id == tenantId).Select(t => t.DisabledCategories).FirstOrDefaultAsync(ct) ?? [];
        var groups = await db.DeviceGroups.AsNoTracking().Where(g => g.TenantId == tenantId).ToListAsync(ct);
        var labels = await db.CategoryLabels.AsNoTracking().Where(l => l.TenantId == tenantId).ToListAsync(ct);
        return new MonitoringScope(disabled, groups, labels);
    }

    /// <summary>Nome do tipo para esta empresa (o renomeado, ou o padrão).</summary>
    public string Label(DeviceCategory c) => _labels.TryGetValue(c, out var l) ? l : CategoryInfo.Label(c);

    /// <summary>Só os tipos que a empresa renomeou (nome do enum → nome novo).</summary>
    public IReadOnlyDictionary<string, string> CustomLabels() => _labels.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value);

    public bool IsCategoryMonitored(DeviceCategory c) => !_disabled.Contains(c);

    /// <summary>O equipamento entra na verificação e no painel?</summary>
    public bool IsMonitored(Device d)
    {
        if (!d.Enabled) return false;
        if (d.GroupId is { } gid && _groups.TryGetValue(gid, out var g)) return g.Monitored;
        return IsCategoryMonitored(d.Category);
    }

    public string KeyOf(Device d) =>
        d.GroupId is { } gid && _groups.ContainsKey(gid) ? "g:" + gid : d.Category.ToString();

    /// <summary>Grupos monitorados, na ordem de exibição (tipos padrão primeiro, depois os da empresa).</summary>
    public IReadOnlyList<GroupDef> Definitions()
    {
        var list = CategoryInfo.DisplayOrder.Where(IsCategoryMonitored)
            .Select(c => new GroupDef(c.ToString(), Label(c), CategoryInfo.Icon(c), false)).ToList();
        list.AddRange(_groups.Values.Where(g => g.Monitored).OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(g => new GroupDef("g:" + g.Id, g.Name, g.Icon, true)));
        return list;
    }
}
