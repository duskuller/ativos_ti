using NetMap.Server.Services;
using NetMap.Shared;

namespace NetMap.Tests.Server;

public class ServerLogicTests
{
    private static readonly Guid T = Guid.NewGuid();
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    [Fact]
    public void Collapse_keeps_only_latest_state_per_subject()
    {
        var events = new List<NotifyEvent>
        {
            new(T, NotifyKind.LinkDown, "Recife", "LINK FORA – Recife", "x", Now),
            new(T, NotifyKind.LinkUp, "Recife", "Link normalizado – Recife", "y", Now.AddSeconds(5)),
            new(T, NotifyKind.LinkDown, "Natal", "LINK FORA – Natal", "z", Now),
        };
        var result = NotificationDispatcher.Collapse(events);
        Assert.Equal(2, result.Count);
        Assert.Equal(NotifyKind.LinkDown, result[0].Kind); // problemas primeiro
        Assert.Contains(result, e => e.Kind == NotifyKind.LinkUp && e.SiteName == "Recife");
    }

    [Fact]
    public void Collapse_drops_device_alerts_when_the_site_link_is_reported()
    {
        var events = new List<NotifyEvent>
        {
            new(T, NotifyKind.DeviceDown, "Recife", "Equipamento crítico fora", "SRV", Now, "dev1"),
            new(T, NotifyKind.LinkDown, "Recife", "LINK FORA – Recife", "x", Now),
            new(T, NotifyKind.DeviceDown, "Natal", "Equipamento crítico fora", "SW", Now, "dev2"),
        };
        var result = NotificationDispatcher.Collapse(events);
        Assert.Equal(2, result.Count);
        Assert.DoesNotContain(result, e => e.Subject == "dev1");
    }

    [Fact]
    public void Subject_summarizes_multiple_events()
    {
        var events = new List<NotifyEvent>
        {
            new(T, NotifyKind.LinkDown, "A", "LINK FORA – A", "", Now),
            new(T, NotifyKind.LinkUp, "B", "Link normalizado – B", "", Now),
        };
        Assert.StartsWith("🔴 1 problema", NotificationDispatcher.BuildSubject(events));
        Assert.Equal("🔴 LINK FORA – A", NotificationDispatcher.BuildSubject([events[0]]));
    }

    [Theory]
    [InlineData("IMP-RECIFE-FIN", new string[0], DeviceCategory.Printer)]
    [InlineData("SW-NATAL-01", new[] { "HP Comware HH3C by SNMP" }, DeviceCategory.Switch)]
    [InlineData("FW-MATRIZ", new[] { "FortiGate by SNMP" }, DeviceCategory.Firewall)]
    [InlineData("Link Vivo Recife", new[] { "ICMP Ping" }, DeviceCategory.Link)]
    [InlineData("SRV-AD01", new[] { "Windows by Zabbix agent" }, DeviceCategory.Server)]
    [InlineData("qualquer", new[] { "ICMP Ping" }, DeviceCategory.Other)]
    public void Zabbix_category_guess(string name, string[] templates, DeviceCategory expected) =>
        Assert.Equal(expected, ZabbixClient.GuessCategory(name, templates, null));

    [Fact]
    public void Duration_format_is_friendly()
    {
        Assert.Equal("12 min", Format.Duration(TimeSpan.FromMinutes(12.5)));
        Assert.Equal("2 h 05 min", Format.Duration(TimeSpan.FromMinutes(125)));
        Assert.Equal("30 s", Format.Duration(TimeSpan.FromSeconds(30)));
    }
}

public class MonitoringAndNamesTests
{
    [Fact]
    public void Renamed_category_shows_new_name_and_keeps_the_rest()
    {
        var scope = new MonitoringScope([], [], [
            new NetMap.Server.Data.CategoryLabel { Category = DeviceCategory.Printer, Label = "Impressoras térmicas" },
        ]);
        Assert.Equal("Impressoras térmicas", scope.Label(DeviceCategory.Printer));
        Assert.Equal(CategoryInfo.Label(DeviceCategory.Ups), scope.Label(DeviceCategory.Ups));
        Assert.Contains(scope.Definitions(), d => d.Key == "Printer" && d.Label == "Impressoras térmicas");
        Assert.Equal(new Dictionary<string, string> { ["Printer"] = "Impressoras térmicas" }, scope.CustomLabels());
    }

