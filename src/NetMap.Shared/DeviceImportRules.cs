using System.Globalization;
using System.Text;

namespace NetMap.Shared;

/// <summary>Uma linha da planilha de importação de equipamentos, já interpretada (Errors vazio = pode importar).</summary>
public sealed record DeviceImportRow(
    int Line, string Site, string Name, string Ip, DeviceCategory? Category, string? Sector, bool Critical,
    int? TcpPort, bool Snmp, string? SnmpCommunity, bool MonitorResources, bool MayBeOff, List<string> Errors);

/// <summary>
/// Regras puras da importação por planilha (Equipamentos → Importar planilha): cabeçalho, tipo em português,
/// Sim/Não e validação de cada linha. A leitura do arquivo (.xlsx/.csv) fica em <c>Services/Spreadsheet.cs</c>.
/// </summary>
public static class DeviceImportRules
{
    public const int MaxRows = 2000;

    /// <summary>Colunas da planilha modelo, na ordem. O * marca as obrigatórias.</summary>
    public static readonly string[] TemplateHeaders =
    [
        "Filial*", "Nome*", "IP ou endereço*", "Tipo*", "Setor", "Avisar quando cair (Sim/Não)", "Porta TCP",
        "SNMP (Sim/Não)", "Comunidade SNMP", "Monitorar CPU/memória/disco (Sim/Não)", "Pode ficar desligado (Sim/Não)",
    ];

    private enum Col { Site, Name, Ip, Category, Sector, Critical, Port, Snmp, Community, Resources, MayBeOff }

    // Nomes aceitos para cada coluna (comparados sem acento, sem maiúsculas e sem o que vem depois de "(" ou "*").
    private static readonly (Col Col, string[] Names)[] HeaderNames =
    [
        (Col.Site, ["filial", "unidade", "site", "loja"]),
        (Col.Name, ["nome", "equipamento", "hostname do equipamento"]),
        (Col.Ip, ["ip ou endereco", "ip", "endereco", "endereco ip", "host", "hostname"]),
        (Col.Category, ["tipo", "categoria"]),
        (Col.Sector, ["setor", "departamento", "local"]),
        (Col.Critical, ["avisar quando cair", "critico", "avisar"]),
        (Col.Port, ["porta tcp", "porta"]),
        (Col.Snmp, ["snmp"]),
        (Col.Community, ["comunidade snmp", "comunidade"]),
        (Col.Resources, ["monitorar cpu/memoria/disco", "monitorar recursos", "cpu/memoria/disco"]),
        (Col.MayBeOff, ["pode ficar desligado", "pode desligar"]),
    ];

    // Sinônimos (singular, nomes comuns) além do nome do enum e do rótulo padrão de cada tipo.
    private static readonly (DeviceCategory Cat, string[] Names)[] CategoryAliases =
    [
        (DeviceCategory.Link, ["link", "links", "internet", "operadora"]),
        (DeviceCategory.Firewall, ["firewall", "roteador", "roteadores", "router"]),
        (DeviceCategory.Switch, ["switch", "switches"]),
        (DeviceCategory.Printer, ["impressora", "impressoras", "printer"]),
        (DeviceCategory.IpPhone, ["telefone", "telefone ip", "telefones", "telefones ip", "voip"]),
        (DeviceCategory.AccessPoint, ["antena", "antenas", "wi-fi", "wifi", "access point", "ap"]),
        (DeviceCategory.Camera, ["camera", "cameras", "camera ip", "cameras ip"]),
        (DeviceCategory.Server, ["servidor", "servidores", "server"]),
        (DeviceCategory.Desktop, ["desktop", "desktops", "computador", "computadores", "pc"]),
        (DeviceCategory.Notebook, ["notebook", "notebooks", "laptop"]),
        (DeviceCategory.Scale, ["balanca", "balancas"]),
        (DeviceCategory.BarcodeReader, ["leitor", "leitor de codigo de barras", "leitores"]),
        (DeviceCategory.Tv, ["tv", "tvs", "televisao"]),
        (DeviceCategory.Ups, ["nobreak", "nobreaks", "ups"]),
        (DeviceCategory.FiscalSat, ["sat", "nfc-e", "nfce", "sat / nfc-e"]),
        (DeviceCategory.Pos, ["pdv", "pdvs", "caixa", "caixas"]),
        (DeviceCategory.Recorder, ["dvr", "nvr", "gravador"]),
        (DeviceCategory.TimeClock, ["relogio de ponto", "relogio", "ponto"]),
        (DeviceCategory.AccessControl, ["controle de acesso", "catraca"]),
        (DeviceCategory.TemperatureSensor, ["sensor de temperatura", "sensor", "temperatura"]),
        (DeviceCategory.Radio, ["radio", "radios", "enlace", "enlaces"]),
        (DeviceCategory.Pbx, ["pabx", "central telefonica", "centrais telefonicas"]),
        (DeviceCategory.Storage, ["storage", "nas"]),
        (DeviceCategory.Other, ["outro", "outros", "other"]),
    ];

