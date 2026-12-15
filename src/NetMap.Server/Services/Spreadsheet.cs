using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using NetMap.Shared;

namespace NetMap.Server.Services;

/// <summary>
/// Leitura de planilha (.xlsx da 1ª aba ou .csv com ; , ou tab) e geração da planilha modelo de importação de
/// equipamentos. Sem bibliotecas externas: o .xlsx é um zip de XML (Office Open XML).
/// </summary>
public static class Spreadsheet
{
    public const long MaxFileBytes = 5 * 1024 * 1024;
    private const long MaxXmlBytes = 30 * 1024 * 1024; // proteção contra zip-bomba
    private const int MaxColumns = 50;

    public sealed class SpreadsheetException(string message) : Exception(message);

    /// <summary>Lê o arquivo enviado. Lança <see cref="SpreadsheetException"/> com mensagem em pt-BR quando não dá.</summary>
    public static List<IReadOnlyList<string>> Read(byte[] bytes, string? fileName)
    {
        var ext = Path.GetExtension(fileName ?? "").ToLowerInvariant();
        var isZip = bytes.Length > 4 && bytes[0] == 'P' && bytes[1] == 'K';
        if (ext == ".xls" || (bytes.Length > 8 && bytes[0] == 0xD0 && bytes[1] == 0xCF))
            throw new SpreadsheetException("Arquivo .xls (Excel antigo) não é aceito. No Excel, use Salvar como → .xlsx ou .csv.");
        if (isZip) return ReadXlsx(bytes);
        if (ext is ".xlsx" or ".xlsm") throw new SpreadsheetException("O arquivo .xlsx parece estar corrompido.");
        return ReadCsv(bytes);
    }

    // ---------------- CSV ----------------

    public static List<IReadOnlyList<string>> ReadCsv(byte[] bytes)
    {
        string text;
        try { text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes); }
        catch (DecoderFallbackException) { text = Encoding.Latin1.GetString(bytes); } // Excel pt-BR salva CSV em ANSI
        text = text.TrimStart('﻿');

        var firstLine = text.Split('\n', 2)[0];
        var delim = new[] { ';', ',', '\t' }.OrderByDescending(c => firstLine.Count(x => x == c)).First();

