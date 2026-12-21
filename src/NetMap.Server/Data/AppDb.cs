using NetMap.Shared;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace NetMap.Server.Data;

/// <summary>Empresa da requisição atual (vem do login ou da chave do agente).</summary>
public interface ITenantContext
{
    Guid? TenantId { get; }
}

public class AppDb(DbContextOptions<AppDb> options, ITenantContext tenant) : DbContext(options), IDataProtectionKeyContext
{
    /// <summary>Chaves que protegem os cookies de login (guardadas no banco para sobreviver a reinícios).</summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    // Lido pelos filtros globais a cada consulta. Null = sem filtro (serviços internos).
    private Guid? CurrentTenant => tenant.TenantId;

    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<User> Users => Set<User>();
    public DbSet<Site> Sites => Set<Site>();
    public DbSet<Device> Devices => Set<Device>();
    public DbSet<DeviceState> DeviceStates => Set<DeviceState>();
    public DbSet<Outage> Outages => Set<Outage>();
    public DbSet<Agent> Agents => Set<Agent>();
    public DbSet<NotificationChannel> Channels => Set<NotificationChannel>();
    public DbSet<DeviceGroup> DeviceGroups => Set<DeviceGroup>();
    public DbSet<DirectorySettings> DirectorySettings => Set<DirectorySettings>();
    public DbSet<ScanJob> ScanJobs => Set<ScanJob>();
    public DbSet<DeviceService> DeviceServices => Set<DeviceService>();
    public DbSet<SlaSettings> SlaSettings => Set<SlaSettings>();
    public DbSet<SlaIncident> SlaIncidents => Set<SlaIncident>();
    public DbSet<MonitoringGap> MonitoringGaps => Set<MonitoringGap>();
    public DbSet<CategoryLabel> CategoryLabels => Set<CategoryLabel>();
    public DbSet<LinkProvider> LinkProviders => Set<LinkProvider>();
    public DbSet<FirmwareBaseline> FirmwareBaselines => Set<FirmwareBaseline>();
    public DbSet<MachineInventory> MachineInventories => Set<MachineInventory>();
    public DbSet<RemoteSettings> RemoteSettings => Set<RemoteSettings>();
    public DbSet<RemoteNode> RemoteNodes => Set<RemoteNode>();
    public DbSet<RemoteSession> RemoteSessions => Set<RemoteSession>();
    public DbSet<MaintenanceWindow> MaintenanceWindows => Set<MaintenanceWindow>();
    public DbSet<SoftwareLicense> SoftwareLicenses => Set<SoftwareLicense>();
    public DbSet<LinkTrafficSample> LinkTrafficSamples => Set<LinkTrafficSample>();
    public DbSet<FloorPlan> FloorPlans => Set<FloorPlan>();
    public DbSet<WifiSettings> WifiSettings => Set<WifiSettings>();
    public DbSet<WifiClientSample> WifiClientSamples => Set<WifiClientSample>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<User>().HasIndex(u => u.Email).IsUnique();
        b.Entity<Site>().HasIndex(s => s.TenantId);
        b.Entity<Device>().HasIndex(d => new { d.TenantId, d.SiteId });
        b.Entity<Device>().HasOne(d => d.Site).WithMany(s => s.Devices).HasForeignKey(d => d.SiteId)
            .OnDelete(DeleteBehavior.Cascade);
        b.Entity<DeviceState>().HasKey(s => s.DeviceId);
        b.Entity<Device>().HasOne(d => d.State).WithOne().HasForeignKey<DeviceState>(s => s.DeviceId)
            .OnDelete(DeleteBehavior.Cascade);
        b.Entity<Outage>().HasIndex(o => new { o.TenantId, o.StartedAt });
        b.Entity<Outage>().HasIndex(o => new { o.DeviceId, o.EndedAt });
        b.Entity<Agent>().HasIndex(a => a.KeyHash).IsUnique();

