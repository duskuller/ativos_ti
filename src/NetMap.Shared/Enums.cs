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
    public static string Label(DeviceCategory c) => c switch
    {
        DeviceCategory.Link => "Links",
        DeviceCategory.Firewall => "Firewalls / Roteadores",
        DeviceCategory.Switch => "Switches",
        DeviceCategory.Printer => "Impressoras",
        DeviceCategory.IpPhone => "Telefones IP",
        DeviceCategory.AccessPoint => "Access Points",
        DeviceCategory.Camera => "Câmeras",
        DeviceCategory.Server => "Servidores",
        _ => "Outros",
    };

    /// <summary>Porta TCP sugerida para equipamentos que bloqueiam ping.</summary>
    public static int? DefaultTcpPort(DeviceCategory c) => c switch
    {
        DeviceCategory.Printer => 9100,
        DeviceCategory.IpPhone => 5060,
        DeviceCategory.Switch => 22,
        DeviceCategory.Firewall => 443,
        DeviceCategory.AccessPoint => 443,
        DeviceCategory.Camera => 554,
        _ => null,
    };
}