    [Theory]
    [InlineData("  Impressoras   térmicas ", "Impressoras térmicas", null)]
    [InlineData("", null, null)]                      // vazio = volta ao padrão
    [InlineData("impressoras", null, null)]           // igual ao padrão (sem diferenciar maiúsculas) = padrão
    [InlineData("Nobreaks", null, "Já existe um tipo ou grupo com esse nome")]
    [InlineData("Totens", null, "Já existe um tipo ou grupo com esse nome")]
    [InlineData("12345678901234567890123456789012345678901", null, "Use no máximo 40 caracteres")]
    public void Category_rename_rules(string input, string? label, string? error)
    {
        var (l, e) = CategoryLabels.Normalize(DeviceCategory.Printer, input, ["Nobreaks", "totens"]);
        Assert.Equal(label, l);
        Assert.Equal(error, e);
    }

    [Fact]
    public void Disabled_categories_and_unmonitored_groups_are_skipped()
    {
        var g1 = new NetMap.Server.Data.DeviceGroup { Name = "Catracas", Monitored = false };
        var g2 = new NetMap.Server.Data.DeviceGroup { Name = "Relógios de ponto", Monitored = true };
        var scope = new MonitoringScope(["Printer", "lixo"], [g1, g2]);
        var printer = new NetMap.Server.Data.Device { Category = DeviceCategory.Printer };
        var phone = new NetMap.Server.Data.Device { Category = DeviceCategory.IpPhone };
        var inG1 = new NetMap.Server.Data.Device { Category = DeviceCategory.Other, GroupId = g1.Id };
        var inG2Printer = new NetMap.Server.Data.Device { Category = DeviceCategory.Printer, GroupId = g2.Id };
        var disabled = new NetMap.Server.Data.Device { Category = DeviceCategory.IpPhone, Enabled = false };

        Assert.False(scope.IsMonitored(printer));
        Assert.True(scope.IsMonitored(phone));
        Assert.False(scope.IsMonitored(inG1));
        Assert.True(scope.IsMonitored(inG2Printer)); // o grupo manda, não o tipo
        Assert.False(scope.IsMonitored(disabled));
        Assert.Equal("g:" + g2.Id, scope.KeyOf(inG2Printer));

        var defs = scope.Definitions();
        Assert.DoesNotContain(defs, d => d.Key == "Printer");
        Assert.Contains(defs, d => d.Key == "g:" + g2.Id && d.Custom);
        Assert.DoesNotContain(defs, d => d.Key == "g:" + g1.Id);
        Assert.Equal("Link", defs[0].Key);
    }

    [Fact]
    public void New_categories_reach_old_agents_as_other()
    {
        Assert.Equal(DeviceCategory.Other, CategoryInfo.ForAgent(DeviceCategory.Scale));
        Assert.Equal(DeviceCategory.Printer, CategoryInfo.ForAgent(DeviceCategory.Printer));
        Assert.Equal(DeviceCategory.Other, CategoryInfo.ForAgent(DeviceCategory.Notebook));
        Assert.Equal(CategoryInfo.DisplayOrder.Length, Enum.GetValues<DeviceCategory>().Length);
    }

    [Theory]
    [InlineData("", "Informe um nome")]
    [InlineData("   ", "Informe um nome")]
    [InlineData("filial sao luis", "Já existe uma filial com esse nome")]
    [InlineData("Uma filial com um nome realmente comprido demais para caber na tela", "Use no máximo 60 caracteres")]
    [InlineData("CENTRO DE DISTRIBUIÇÃO 30 - SIMÕES FILHO", null)] // caso real: antes cortava em 40
    [InlineData("Recife – Boa Viagem", null)]
    public void Store_rename_rules(string name, string? error) =>
        Assert.Equal(error, SiteNames.Validate(name, ["Filial São Luís", "Filial Natal"]));

    [Fact]
    public void Group_names_keep_the_shorter_limit()
    {
        Assert.Equal("Use no máximo 40 caracteres", GroupNames.Validate("Grupo com um nome comprido demais para caber", []));
        Assert.Null(GroupNames.Validate("Catracas", []));
    }

    [Fact]
    public void Rename_cleans_spaces() => Assert.Equal("Filial Recife Centro", SiteNames.Clean("  Filial   Recife Centro "));

