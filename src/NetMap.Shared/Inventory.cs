namespace NetMap.Shared;

// Coletor de SO e atualizações pendentes (script em cada PC → POST /api/inventory/report, cabeçalho X-Collector-Key).
// Rota e chave próprias: não faz parte do protocolo do agente. Só acrescente campos opcionais (coletores antigos nos PCs).

/// <summary>O que o coletor envia de cada computador.</summary>
public sealed record InventoryReport(
    string Hostname,
    string? Domain = null,
    List<string>? Ips = null,
    OsInfo? Os = null,
    /// <summary>Atualizações do Windows Update ainda não instaladas (inclui drivers e, com Microsoft Update, Office).</summary>
    List<RawUpdate>? Updates = null,
    /// <summary>Programas com versão nova (winget). Null = winget indisponível na máquina.</summary>
    List<AppUpdate>? Apps = null,
    bool? RebootPending = null,
    /// <summary>Office "Clique para Executar" (Microsoft 365): versão e canal instalados. Ele se atualiza sozinho.</summary>
    string? OfficeVersion = null,
    string? OfficeChannel = null,
    DateTimeOffset? LastUpdateInstalledAt = null,
    string? CollectorVersion = null,
    /// <summary>Partes da coleta que falharam (ex.: "Windows Update: 0x8024402C").</summary>
    List<string>? Errors = null,
    /// <summary>Último usuário que usou o computador (coletor 1.1.0+).</summary>
    LogonInfo? LastLogon = null,
    /// <summary>Discos locais (coletor 1.2.0+).</summary>
    List<DiskInfo>? Disks = null,
    /// <summary>Antivírus, firewall e BitLocker (coletor 1.2.0+).</summary>
    SecurityInfo? Security = null,
    /// <summary>Ficha de hardware (coletor 1.2.0+).</summary>
    HardwareInfo? Hardware = null);

/// <summary>Disco local: letra (ex.: "C:"), rótulo, tamanho e espaço livre em GB.</summary>
public sealed record DiskInfo(string Drive, string? Label = null, double? SizeGb = null, double? FreeGb = null);

/// <summary>Proteção do PC. Null = não foi possível saber (não conta como problema).</summary>
public sealed record SecurityInfo(
    string? AntivirusName = null, bool? AntivirusEnabled = null, bool? RealTimeProtection = null,
    bool? SignaturesUpToDate = null, DateTimeOffset? SignaturesUpdatedAt = null,
    bool? FirewallEnabled = null, List<string>? FirewallOffProfiles = null,
    bool? BitLockerOn = null, string? BitLockerStatus = null);

public sealed record HardwareInfo(string? Manufacturer = null, string? Model = null, string? SerialNumber = null,
    double? MemoryGb = null, string? Cpu = null, DateTimeOffset? OsInstalledAt = null, string? BiosVersion = null);

/// <summary>User/At = perfil usado por último (Win32_UserProfile.LastUseTime); CurrentUser = logado no console agora.</summary>
public sealed record LogonInfo(string? User = null, DateTimeOffset? At = null, string? CurrentUser = null);

public sealed record OsInfo(string? Caption = null, string? Version = null, string? Build = null,
    string? DisplayVersion = null, string? Architecture = null, DateTimeOffset? LastBootAt = null);

/// <summary>Atualização como o Windows Update descreve (o servidor classifica com <see cref="InventoryRules.Classify"/>).</summary>
public sealed record RawUpdate(string Title, string? Kb = null, List<string>? Categories = null, string? Severity = null,
    bool IsDriver = false, double? SizeMb = null, DateTimeOffset? ReleasedAt = null);

public sealed record AppUpdate(string Name, string? Id = null, string? CurrentVersion = null, string? AvailableVersion = null);

/// <summary>Grupo em que a atualização aparece na tela.</summary>
public enum UpdateKind { Security, Critical, Office, Driver, Feature, Definition, Other }