        // Isolamento entre empresas.
        b.Entity<User>().HasQueryFilter(e => CurrentTenant == null || e.TenantId == CurrentTenant);
        b.Entity<Site>().HasQueryFilter(e => CurrentTenant == null || e.TenantId == CurrentTenant);
        b.Entity<Device>().HasQueryFilter(e => CurrentTenant == null || e.TenantId == CurrentTenant);
        b.Entity<DeviceState>().HasQueryFilter(e => CurrentTenant == null || e.TenantId == CurrentTenant);
        b.Entity<Outage>().HasQueryFilter(e => CurrentTenant == null || e.TenantId == CurrentTenant);
        b.Entity<Agent>().HasQueryFilter(e => CurrentTenant == null || e.TenantId == CurrentTenant);
        b.Entity<NotificationChannel>().HasQueryFilter(e => CurrentTenant == null || e.TenantId == CurrentTenant);
        b.Entity<DeviceGroup>().HasQueryFilter(e => CurrentTenant == null || e.TenantId == CurrentTenant);
        b.Entity<DeviceGroup>().HasIndex(g => g.TenantId);
        b.Entity<CategoryLabel>().HasKey(x => new { x.TenantId, x.Category });
        b.Entity<CategoryLabel>().Property(x => x.Category).HasConversion<string>().HasMaxLength(40);
        b.Entity<CategoryLabel>().Property(x => x.Label).HasMaxLength(40);
        b.Entity<CategoryLabel>().HasQueryFilter(e => CurrentTenant == null || e.TenantId == CurrentTenant);
        b.Entity<DirectorySettings>().HasQueryFilter(e => CurrentTenant == null || e.TenantId == CurrentTenant);
        b.Entity<DirectorySettings>().HasIndex(d => d.TenantId).IsUnique();
        b.Entity<ScanJob>().HasQueryFilter(e => CurrentTenant == null || e.TenantId == CurrentTenant);
        b.Entity<ScanJob>().HasIndex(j => new { j.TenantId, j.Status });
        b.Entity<DeviceService>().HasQueryFilter(e => CurrentTenant == null || e.TenantId == CurrentTenant);
        b.Entity<DeviceService>().HasIndex(x => x.DeviceId);
        b.Entity<Device>().HasMany(d => d.Services).WithOne().HasForeignKey(x => x.DeviceId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<SlaSettings>().HasKey(x => x.TenantId);
        b.Entity<SlaSettings>().HasQueryFilter(e => CurrentTenant == null || e.TenantId == CurrentTenant);
        b.Entity<SlaIncident>().HasQueryFilter(e => CurrentTenant == null || e.TenantId == CurrentTenant);
        b.Entity<SlaIncident>().HasIndex(x => new { x.TenantId, x.DeviceId, x.State });
        b.Entity<SlaIncident>().HasIndex(x => new { x.TenantId, x.StartedAt });
        b.Entity<SlaIncident>().Property(x => x.DeviceName).HasMaxLength(200);
        b.Entity<SlaIncident>().Property(x => x.Calendar).HasMaxLength(100);
        b.Entity<MonitoringGap>().HasQueryFilter(e => CurrentTenant == null || e.TenantId == CurrentTenant);
        b.Entity<MonitoringGap>().HasIndex(x => new { x.TenantId, x.StartedAt });
        b.Entity<Site>().Property(s => s.LinkProvider).HasMaxLength(60);
        // Operadoras e links da filial.
        b.Entity<FirmwareBaseline>().HasQueryFilter(e => CurrentTenant == null || e.TenantId == CurrentTenant);
        b.Entity<FirmwareBaseline>().HasIndex(x => new { x.TenantId, x.Match }).IsUnique();
        b.Entity<FirmwareBaseline>().Property(x => x.Match).HasMaxLength(120);
        b.Entity<FirmwareBaseline>().Property(x => x.Recommended).HasMaxLength(120);
        b.Entity<FirmwareBaseline>().Property(x => x.Notes).HasMaxLength(500);
        b.Entity<DeviceState>().Property(x => x.SysDescription).HasMaxLength(300);
        b.Entity<DeviceState>().Property(x => x.SysModel).HasMaxLength(120);
        b.Entity<DeviceState>().Property(x => x.Firmware).HasMaxLength(120);
        b.Entity<LinkProvider>().HasQueryFilter(e => CurrentTenant == null || e.TenantId == CurrentTenant);
        b.Entity<LinkProvider>().HasIndex(x => new { x.TenantId, x.Name }).IsUnique();
        b.Entity<LinkProvider>().Property(x => x.Name).HasMaxLength(60);
        b.Entity<LinkProvider>().Property(x => x.SupportPhone).HasMaxLength(40);
        b.Entity<LinkProvider>().Property(x => x.SupportEmail).HasMaxLength(200);
        b.Entity<LinkProvider>().Property(x => x.ContractNumber).HasMaxLength(60);
        b.Entity<LinkProvider>().Property(x => x.Notes).HasMaxLength(1000);
        b.Entity<Device>().HasOne(d => d.LinkProvider).WithMany().HasForeignKey(d => d.LinkProviderId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<Device>().Property(d => d.CircuitId).HasMaxLength(60);
        b.Entity<SlaIncident>().Property(x => x.CircuitId).HasMaxLength(60);
        b.Entity<Device>().HasOne(d => d.Group).WithMany().HasForeignKey(d => d.GroupId).OnDelete(DeleteBehavior.SetNull);
        // Coletor de SO/atualizações.
        b.Entity<MachineInventory>().HasQueryFilter(e => CurrentTenant == null || e.TenantId == CurrentTenant);
        b.Entity<MachineInventory>().HasIndex(x => new { x.TenantId, x.Hostname }).IsUnique();
        b.Entity<MachineInventory>().HasOne<Device>().WithMany().HasForeignKey(x => x.DeviceId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<MachineInventory>().Property(x => x.Hostname).HasMaxLength(64);
        b.Entity<MachineInventory>().Property(x => x.Domain).HasMaxLength(128);
        b.Entity<MachineInventory>().Property(x => x.OsLabel).HasMaxLength(120);
        b.Entity<MachineInventory>().Property(x => x.OsBuild).HasMaxLength(40);
        b.Entity<MachineInventory>().Property(x => x.CollectorVersion).HasMaxLength(20);
        b.Entity<MachineInventory>().Property(x => x.DataJson).HasColumnType("jsonb");
        b.Entity<Tenant>().HasIndex(t => t.CollectorKeyHash).IsUnique();
        b.Entity<Tenant>().HasIndex(t => t.RemoteKeyHash).IsUnique();
        b.Entity<Tenant>().Property(t => t.MeshGroupId).HasMaxLength(100);
        b.Entity<RemoteSettings>().HasQueryFilter(e => CurrentTenant == null || e.TenantId == CurrentTenant);
        b.Entity<RemoteSettings>().HasIndex(x => x.TenantId).IsUnique();
        b.Entity<RemoteNode>().HasQueryFilter(e => CurrentTenant == null || e.TenantId == CurrentTenant);
        b.Entity<RemoteNode>().HasIndex(x => new { x.TenantId, x.MeshNodeId }).IsUnique();
        b.Entity<RemoteNode>().HasIndex(x => x.DeviceId);
        b.Entity<RemoteNode>().HasOne<Device>().WithMany().HasForeignKey(x => x.DeviceId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<RemoteNode>().Property(x => x.MeshNodeId).HasMaxLength(100);
        b.Entity<RemoteNode>().Property(x => x.Hostname).HasMaxLength(64);
        b.Entity<RemoteNode>().Property(x => x.LoggedUser).HasMaxLength(120);
        b.Entity<RemoteNode>().Property(x => x.LastLoggedUser).HasMaxLength(120);
        b.Entity<RemoteSession>().HasQueryFilter(e => CurrentTenant == null || e.TenantId == CurrentTenant);
        b.Entity<RemoteSession>().HasIndex(x => new { x.TenantId, x.StartedAt });
        b.Entity<RemoteSession>().HasOne<Device>().WithMany().HasForeignKey(x => x.DeviceId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<RemoteSession>().Property(x => x.DeviceName).HasMaxLength(120);
        b.Entity<RemoteSession>().Property(x => x.MeshNodeId).HasMaxLength(100);
        b.Entity<RemoteSession>().Property(x => x.UserName).HasMaxLength(120);
        b.Entity<RemoteSession>().Property(x => x.PcUser).HasMaxLength(120);
        b.Entity<RemoteSession>().Property(x => x.Result).HasConversion<string>().HasMaxLength(20);
        // Janela de manutenção, garantia e licenças.
        b.Entity<MaintenanceWindow>().HasQueryFilter(e => CurrentTenant == null || e.TenantId == CurrentTenant);
        b.Entity<MaintenanceWindow>().HasIndex(x => new { x.TenantId, x.EndsAt });
        b.Entity<MaintenanceWindow>().HasOne<Site>().WithMany().HasForeignKey(x => x.SiteId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<MaintenanceWindow>().HasOne<Device>().WithMany().HasForeignKey(x => x.DeviceId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<MaintenanceWindow>().Property(x => x.Reason).HasMaxLength(200);
        b.Entity<MaintenanceWindow>().Property(x => x.CreatedBy).HasMaxLength(120);
        b.Entity<SoftwareLicense>().HasQueryFilter(e => CurrentTenant == null || e.TenantId == CurrentTenant);
        b.Entity<SoftwareLicense>().HasIndex(x => new { x.TenantId, x.ExpiresAt });
        b.Entity<SoftwareLicense>().Property(x => x.Name).HasMaxLength(120);
        b.Entity<SoftwareLicense>().Property(x => x.Vendor).HasMaxLength(80);
        b.Entity<SoftwareLicense>().Property(x => x.Notes).HasMaxLength(500);
        b.Entity<Device>().Property(d => d.SerialNumber).HasMaxLength(60);
        b.Entity<Device>().Property(d => d.TrafficInterface).HasMaxLength(TrafficRules.MaxInterfaceLength);
        b.Entity<LinkTrafficSample>().HasQueryFilter(e => CurrentTenant == null || e.TenantId == CurrentTenant);
        b.Entity<LinkTrafficSample>().HasIndex(x => new { x.DeviceId, x.BucketStart }).IsUnique();
        b.Entity<LinkTrafficSample>().HasIndex(x => x.BucketStart);
        b.Entity<LinkTrafficSample>().HasOne<Device>().WithMany().HasForeignKey(x => x.DeviceId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<FloorPlan>().HasQueryFilter(e => CurrentTenant == null || e.TenantId == CurrentTenant);
        b.Entity<FloorPlan>().HasIndex(x => new { x.TenantId, x.SiteId });
        b.Entity<FloorPlan>().Property(x => x.Name).HasMaxLength(WifiRules.MaxPlanNameLength);
        b.Entity<FloorPlan>().Property(x => x.ContentType).HasMaxLength(40);
        b.Entity<FloorPlan>().HasOne<Site>().WithMany().HasForeignKey(x => x.SiteId).OnDelete(DeleteBehavior.Cascade);
        b.Entity<Device>().HasOne<FloorPlan>().WithMany().HasForeignKey(d => d.FloorPlanId).OnDelete(DeleteBehavior.SetNull);
        b.Entity<WifiSettings>().HasKey(x => x.TenantId);
        b.Entity<WifiSettings>().HasQueryFilter(e => CurrentTenant == null || e.TenantId == CurrentTenant);
        b.Entity<WifiSettings>().Property(x => x.ApiUrl).HasMaxLength(200);
        b.Entity<WifiSettings>().Property(x => x.LastError).HasMaxLength(500);
        b.Entity<WifiClientSample>().HasQueryFilter(e => CurrentTenant == null || e.TenantId == CurrentTenant);
        b.Entity<WifiClientSample>().HasIndex(x => new { x.DeviceId, x.BucketStart }).IsUnique();
        b.Entity<WifiClientSample>().HasIndex(x => new { x.TenantId, x.BucketStart });
        b.Entity<WifiClientSample>().HasOne<Device>().WithMany().HasForeignKey(x => x.DeviceId).OnDelete(DeleteBehavior.Cascade);
    }
}