    [Fact]
    public void Alerts_group_by_site_id_even_after_rename()
    {
        var t = Guid.NewGuid(); var site = Guid.NewGuid(); var now = DateTimeOffset.UtcNow;
        var events = new List<NotifyEvent>
        {
            new(t, NotifyKind.LinkDown, "Filial Recife", "LINK FORA – Filial Recife", "", now, SiteId: site),
            new(t, NotifyKind.LinkUp, "Recife Boa Viagem", "Link normalizado – Recife Boa Viagem", "", now.AddSeconds(5), SiteId: site),
        };
        var result = NotificationDispatcher.Collapse(events);
        Assert.Single(result);
        Assert.Equal(NotifyKind.LinkUp, result[0].Kind);
    }

    [Theory]
    [InlineData("BALANCA-ACOUGUE-01", DeviceCategory.Scale)]
    [InlineData("Leitor Caixa 3", DeviceCategory.BarcodeReader)]
    [InlineData("PDV-CAIXA-02", DeviceCategory.Pos)]
    [InlineData("NOBREAK-FILIAL-RECIFE", DeviceCategory.Ups)]
    [InlineData("NVR-MATRIZ", DeviceCategory.Recorder)]
    [InlineData("SAT-CAIXA-01", DeviceCategory.FiscalSat)]
    [InlineData("Relogio de Ponto Entrada", DeviceCategory.TimeClock)]
    [InlineData("STORAGE-BACKUP", DeviceCategory.Storage)]
    [InlineData("PABX-MATRIZ", DeviceCategory.Pbx)]
    [InlineData("TV-OFERTAS", DeviceCategory.Tv)]
    [InlineData("NOTEBOOK-GERENCIA", DeviceCategory.Notebook)]
    [InlineData("Laptop Vendas 02", DeviceCategory.Notebook)]
    public void Zabbix_guesses_new_categories(string name, DeviceCategory expected) =>
        Assert.Equal(expected, ZabbixClient.GuessCategory(name, [], null));
}

public class AlertLevelTests
{
    private static readonly Guid T = Guid.NewGuid();
    private static NotifyEvent Ev(NotifyKind k, AlertLevel l, string subject = "d1") =>
        new(T, k, "Filial X", "t", "d", DateTimeOffset.UtcNow, subject, Guid.NewGuid(), l);

    [Fact]
    public void Channel_receives_only_chosen_levels_and_optionally_recoveries()
    {
        var critOnly = new NetMap.Server.Data.NotificationChannel { Levels = ["Critical"], NotifyRecovery = true };
        var warnNoRecovery = new NetMap.Server.Data.NotificationChannel { Levels = ["Warning", "High"], NotifyRecovery = false };

        Assert.True(Ev(NotifyKind.LinkDown, AlertLevel.Critical).WantedBy(critOnly));
        Assert.True(Ev(NotifyKind.LinkUp, AlertLevel.Critical).WantedBy(critOnly));
        Assert.False(Ev(NotifyKind.DeviceDown, AlertLevel.High).WantedBy(critOnly));
        Assert.False(Ev(NotifyKind.DeviceDegraded, AlertLevel.Warning).WantedBy(critOnly));

        Assert.True(Ev(NotifyKind.DeviceDegraded, AlertLevel.Warning).WantedBy(warnNoRecovery));
        Assert.True(Ev(NotifyKind.DeviceDown, AlertLevel.High).WantedBy(warnNoRecovery));
        Assert.False(Ev(NotifyKind.DeviceUp, AlertLevel.Warning).WantedBy(warnNoRecovery));
    }

    [Fact]
    public void Icons_follow_level()
    {
        Assert.Equal("🔴", Ev(NotifyKind.LinkDown, AlertLevel.Critical).Icon);
        Assert.Equal("🟠", Ev(NotifyKind.DeviceDown, AlertLevel.High).Icon);
        Assert.Equal("🟡", Ev(NotifyKind.DeviceDegraded, AlertLevel.Warning).Icon);
        Assert.Equal("✅", Ev(NotifyKind.DeviceUp, AlertLevel.Warning).Icon);
    }

    [Fact]
    public void Degraded_then_down_keeps_only_latest_for_same_device()
    {
        var events = new List<NotifyEvent> { Ev(NotifyKind.DeviceDegraded, AlertLevel.Warning), Ev(NotifyKind.DeviceDown, AlertLevel.High) };
        var r = NotificationDispatcher.Collapse(events);
        Assert.Single(r);
        Assert.Equal(NotifyKind.DeviceDown, r[0].Kind);
    }
}

public class ServerConfigTests
{
    private static NetMap.Server.Endpoints.ServersEndpoints.ServerConfigInput Cfg(int cpu = 90, params (string, int)[] svcs) =>
        new(svcs.Select(s => new NetMap.Server.Endpoints.ServersEndpoints.ServiceInput(s.Item1, s.Item2)).ToList(), true, cpu, 90, 90);

