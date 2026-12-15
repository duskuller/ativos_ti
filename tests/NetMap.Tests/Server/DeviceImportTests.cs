using System.IO.Compression;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NetMap.Server.Data;
using NetMap.Server.Services;
using NetMap.Shared;

namespace NetMap.Tests.Server;

/// <summary>Equipamentos → Importar planilha: regras, leitura de .csv/.xlsx, modelo e importação no banco.</summary>
public class DeviceImportTests(PostgresFixture fx) : IClassFixture<PostgresFixture>
{
    private static readonly string[] Header = DeviceImportRules.TemplateHeaders;

    private static List<IReadOnlyList<string>> Table(params string[][] rows) =>
        [Header, .. rows.Select(r => (IReadOnlyList<string>)r)];

    [Theory]
    [InlineData("Servidores", DeviceCategory.Server)]
    [InlineData("servidor", DeviceCategory.Server)]
    [InlineData("SWITCH", DeviceCategory.Switch)]
    [InlineData("Câmeras IP", DeviceCategory.Camera)]
    [InlineData("camera", DeviceCategory.Camera)]
    [InlineData("Wi-Fi", DeviceCategory.AccessPoint)]
    [InlineData("Roteador", DeviceCategory.Firewall)]
    [InlineData("NVR", DeviceCategory.Recorder)]
    [InlineData("Storage / NAS", DeviceCategory.Storage)]
    [InlineData("Server", DeviceCategory.Server)]
    public void Category_accepts_screen_labels_singular_and_enum_names(string text, DeviceCategory expected) =>
        Assert.Equal(expected, DeviceImportRules.ParseCategory(text));

    [Fact]
    public void Category_accepts_the_company_custom_label_and_rejects_unknown()
    {
        var custom = new Dictionary<DeviceCategory, string> { [DeviceCategory.Printer] = "Impressoras térmicas" };
        Assert.Equal(DeviceCategory.Printer, DeviceImportRules.ParseCategory("impressoras termicas", custom));
        Assert.Null(DeviceImportRules.ParseCategory("geladeira"));
    }

    [Theory]
    [InlineData("Sim", true)] [InlineData("não", false)] [InlineData("", false)] [InlineData("X", true)] [InlineData("talvez", null)]
    public void Yes_no_values(string text, bool? expected) => Assert.Equal(expected, DeviceImportRules.ParseBool(text));

    [Fact]
    public void Valid_row_gets_defaults_and_resources_turn_snmp_on()
    {
        var (rows, err) = DeviceImportRules.Parse(Table(
            ["Matriz", "SRV-AD01", "192.168.0.10", "Servidor", "CPD", "Sim", "", "Não", "", "Sim", ""]));
        Assert.Null(err);
        var r = Assert.Single(rows);
        Assert.Empty(r.Errors);
        Assert.Equal(DeviceCategory.Server, r.Category);
        Assert.True(r.Critical);
        Assert.True(r.Snmp);                 // CPU/memória/disco é lido por SNMP
        Assert.Equal("public", r.SnmpCommunity);
        Assert.Null(r.TcpPort);
        Assert.Equal(2, r.Line);             // linha do Excel: cabeçalho na 1, primeiro equipamento na 2
    }

    [Fact]
    public void Invalid_rows_list_every_problem()
    {
        var (rows, _) = DeviceImportRules.Parse(Table(
            ["", "SRV", "10.0.0.999", "geladeira", "", "talvez", "70000", "", "", "", ""]));
        var e = Assert.Single(rows).Errors;
        Assert.Contains(e, x => x.Contains("filial"));
        Assert.Contains(e, x => x.Contains("10.0.0.999"));
        Assert.Contains(e, x => x.Contains("geladeira"));
        Assert.Contains(e, x => x.Contains("Avisar quando cair"));
        Assert.Contains(e, x => x.Contains("70000"));
    }

