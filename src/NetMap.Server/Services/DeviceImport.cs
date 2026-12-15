using Microsoft.EntityFrameworkCore;
using NetMap.Server.Data;
using NetMap.Shared;

namespace NetMap.Server.Services;

/// <summary>Resultado de uma linha na pré-visualização: o que vai acontecer com ela.</summary>
public enum ImportRowStatus { New, NewSite, Duplicate, Error }

public sealed record ImportPreviewRow(int Line, string Site, string Name, string Ip, DeviceCategory? Category, string? Sector,
    bool Critical, bool Snmp, bool MonitorResources, ImportRowStatus Status, string? Message);

public sealed record ImportPreview(List<ImportPreviewRow> Rows, int ToCreate, int NewSites, int Duplicates, int Errors);

public sealed record ImportResult(int DevicesCreated, int SitesCreated, int Skipped);

/// <summary>
/// Importação de equipamentos por planilha (Equipamentos → Importar planilha). Mesmo arquivo nas duas etapas:
/// <see cref="PreviewAsync"/> mostra o que vai acontecer; <see cref="ImportAsync"/> cria só as linhas sem erro.
/// Ignora equipamento com o mesmo IP na mesma filial (já cadastrado ou repetido na planilha).
/// Tudo escopado pelo <c>tenantId</c> passado (não depende do filtro global).
/// </summary>
public static class DeviceImport
{
    public static async Task<Dictionary<DeviceCategory, string>> CustomLabelsAsync(AppDb db, Guid tenantId) =>
        await db.CategoryLabels.AsNoTracking().Where(l => l.TenantId == tenantId)
            .ToDictionaryAsync(l => l.Category, l => l.Label);

    public static async Task<(ImportPreview? Preview, string? Error)> PreviewAsync(AppDb db, Guid tenantId,
        IReadOnlyList<IReadOnlyList<string>> table, bool createSites)
    {
        var (rows, error) = DeviceImportRules.Parse(table, await CustomLabelsAsync(db, tenantId));
        if (error is not null) return (null, error);
        var plan = await PlanAsync(db, tenantId, rows, createSites);
        var preview = plan.Select(p => new ImportPreviewRow(p.Row.Line, p.Row.Site, p.Row.Name, p.Row.Ip, p.Row.Category,
            p.Row.Sector, p.Row.Critical, p.Row.Snmp, p.Row.MonitorResources, p.Status, p.Message)).ToList();
        return (new ImportPreview(preview,
            preview.Count(r => r.Status is ImportRowStatus.New or ImportRowStatus.NewSite),
            plan.Where(p => p.Status == ImportRowStatus.NewSite).Select(p => DeviceImportRules.Normalize(p.Row.Site)).Distinct().Count(),
            preview.Count(r => r.Status == ImportRowStatus.Duplicate),
            preview.Count(r => r.Status == ImportRowStatus.Error)), null);
    }

    public static async Task<(ImportResult? Result, string? Error)> ImportAsync(AppDb db, Guid tenantId,
        IReadOnlyList<IReadOnlyList<string>> table, bool createSites)
    {
        var (rows, error) = DeviceImportRules.Parse(table, await CustomLabelsAsync(db, tenantId));
        if (error is not null) return (null, error);
        var plan = await PlanAsync(db, tenantId, rows, createSites);

        var sites = await db.Sites.Where(s => s.TenantId == tenantId).ToListAsync();
        var byName = sites.GroupBy(s => DeviceImportRules.Normalize(s.Name)).ToDictionary(g => g.Key, g => g.First());
        var now = DateTimeOffset.UtcNow;
        int devices = 0, newSites = 0;
        foreach (var p in plan.Where(p => p.Status is ImportRowStatus.New or ImportRowStatus.NewSite))
        {
            var r = p.Row;
            var key = DeviceImportRules.Normalize(r.Site);
            if (!byName.TryGetValue(key, out var site))
            {
                site = new Site { TenantId = tenantId, Name = r.Site };
                db.Sites.Add(site);
                byName[key] = site;
                newSites++;
            }
            var cat = r.Category!.Value;
            db.Devices.Add(new Device
            {
                TenantId = tenantId, SiteId = site.Id, Name = r.Name, Ip = r.Ip, Category = cat, Sector = r.Sector,
                Method = CheckMethod.Auto, TcpPort = r.TcpPort ?? CategoryInfo.DefaultTcpPort(cat), IsCritical = r.Critical,
                SnmpEnabled = r.Snmp, SnmpCommunity = r.SnmpCommunity, SnmpVersion = 2,
                MonitorResources = r.MonitorResources && r.Snmp,
                IsLink = cat == DeviceCategory.Link, LinkRole = LinkRole.Primary,
                LinkSince = cat == DeviceCategory.Link ? now : null,
                MayBeOff = cat != DeviceCategory.Link && r.MayBeOff,
            });
            devices++;
        }
        await db.SaveChangesAsync();
        return (new ImportResult(devices, newSites, plan.Count - devices), null);
    }

    private sealed record Planned(DeviceImportRow Row, ImportRowStatus Status, string? Message);

    private static async Task<List<Planned>> PlanAsync(AppDb db, Guid tenantId, List<DeviceImportRow> rows, bool createSites)
    {
        var sites = await db.Sites.AsNoTracking().Where(s => s.TenantId == tenantId).Select(s => new { s.Id, s.Name }).ToListAsync();
        var siteIds = sites.GroupBy(s => DeviceImportRules.Normalize(s.Name)).ToDictionary(g => g.Key, g => g.First().Id);
        var existing = (await db.Devices.AsNoTracking().Where(d => d.TenantId == tenantId)
                .Select(d => new { d.SiteId, d.Ip }).ToListAsync())
            .Select(d => (d.SiteId.ToString(), d.Ip.Trim().ToLowerInvariant())).ToHashSet();
        var seen = new HashSet<(string, string)>();

        var result = new List<Planned>(rows.Count);
        foreach (var r in rows)
        {
            if (r.Errors.Count > 0) { result.Add(new(r, ImportRowStatus.Error, string.Join(" ", r.Errors))); continue; }
            var siteKey = DeviceImportRules.Normalize(r.Site);
            var known = siteIds.TryGetValue(siteKey, out var siteId);
            if (!known && !createSites)
            {
                result.Add(new(r, ImportRowStatus.Error, $"Filial \"{r.Site}\" não cadastrada (marque \"Criar filiais que não existem\")."));
                continue;
            }
            var ipKey = r.Ip.Trim().ToLowerInvariant();
            var dupKey = (known ? siteId.ToString() : "new:" + siteKey, ipKey);
            if (known && existing.Contains(dupKey))
                result.Add(new(r, ImportRowStatus.Duplicate, "Já cadastrado nesta filial (mesmo IP): será ignorado."));
            else if (!seen.Add(dupKey))
                result.Add(new(r, ImportRowStatus.Duplicate, "Repetido na planilha (mesmo IP e filial): será ignorado."));
            else
                result.Add(new(r, known ? ImportRowStatus.New : ImportRowStatus.NewSite, known ? null : $"Filial nova: \"{r.Site}\"."));
        }
        return result;
    }
}