    /// <summary>Texto sem acentos, minúsculo, espaços simples.</summary>
    public static string Normalize(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var d = s.Trim().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var ch in d)
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(char.ToLowerInvariant(ch));
        return string.Join(' ', sb.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    private static string HeaderKey(string h)
    {
        var n = Normalize(h);
        var cut = n.IndexOfAny(['(', '*']);
        return (cut >= 0 ? n[..cut] : n).Trim();
    }

    /// <summary>Tipo escrito na planilha → categoria. Aceita o rótulo da tela, o singular e os nomes dados pela empresa.</summary>
    public static DeviceCategory? ParseCategory(string? text, IReadOnlyDictionary<DeviceCategory, string>? customLabels = null)
    {
        var n = Normalize(text);
        if (n.Length == 0) return null;
        if (customLabels is not null)
            foreach (var (cat, label) in customLabels)
                if (Normalize(label) == n) return cat;
        foreach (var cat in Enum.GetValues<DeviceCategory>())
        {
            if (Normalize(cat.ToString()) == n || Normalize(CategoryInfo.Label(cat)) == n) return cat;
            if (CategoryInfo.Label(cat).Split('/').Any(p => Normalize(p) == n)) return cat;
        }
        foreach (var (cat, names) in CategoryAliases)
            if (names.Contains(n)) return cat;
        return null;
    }

    /// <summary>Sim/Não. Vazio = não. null = valor não reconhecido.</summary>
    public static bool? ParseBool(string? text) => Normalize(text) switch
    {
        "" or "nao" or "n" or "no" or "0" or "false" or "falso" or "-" => false,
        "sim" or "s" or "yes" or "y" or "x" or "1" or "true" or "verdadeiro" => true,
        _ => null,
    };

    /// <summary>
    /// Interpreta a tabela lida do arquivo. A primeira linha não vazia é o cabeçalho (precisa ter Nome e IP).
    /// Retorna erro geral (cabeçalho ausente, planilha vazia, linhas demais) ou as linhas, cada uma com seus erros.
    /// </summary>
    public static (List<DeviceImportRow> Rows, string? Error) Parse(IReadOnlyList<IReadOnlyList<string>> table,
        IReadOnlyDictionary<DeviceCategory, string>? customLabels = null)
    {
        var headerIdx = -1;
        for (var i = 0; i < table.Count; i++)
            if (table[i].Any(c => !string.IsNullOrWhiteSpace(c))) { headerIdx = i; break; }
        if (headerIdx < 0) return ([], "A planilha está vazia.");

        var map = new Dictionary<Col, int>();
        var header = table[headerIdx];
        for (var c = 0; c < header.Count; c++)
        {
            var key = HeaderKey(header[c]);
            foreach (var (col, names) in HeaderNames)
                if (!map.ContainsKey(col) && names.Contains(key)) { map[col] = c; break; }
        }
        if (!map.ContainsKey(Col.Name) || !map.ContainsKey(Col.Ip))
            return ([], "Não encontrei as colunas \"Nome\" e \"IP ou endereço\" na primeira linha. Use a planilha modelo.");

        var rows = new List<DeviceImportRow>();
        for (var i = headerIdx + 1; i < table.Count; i++)
        {
            var r = table[i];
            if (r.All(string.IsNullOrWhiteSpace)) continue;
            if (rows.Count >= MaxRows) return ([], $"A planilha tem mais de {MaxRows} equipamentos. Divida em arquivos menores.");
            string Get(Col col) => map.TryGetValue(col, out var idx) && idx < r.Count ? (r[idx] ?? "").Trim() : "";
            rows.Add(ParseRow(i + 1, Get, map.ContainsKey(Col.Category), customLabels));
        }
        if (rows.Count == 0) return ([], "A planilha não tem nenhum equipamento abaixo do cabeçalho.");
        return (rows, null);
    }

    private static DeviceImportRow ParseRow(int line, Func<Col, string> get, bool hasCategoryColumn,
        IReadOnlyDictionary<DeviceCategory, string>? customLabels)
    {
        var errors = new List<string>();
        var site = get(Col.Site);
        var name = get(Col.Name);
        var ip = get(Col.Ip);
        if (site.Length == 0) errors.Add("Informe a filial.");
        else if (site.Length > 200) errors.Add("Nome da filial muito longo.");
        if (name.Length == 0) errors.Add("Informe o nome.");
        else if (name.Length > 200) errors.Add("Nome muito longo.");
        if (ip.Length == 0) errors.Add("Informe o IP ou endereço.");
        else if (!HostValidation.IsValidTarget(ip)) errors.Add($"IP ou endereço inválido: \"{ip}\".");

        DeviceCategory? cat = null;
        var catText = get(Col.Category);
        if (!hasCategoryColumn || catText.Length == 0) errors.Add("Informe o tipo (veja a aba Tipos da planilha modelo).");
        else if ((cat = ParseCategory(catText, customLabels)) is null) errors.Add($"Tipo não reconhecido: \"{catText}\".");

        bool Bool(Col col, string label)
        {
            var v = ParseBool(get(col));
            if (v is null) errors.Add($"\"{label}\" deve ser Sim ou Não (veio \"{get(col)}\").");
            return v ?? false;
        }
        var critical = Bool(Col.Critical, "Avisar quando cair");
        var snmp = Bool(Col.Snmp, "SNMP");
        var resources = Bool(Col.Resources, "Monitorar CPU/memória/disco");
        var mayBeOff = Bool(Col.MayBeOff, "Pode ficar desligado");

        int? port = null;
        var portText = get(Col.Port);
        if (portText.Length > 0)
        {
            if (int.TryParse(portText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var p) && p is >= 1 and <= 65535) port = p;
            else errors.Add($"Porta TCP inválida: \"{portText}\" (use um número de 1 a 65535).");
        }

        var community = get(Col.Community);
        if (community.Length > 100) errors.Add("Comunidade SNMP muito longa.");
        if (resources) snmp = true; // CPU/memória/disco é lido por SNMP
        if (cat == DeviceCategory.Link) mayBeOff = false; // link nunca é "pode ficar desligado"
        var sector = get(Col.Sector);

        return new DeviceImportRow(line, site, name, ip, cat, sector.Length == 0 ? null : sector, critical, port, snmp,
            snmp ? (community.Length == 0 ? "public" : community) : null,
            resources, mayBeOff || cat == DeviceCategory.Notebook, errors);
    }
}