    [Fact]
    public void Missing_header_or_empty_sheet_is_a_general_error()
    {
        Assert.NotNull(DeviceImportRules.Parse([["a", "b"], ["1", "2"]]).Error);
        Assert.NotNull(DeviceImportRules.Parse([Header]).Error);
        Assert.NotNull(DeviceImportRules.Parse([]).Error);
    }

    [Fact]
    public void Headers_are_found_in_any_order_and_without_accents()
    {
        var (rows, err) = DeviceImportRules.Parse([["Tipo", "IP", "nome", "filial"], ["switch", "10.1.0.2", "SW-01", "Matriz"]]);
        Assert.Null(err);
        Assert.Equal("SW-01", rows[0].Name);
        Assert.Equal(DeviceCategory.Switch, rows[0].Category);
    }

    [Fact]
    public void Csv_from_excel_ptbr_semicolon_and_ansi_is_read()
    {
        var csv = "Filial;Nome;IP;Tipo;Setor\r\nMatriz;\"SRV;01\";10.0.0.5;Câmera;Recepção\r\n";
        var table = Spreadsheet.Read(Encoding.Latin1.GetBytes(csv), "lista.csv");
        Assert.Equal(["Matriz", "SRV;01", "10.0.0.5", "Câmera", "Recepção"], table[1]);
        var utf8 = Spreadsheet.Read(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes("Nome,IP\nA,10.0.0.1")).ToArray(), "x.csv");
        Assert.Equal("Nome", utf8[0][0]);
    }

    [Fact]
    public void Template_is_a_valid_xlsx_whose_first_sheet_has_only_the_header()
    {
        var bytes = Spreadsheet.BuildImportTemplate();
        using (var zip = new ZipArchive(new MemoryStream(bytes)))
            Assert.NotNull(zip.GetEntry("xl/worksheets/sheet3.xml"));
        var table = Spreadsheet.Read(bytes, "modelo.xlsx");
        Assert.Equal(Header, table[0]);
        Assert.Single(table);
        Assert.Contains("não tem nenhum equipamento", DeviceImportRules.Parse(table).Error);
    }

    [Fact]
    public void Xlsx_with_shared_strings_numbers_and_gaps_is_read()
    {
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            void Put(string p, string x) { using var w = new StreamWriter(zip.CreateEntry(p).Open()); w.Write(x); }
            const string ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            Put("xl/workbook.xml", $"<workbook xmlns=\"{ns}\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets><sheet name=\"A\" sheetId=\"1\" r:id=\"rId9\"/></sheets></workbook>");
            Put("xl/_rels/workbook.xml.rels", "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId9\" Target=\"worksheets/planilha.xml\"/></Relationships>");
            Put("xl/sharedStrings.xml", $"<sst xmlns=\"{ns}\"><si><t>Nome</t></si><si><t>IP</t></si><si><r><t>SRV</t></r><r><t>-01</t></r></si></sst>");
            Put("xl/worksheets/planilha.xml", $"<worksheet xmlns=\"{ns}\"><sheetData>" +
                "<row r=\"1\"><c r=\"A1\" t=\"s\"><v>0</v></c><c r=\"C1\" t=\"s\"><v>1</v></c><c r=\"D1\"><v>443</v></c></row>" +
                "<row r=\"3\"><c r=\"A3\" t=\"s\"><v>2</v></c><c r=\"C3\" t=\"inlineStr\"><is><t>10.0.0.1</t></is></c></row>" +
                "</sheetData></worksheet>");
        }
        var t = Spreadsheet.Read(ms.ToArray(), "a.xlsx");
        Assert.Equal(["Nome", "", "IP", "443"], t[0]);
        Assert.Empty(t[1]);
        Assert.Equal(["SRV-01", "", "10.0.0.1"], t[2]);
    }

    [Fact]
    public void Old_xls_is_refused_with_a_clear_message()
    {
        var ex = Assert.Throws<Spreadsheet.SpreadsheetException>(() => Spreadsheet.Read([0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, 0], "a.xls"));
        Assert.Contains(".xlsx", ex.Message);
    }

    [Fact]
    public async Task Import_creates_devices_and_sites_skips_duplicates_and_stays_in_the_tenant()
    {
        if (fx.ConnectionString is null) return; // sem banco disponível
        Guid tenant, other, matriz;
        using (var scope = fx.Services!.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            var t = new Tenant { Name = "Imp " + Guid.NewGuid().ToString("N")[..6] };
            var o = new Tenant { Name = "Outra " + Guid.NewGuid().ToString("N")[..6] };
            var s = new Site { TenantId = t.Id, Name = "Matriz" };
            var os = new Site { TenantId = o.Id, Name = "Filial Norte" }; // mesmo nome em OUTRA empresa: não pode ser usado
            db.AddRange(t, o, s, os,
                new Device { TenantId = t.Id, SiteId = s.Id, Name = "Antigo", Ip = "10.0.0.1", Category = DeviceCategory.Server });
            await db.SaveChangesAsync();
            (tenant, other, matriz) = (t.Id, o.Id, s.Id);
        }
        var table = Table(
            ["matriz", "SRV-JA-EXISTE", "10.0.0.1", "Servidor", "", "", "", "", "", "", ""],
            ["Matriz", "SRV-AD01", "10.0.0.10", "Servidor", "CPD", "Sim", "", "Sim", "rede123", "Sim", ""],
            ["Filial Norte", "SW-01", "10.2.0.2", "Switch", "", "", "", "", "", "", ""],
            ["Filial Norte", "SW-01 de novo", "10.2.0.2", "Switch", "", "", "", "", "", "", ""],
            ["Filial Norte", "LINK", "10.2.0.1", "Link", "", "Sim", "", "", "", "", "Sim"],
            ["Matriz", "Ruim", "999.1.1.1", "Servidor", "", "", "", "", "", "", ""]);

        using (var scope = fx.Services!.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            var (noCreate, _) = await DeviceImport.PreviewAsync(db, tenant, table, createSites: false);
            Assert.Equal(1, noCreate!.ToCreate); // só SRV-AD01; Filial Norte não existe nesta empresa
            var (p, _) = await DeviceImport.PreviewAsync(db, tenant, table, createSites: true);
            Assert.Equal([ImportRowStatus.Duplicate, ImportRowStatus.New, ImportRowStatus.NewSite, ImportRowStatus.Duplicate,
                ImportRowStatus.NewSite, ImportRowStatus.Error], p!.Rows.Select(r => r.Status));
            Assert.Equal((3, 1, 2, 1), (p.ToCreate, p.NewSites, p.Duplicates, p.Errors));

            var (res, err) = await DeviceImport.ImportAsync(db, tenant, table, createSites: true);
            Assert.Null(err);
            Assert.Equal(new ImportResult(3, 1, 3), res);
        }
        using (var scope = fx.Services!.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDb>();
            var devs = await db.Devices.IgnoreQueryFilters().Where(d => d.TenantId == tenant).ToListAsync();
            Assert.Equal(4, devs.Count);
            var srv = devs.Single(d => d.Name == "SRV-AD01");
            Assert.Equal(matriz, srv.SiteId);
            Assert.True(srv.IsCritical && srv.SnmpEnabled && srv.MonitorResources);
            Assert.Equal("rede123", srv.SnmpCommunity);
            var link = devs.Single(d => d.Name == "LINK");
            Assert.True(link.IsLink);
            Assert.False(link.MayBeOff);
            Assert.NotNull(link.LinkSince);
            var norte = await db.Sites.IgnoreQueryFilters().Where(s => s.Name == "Filial Norte").ToListAsync();
            Assert.Equal(2, norte.Count); // a da outra empresa continua lá, intacta, e a nova é desta empresa
            Assert.Equal(0, await db.Devices.IgnoreQueryFilters().CountAsync(d => d.TenantId == other));
        }
    }
}