/// <summary>Atualização já classificada (o que a tela mostra).</summary>
public sealed record PendingUpdate(string Title, string? Kb, UpdateKind Kind, bool IsSecurity, string? Severity,
    double? SizeMb, DateTimeOffset? ReleasedAt, string? Categories);

/// <summary>Resumo de um computador para a lista de Equipamentos.</summary>
public sealed record InventorySummary(string? Os, string? OsBuild, int Pending, int Security, int Apps, bool RebootPending,
    DateTimeOffset CollectedAt, bool Stale, bool HasErrors, bool AppsAvailable);

public static class InventoryRules
{
    /// <summary>Dados com mais de 3 dias aparecem como velhos (nunca "Em dia" enganoso).</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromDays(3);

    public static bool IsStale(DateTimeOffset collectedAt, DateTimeOffset now) => now - collectedAt > StaleAfter;

    /// <summary>Grupo da atualização a partir das categorias (em inglês) e da severidade do Windows Update.</summary>
    public static PendingUpdate Classify(RawUpdate u)
    {
        var cats = u.Categories ?? [];
        bool Has(string name) => cats.Any(c => c.Equals(name, StringComparison.OrdinalIgnoreCase));
        bool Mentions(string text) => cats.Any(c => c.Contains(text, StringComparison.OrdinalIgnoreCase))
            || u.Title.Contains(text, StringComparison.OrdinalIgnoreCase);

        var security = Has("Security Updates")
            || u.Severity is { } s && (s.Equals("Critical", StringComparison.OrdinalIgnoreCase) || s.Equals("Important", StringComparison.OrdinalIgnoreCase));
        var kind =
            u.IsDriver || Has("Drivers") ? UpdateKind.Driver
            : Has("Definition Updates") ? UpdateKind.Definition
            : Mentions("Office") || Mentions("Microsoft 365") ? UpdateKind.Office
            : security ? UpdateKind.Security
            : Has("Critical Updates") ? UpdateKind.Critical
            : Has("Upgrades") || Has("Feature Packs") ? UpdateKind.Feature
            : UpdateKind.Other;
        return new PendingUpdate(u.Title, u.Kb, kind, security && kind != UpdateKind.Definition, u.Severity,
            u.SizeMb, u.ReleasedAt, cats.Count == 0 ? null : string.Join(", ", cats));
    }

    /// <summary>
    /// Contagem do resumo: atualizações (sem as definições do antivírus, que o Windows instala sozinho várias vezes por dia)
    /// e programas desatualizados.
    /// </summary>
    public static (int Pending, int Security, int Apps) Count(IReadOnlyCollection<PendingUpdate> updates, IReadOnlyCollection<AppUpdate>? apps)
    {
        var real = updates.Where(u => u.Kind != UpdateKind.Definition).ToList();
        var appCount = apps?.Count ?? 0;
        return (real.Count + appCount, real.Count(u => u.IsSecurity), appCount);
    }

    /// <summary>"Windows 11 Pro 23H2" (sem o "Microsoft" do começo).</summary>
    public static string? OsLabel(OsInfo? os)
    {
        if (os?.Caption is not { Length: > 0 } caption) return null;
        var name = caption.StartsWith("Microsoft ", StringComparison.OrdinalIgnoreCase) ? caption[10..] : caption;
        name = name.Trim();
        return string.IsNullOrWhiteSpace(os.DisplayVersion) || name.Contains(os.DisplayVersion, StringComparison.OrdinalIgnoreCase)
            ? name : $"{name} {os.DisplayVersion.Trim()}";
    }

    /// <summary>Nome da máquina para comparar com o cadastro: maiúsculas, sem o domínio.</summary>
    public static string NormalizeHost(string? host)
    {
        var h = (host ?? "").Trim();
        var dot = h.IndexOf('.');
        if (dot > 0 && !System.Net.IPAddress.TryParse(h, out _)) h = h[..dot];
        return h.ToUpperInvariant();
    }
}