    [Fact]
    public void Valid_config_passes() => Assert.Null(NetMap.Server.Endpoints.ServersEndpoints.Validate(Cfg(90, ("SQL Server", 1433), ("RDP", 3389))));

    [Fact]
    public void Rejects_duplicate_ports_bad_ports_and_bad_limits()
    {
        Assert.NotNull(NetMap.Server.Endpoints.ServersEndpoints.Validate(Cfg(90, ("A", 80), ("B", 80))));
        Assert.NotNull(NetMap.Server.Endpoints.ServersEndpoints.Validate(Cfg(90, ("A", 70000))));
        Assert.NotNull(NetMap.Server.Endpoints.ServersEndpoints.Validate(Cfg(90, ("", 80))));
        Assert.NotNull(NetMap.Server.Endpoints.ServersEndpoints.Validate(Cfg(30)));
        Assert.Null(NetMap.Server.Endpoints.ServersEndpoints.Validate(Cfg(0))); // 0 = não avisar
    }
}

public class ProviderRulesTests
{
    private static ProviderInput P(string name = "VIVO", string? email = null, double? hours = null, string? phone = null,
        string? contract = null, string? notes = null) => new(name, phone, email, contract, hours, notes);

    [Fact]
    public void Name_rules()
    {
        Assert.Equal("Informe um nome", ProviderRules.Validate(P(" "), []));
        Assert.Equal("Use no máximo 60 caracteres", ProviderRules.Validate(P(new string('a', 61)), []));
        Assert.Equal("Já existe uma operadora com esse nome", ProviderRules.Validate(P("VIVO"), ["vivo"]));
        Assert.Equal("Já existe uma operadora com esse nome", ProviderRules.Validate(P("Cláro"), ["claro"]));
        Assert.Null(ProviderRules.Validate(P("VIVO"), ["Claro"]));
    }

    [Fact]
    public void Unchanged_name_skips_duplicate_check()
    {
        // Migração deixou "Telefônica" e "Telefonica": editar a "Telefonica" sem mudar o nome tem de funcionar.
        Assert.Null(ProviderRules.Validate(P(" Telefonica "), ["Telefônica"], currentName: "Telefonica"));
        // Renomear para um nome quase igual ao de outra continua barrado.
        Assert.Equal(ProviderRules.DuplicateName, ProviderRules.Validate(P("Telefonica"), ["Telefônica"], currentName: "Vivo"));
        Assert.Equal(ProviderRules.DuplicateName, ProviderRules.Validate(P("TELEFONICA"), ["Telefônica"], currentName: "Telefonica"));
    }

    [Fact]
    public void Contact_and_contract_rules()
    {
        Assert.Equal("E-mail do suporte inválido", ProviderRules.Validate(P(email: "x"), []));
        Assert.Equal("E-mail do suporte inválido", ProviderRules.Validate(P(email: new string('a', 120) + "@x.com"), []));
        Assert.Equal("Prazo do contrato entre 0,25 e 720 horas", ProviderRules.Validate(P(hours: 0.1), []));
        Assert.Equal("Prazo do contrato entre 0,25 e 720 horas", ProviderRules.Validate(P(hours: 721), []));
        Assert.Null(ProviderRules.Validate(P(hours: 0.25), []));
        Assert.Null(ProviderRules.Validate(P(hours: 720), []));
        Assert.NotNull(ProviderRules.Validate(P(phone: new string('1', 41)), []));
        Assert.NotNull(ProviderRules.Validate(P(contract: new string('1', 61)), []));
        Assert.NotNull(ProviderRules.Validate(P(notes: new string('n', 501)), []));
        Assert.Null(ProviderRules.Validate(P(email: "suporte@vivo.com.br", hours: 4, phone: "0800", contract: "C-1", notes: "ok"), []));
    }

    [Fact]
    public void Link_field_rules()
    {
        Assert.Null(ProviderRules.ValidateLinkFields("ABC-1", 100));
        Assert.Null(ProviderRules.ValidateLinkFields(null, null));
        Assert.Equal("Circuito: use no máximo 60 caracteres", ProviderRules.ValidateLinkFields(new string('c', 61), null));
        Assert.Equal("Velocidade entre 1 e 100000 Mb", ProviderRules.ValidateLinkFields(null, 0));
        Assert.Equal("Velocidade entre 1 e 100000 Mb", ProviderRules.ValidateLinkFields(null, 100001));
    }
}
