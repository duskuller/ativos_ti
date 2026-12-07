namespace NetMap.Shared;

/// <summary>Estado de um equipamento.</summary>
public enum DeviceStatus
{
    Unknown = 0,
    /// <summary>Respondendo normalmente (verde).</summary>
    Up = 1,
    /// <summary>Responde, mas com problema: impressora com erro, link lento/com perda (amarelo).</summary>
    Degraded = 2,
    /// <summary>Não responde (vermelho).</summary>
    Down = 3,
    /// <summary>Sem acesso porque o link da unidade está fora (cinza). Calculado no servidor.</summary>
    Unreachable = 4,
}

/// <summary>Estado consolidado de uma unidade.</summary>
public enum SiteStatus
{
    Unknown = 0,
    Ok = 1,
    Warning = 2,
    LinkDown = 3,
}

/// <summary>Papel de um link (operadora) na unidade.</summary>
public enum LinkRole
{
    Primary = 0,
    Backup = 1,
}

public enum DeviceCategory
{
    Link = 0,
    Firewall = 1,
    Switch = 2,
    Printer = 3,
    IpPhone = 4,
    AccessPoint = 5,
    Camera = 6,
    Server = 7,
    Other = 8,
    // Acrescentadas depois (valores novos sempre no fim; agentes antigos recebem "Other").
    Desktop = 9,
    Scale = 10,
    BarcodeReader = 11,
    Tv = 12,
    Ups = 13,
    FiscalSat = 14,
    Pos = 15,
    Recorder = 16,
    TimeClock = 17,
    AccessControl = 18,
    TemperatureSensor = 19,
    Radio = 20,
    Pbx = 21,
    Storage = 22,
    Notebook = 23,
}

public enum CheckMethod
{
    /// <summary>Ping; se falhar e houver porta TCP, tenta a porta.</summary>
    Auto = 0,
    Icmp = 1,
    Tcp = 2,
}

public static class CategoryInfo
{
    /// <summary>Ordem de exibição dos tipos no painel e nas configurações.</summary>
    public static readonly DeviceCategory[] DisplayOrder =
    [
        DeviceCategory.Link, DeviceCategory.Firewall, DeviceCategory.Switch, DeviceCategory.AccessPoint, DeviceCategory.Radio,
        DeviceCategory.Ups, DeviceCategory.Pos, DeviceCategory.FiscalSat, DeviceCategory.Printer, DeviceCategory.IpPhone,
        DeviceCategory.Pbx, DeviceCategory.Camera, DeviceCategory.Recorder, DeviceCategory.Desktop, DeviceCategory.Notebook, DeviceCategory.Server,
        DeviceCategory.Storage, DeviceCategory.Tv, DeviceCategory.Scale, DeviceCategory.BarcodeReader,
        DeviceCategory.TimeClock, DeviceCategory.AccessControl, DeviceCategory.TemperatureSensor, DeviceCategory.Other,
    ];

    public static string Label(DeviceCategory c) => c switch
    {
        DeviceCategory.Link => "Links",
        DeviceCategory.Firewall => "Firewalls / Roteadores",
        DeviceCategory.Switch => "Switches",
        DeviceCategory.Printer => "Impressoras",
        DeviceCategory.IpPhone => "Telefones IP",
        DeviceCategory.AccessPoint => "Antenas / Wi-Fi",
        DeviceCategory.Camera => "Câmeras IP",
        DeviceCategory.Server => "Servidores",
        DeviceCategory.Desktop => "Desktops",
        DeviceCategory.Notebook => "Notebooks",
        DeviceCategory.Scale => "Balanças",
        DeviceCategory.BarcodeReader => "Leitores de código de barras",
        DeviceCategory.Tv => "TVs",
        DeviceCategory.Ups => "Nobreaks",
        DeviceCategory.FiscalSat => "SAT / NFC-e",
        DeviceCategory.Pos => "PDVs / Caixas",
        DeviceCategory.Recorder => "DVR / NVR",
        DeviceCategory.TimeClock => "Relógios de ponto",
        DeviceCategory.AccessControl => "Controle de acesso",
        DeviceCategory.TemperatureSensor => "Sensores de temperatura",
        DeviceCategory.Radio => "Rádios / enlaces",
        DeviceCategory.Pbx => "Centrais telefônicas (PABX)",
        DeviceCategory.Storage => "Storage / NAS",
        _ => "Outros",
    };

    /// <summary>Nome do ícone usado pelo frontend.</summary>
    public static string Icon(DeviceCategory c) => c switch
    {
        DeviceCategory.Link => "link",
        DeviceCategory.Firewall => "shield",
        DeviceCategory.Switch => "switch",
        DeviceCategory.Printer => "printer",
        DeviceCategory.IpPhone => "phone",
        DeviceCategory.AccessPoint => "wifi",
        DeviceCategory.Camera => "camera",
        DeviceCategory.Server => "server",
        DeviceCategory.Desktop => "desktop",
        DeviceCategory.Notebook => "laptop",
        DeviceCategory.Scale => "scale",
        DeviceCategory.BarcodeReader => "barcode",
        DeviceCategory.Tv => "tv",
        DeviceCategory.Ups => "battery",
        DeviceCategory.FiscalSat => "receipt",
        DeviceCategory.Pos => "pos",
        DeviceCategory.Recorder => "recorder",
        DeviceCategory.TimeClock => "clock",
        DeviceCategory.AccessControl => "door",
        DeviceCategory.TemperatureSensor => "thermometer",
        DeviceCategory.Radio => "antenna",
        DeviceCategory.Pbx => "pbx",
        DeviceCategory.Storage => "database",
        _ => "box",
    };

    /// <summary>Tipos que a primeira versão do agente conhece; os demais vão como "Other" para não quebrar agentes antigos.</summary>
    public static DeviceCategory ForAgent(DeviceCategory c) => c <= DeviceCategory.Other ? c : DeviceCategory.Other;

    /// <summary>Porta TCP sugerida para equipamentos que bloqueiam ping.</summary>
    public static int? DefaultTcpPort(DeviceCategory c) => c switch
    {
        DeviceCategory.Printer => 9100,
        DeviceCategory.IpPhone => 5060,
        DeviceCategory.Switch => 22,
        DeviceCategory.Firewall => 443,
        DeviceCategory.AccessPoint => 443,
        DeviceCategory.Camera => 554,
        DeviceCategory.Recorder => 554,
        DeviceCategory.Pbx => 5060,
        DeviceCategory.Storage => 445,
        _ => null,
    };

    /// <summary>Ícones que um grupo personalizado pode usar.</summary>
    public static readonly string[] GroupIcons =
        ["box", "tag", "cpu", "plug", "monitor", "desktop", "laptop", "tv", "scale", "barcode", "camera", "phone", "printer", "wifi", "server", "shield", "switch", "link", "card", "lock", "speaker", "battery", "receipt", "pos", "recorder", "clock", "door", "thermometer", "antenna", "pbx", "database"];
}