        var rows = new List<IReadOnlyList<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (quoted)
            {
                if (ch == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                    else quoted = false;
                }
                else cell.Append(ch);
            }
            else if (ch == '"' && cell.Length == 0) quoted = true;
            else if (ch == delim) { row.Add(cell.ToString()); cell.Clear(); }
            else if (ch is '\r' or '\n')
            {
                if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                row.Add(cell.ToString()); cell.Clear();
                rows.Add(row); row = [];
                if (rows.Count > DeviceImportRules.MaxRows + 50) break;
            }
            else cell.Append(ch);
        }
        if (cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString()); rows.Add(row); }
        return rows;
    }

    // ---------------- XLSX (leitura) ----------------

    private static readonly XNamespace Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PkgRel = "http://schemas.openxmlformats.org/package/2006/relationships";

    public static List<IReadOnlyList<string>> ReadXlsx(byte[] bytes)
    {
        try
        {
            using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
            var shared = new List<string>();
            if (Entry(zip, "xl/sharedStrings.xml") is { } ss)
                foreach (var si in Load(ss).Root!.Elements(Main + "si"))
                    shared.Add(string.Concat(si.Descendants(Main + "t").Select(t => t.Value)));

            var sheetPath = FirstSheetPath(zip);
            var sheet = Entry(zip, sheetPath) ?? throw new SpreadsheetException("Não encontrei a primeira aba da planilha.");
            var rows = new List<IReadOnlyList<string>>();
            foreach (var r in Load(sheet).Root!.Element(Main + "sheetData")?.Elements(Main + "row") ?? [])
            {
                // Linhas vazias no meio: o Excel pula o número da linha (atributo r).
                if (int.TryParse((string?)r.Attribute("r"), out var rn))
                    while (rows.Count < rn - 1 && rows.Count <= DeviceImportRules.MaxRows + 50) rows.Add([]);
                var cells = new List<string>();
                foreach (var c in r.Elements(Main + "c"))
                {
                    var col = ColumnIndex((string?)c.Attribute("r")) ?? cells.Count;
                    if (col >= MaxColumns) continue;
                    while (cells.Count < col) cells.Add("");
                    cells.Add(CellText(c, shared));
                }
                rows.Add(cells);
                if (rows.Count > DeviceImportRules.MaxRows + 50) break;
            }
            return rows;
        }
        catch (SpreadsheetException) { throw; }
        catch (Exception e) when (e is InvalidDataException or XmlException or IOException or InvalidOperationException)
        {
            throw new SpreadsheetException("Não consegui ler o arquivo .xlsx. Salve de novo no Excel (ou como .csv) e tente outra vez.");
        }
    }

    private static string FirstSheetPath(ZipArchive zip)
    {
        var wb = Entry(zip, "xl/workbook.xml") ?? throw new SpreadsheetException("O arquivo não é uma planilha do Excel.");
        var first = Load(wb).Root!.Element(Main + "sheets")?.Elements(Main + "sheet").FirstOrDefault();
        var rid = (string?)first?.Attribute(RelNs + "id");
        if (rid is not null && Entry(zip, "xl/_rels/workbook.xml.rels") is { } rels)
        {
            var target = (string?)Load(rels).Root!.Elements(PkgRel + "Relationship")
                .FirstOrDefault(x => (string?)x.Attribute("Id") == rid)?.Attribute("Target");
            if (target is not null) return target.StartsWith('/') ? target.TrimStart('/') : "xl/" + target;
        }
        return "xl/worksheets/sheet1.xml";
    }

    private static ZipArchiveEntry? Entry(ZipArchive zip, string path)
    {
        var e = zip.GetEntry(path) ?? zip.Entries.FirstOrDefault(x => string.Equals(x.FullName, path, StringComparison.OrdinalIgnoreCase));
        if (e is not null && e.Length > MaxXmlBytes) throw new SpreadsheetException("A planilha é grande demais.");
        return e;
    }

    private static XDocument Load(ZipArchiveEntry e)
    {
        using var s = e.Open();
        using var reader = XmlReader.Create(s, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        return XDocument.Load(reader);
    }

    private static string CellText(XElement c, List<string> shared)
    {
        var type = (string?)c.Attribute("t");
        var v = c.Element(Main + "v")?.Value;
        return type switch
        {
            "s" => int.TryParse(v, out var i) && i >= 0 && i < shared.Count ? shared[i] : "",
            "inlineStr" => string.Concat(c.Descendants(Main + "t").Select(t => t.Value)),
            "b" => v == "1" ? "Sim" : "Não",
            // Número: "443" e não "443.0"; o Excel grava em notação invariante.
            "n" or null when v is not null && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) =>
                d.ToString("0.##########", CultureInfo.InvariantCulture),
            _ => v ?? "",
        };
    }

    /// <summary>"C12" → 2 (base 0).</summary>
    public static int? ColumnIndex(string? cellRef)
    {
        if (string.IsNullOrEmpty(cellRef)) return null;
        var n = 0;
        var any = false;
        foreach (var ch in cellRef)
        {
            if (!char.IsAsciiLetter(ch)) break;
            n = n * 26 + (char.ToUpperInvariant(ch) - 'A' + 1);
            any = true;
            if (n > 16384) return null;
        }
        return any ? n - 1 : null;
    }

    // ---------------- XLSX (planilha modelo) ----------------

    /// <summary>
    /// Planilha modelo: aba "Equipamentos" (só o cabeçalho, com listas Sim/Não e Tipo), aba "Exemplo" (linhas de
    /// exemplo, não são importadas) e aba "Tipos" (tipos aceitos + instruções).
    /// </summary>
    public static byte[] BuildImportTemplate(IReadOnlyDictionary<DeviceCategory, string>? customLabels = null)
    {
        string TypeLabel(DeviceCategory c) => customLabels is not null && customLabels.TryGetValue(c, out var l) && !string.IsNullOrWhiteSpace(l) ? l : CategoryInfo.Label(c);
        var types = CategoryInfo.DisplayOrder.Select(TypeLabel).ToList();
        var headers = DeviceImportRules.TemplateHeaders;
        string[][] examples =
        [
            ["Matriz", "SRV-AD01", "192.168.0.10", TypeLabel(DeviceCategory.Server), "CPD", "Sim", "", "Sim", "public", "Sim", "Não"],
            ["Matriz", "SRV-ARQUIVOS", "srv-arquivos.empresa.local", TypeLabel(DeviceCategory.Server), "CPD", "Sim", "445", "Não", "", "Não", "Não"],
            ["Filial Centro", "SW-CORE", "10.1.0.2", TypeLabel(DeviceCategory.Switch), "Rack", "Sim", "", "Sim", "public", "Não", "Não"],
        ];
        string[] instructions =
        [
            "Como usar:",
            "1. Preencha a aba Equipamentos (uma linha por equipamento). A aba Exemplo mostra como fica.",
            "2. Colunas com * são obrigatórias. Tipo: use um dos nomes da coluna A desta aba.",
            "3. Filial: escreva o nome igual ao cadastrado. Filiais que não existem podem ser criadas na importação.",
            "4. Sim/Não: em branco = Não. Porta TCP em branco = porta padrão do tipo.",
            "5. Monitorar CPU/memória/disco: só para servidores com SNMP ligado.",
            "6. No Ativos TI: Equipamentos → Importar planilha → escolha este arquivo → confira → Importar.",
            "Equipamentos com o mesmo IP na mesma filial já cadastrados são ignorados.",
        ];

        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Put(string path, string xml)
            {
                using var w = new StreamWriter(zip.CreateEntry(path, CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
                w.Write(xml);
            }
            Put("[Content_Types].xml", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
                <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
                <Default Extension="xml" ContentType="application/xml"/>
                <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
                <Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
                <Override PartName="/xl/worksheets/sheet2.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
                <Override PartName="/xl/worksheets/sheet3.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
                <Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>
                </Types>
                """);
            Put("_rels/.rels", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
                </Relationships>
                """);
            Put("xl/workbook.xml", $"""
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
                <sheets>
                <sheet name="Equipamentos" sheetId="1" r:id="rId1"/>
                <sheet name="Exemplo" sheetId="2" r:id="rId2"/>
                <sheet name="Tipos" sheetId="3" r:id="rId3"/>
                </sheets>
                <definedNames><definedName name="ListaTipos">Tipos!$A$2:$A${types.Count + 1}</definedName></definedNames>
                </workbook>
                """);
            Put("xl/_rels/workbook.xml.rels", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
                <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet2.xml"/>
                <Relationship Id="rId3" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet3.xml"/>
                <Relationship Id="rId4" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>
                </Relationships>
                """);
            // Estilo 1 = cabeçalho em negrito com fundo azul claro.
            Put("xl/styles.xml", """
                <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
                <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
                <fonts count="2"><font><sz val="11"/><name val="Calibri"/></font><font><b/><sz val="11"/><name val="Calibri"/></font></fonts>
                <fills count="3"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill>
                <fill><patternFill patternType="solid"><fgColor rgb="FFDCE6F2"/><bgColor indexed="64"/></patternFill></fill></fills>
                <borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders>
                <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
                <cellXfs count="3"><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/>
                <xf numFmtId="0" fontId="1" fillId="2" borderId="0" xfId="0" applyFont="1" applyFill="1"/>
                <xf numFmtId="49" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/></cellXfs>
                <cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles>
                </styleSheet>
                """);

            var widths = new[] { 18, 24, 26, 26, 14, 16, 10, 10, 16, 18, 16 };
            var lastCol = ColName(headers.Length - 1);
            var cols = "<cols>" + string.Concat(widths.Select((w, i) => $"<col min=\"{i + 1}\" max=\"{i + 1}\" width=\"{w}\" customWidth=\"1\"" + (i is 2 or 6 ? " style=\"2\"" : "") + "/>")) + "</cols>";
            var freeze = "<sheetViews><sheetView workbookViewId=\"0\"><pane ySplit=\"1\" topLeftCell=\"A2\" activePane=\"bottomLeft\" state=\"frozen\"/></sheetView></sheetViews>";
            const int listRows = DeviceImportRules.MaxRows + 1;
            var validation = $"""
                <dataValidations count="2">
                <dataValidation type="list" allowBlank="1" showErrorMessage="1" errorTitle="Tipo" error="Escolha um tipo da lista (aba Tipos)." sqref="D2:D{listRows}"><formula1>ListaTipos</formula1></dataValidation>
                <dataValidation type="list" allowBlank="1" showErrorMessage="1" error="Use Sim ou Não." sqref="F2:F{listRows} H2:H{listRows} J2:K{listRows}"><formula1>"Sim,Não"</formula1></dataValidation>
                </dataValidations>
                """;

            Put("xl/worksheets/sheet1.xml", Sheet(freeze + cols, [Row(1, headers, header: true)], validation, $"A1:{lastCol}1"));
            Put("xl/worksheets/sheet2.xml", Sheet(freeze + cols,
                [Row(1, headers, header: true), .. examples.Select((e, i) => Row(i + 2, e))], "", null));
            var typeRows = new List<string> { Row(1, ["Tipos aceitos", "", "Instruções"], header: true) };
            for (var i = 0; i < Math.Max(types.Count, instructions.Length); i++)
                typeRows.Add(Row(i + 2, [i < types.Count ? types[i] : "", "", i < instructions.Length ? instructions[i] : ""]));
            Put("xl/worksheets/sheet3.xml", Sheet(
                "<cols><col min=\"1\" max=\"1\" width=\"34\" customWidth=\"1\"/><col min=\"2\" max=\"2\" width=\"3\" customWidth=\"1\"/><col min=\"3\" max=\"3\" width=\"100\" customWidth=\"1\"/></cols>",
                typeRows, "", null));
        }
        return ms.ToArray();
    }

    private static string Sheet(string head, IEnumerable<string> rows, string after, string? autoFilter) =>
        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
        "<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">" +
        head + "<sheetData>" + string.Concat(rows) + "</sheetData>" +
        (autoFilter is null ? "" : $"<autoFilter ref=\"{autoFilter}\"/>") + after + "</worksheet>";

    private static string Row(int n, IEnumerable<string> values, bool header = false) =>
        $"<row r=\"{n}\">" + string.Concat(values.Select((v, i) =>
            v.Length == 0 ? "" :
            $"<c r=\"{ColName(i)}{n}\" t=\"inlineStr\"{(header ? " s=\"1\"" : "")}><is><t xml:space=\"preserve\">{SecurityElement.Escape(v)}</t></is></c>")) + "</row>";

    private static string ColName(int i)
    {
        var s = "";
        for (i++; i > 0; i = (i - 1) / 26) s = (char)('A' + (i - 1) % 26) + s;
        return s;
    }
}
