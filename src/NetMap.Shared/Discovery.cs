using System.Net;
using System.Net.Sockets;

namespace NetMap.Shared;

/// <summary>Regras da varredura de rede (scan): faixa de IPs e sugestão de tipo pelo que o equipamento responde.</summary>
public static class Discovery
{
    /// <summary>Portas testadas por padrão (rápidas e que ajudam a adivinhar o tipo).</summary>
    public static readonly int[] DefaultPorts = [22, 23, 80, 443, 445, 554, 3389, 5060, 8080, 9100, 515, 631, 37777, 8000];

    public const int MaxHosts = 1024;

    /// <summary>"10.2.1.0/24", "10.2.1.15" ou "10.2.1.10-10.2.1.50" → lista de IPv4 (sem rede/broadcast em faixas CIDR).</summary>
    public static bool TryExpand(string? target, out List<IPAddress> ips, out string? error)
    {
        ips = [];
        error = null;
        var t = (target ?? "").Trim();
        if (t.Length == 0) { error = "Informe a faixa de rede (ex.: 10.2.1.0/24) ou um IP."; return false; }

        if (t.Contains('-'))
        {
            var parts = t.Split('-', 2, StringSplitOptions.TrimEntries);
            if (!TryV4(parts[0], out var a) || !TryV4(parts[1], out var b) || b < a) { error = "Faixa inválida. Use 10.2.1.10-10.2.1.50."; return false; }
            // Contas em long: com uint, "x.x.x.250-255.255.255.255" estourava (x++ voltava a 0) e o laço não terminava.
            if ((long)b - a + 1 > MaxHosts) { error = $"Faixa grande demais (máximo {MaxHosts} endereços)."; return false; }
            for (long x = a; x <= b; x++) ips.Add(ToIp((uint)x));
            return true;
        }

        var slash = t.Split('/', 2);
        if (!TryV4(slash[0], out var baseIp)) { error = "IP inválido. Use, por exemplo, 10.2.1.0/24."; return false; }
        if (slash.Length == 1) { ips.Add(ToIp(baseIp)); return true; }
        if (!int.TryParse(slash[1], out var prefix) || prefix < 0 || prefix > 32) { error = "Máscara inválida. Use /24, /23 ou /22."; return false; }
        var size = 1L << (32 - prefix);
        if (size > MaxHosts + 2) { error = $"Faixa grande demais (máximo /22, {MaxHosts} endereços)."; return false; }
        var net = baseIp & (uint)(0xFFFFFFFFL << (32 - prefix));
        long first = size > 2 ? net + 1L : net;
        long last = size > 2 ? net + size - 2 : net + size - 1;
        for (var x = first; x <= last; x++) ips.Add(ToIp((uint)x));
        return true;
    }

    private static bool TryV4(string s, out uint value)
    {
        value = 0;
        if (!HostValidation.IsValidTarget(s) || !IPAddress.TryParse(s, out var ip) || ip.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = ip.GetAddressBytes();
        value = ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3];
        return true;
    }

    private static IPAddress ToIp(uint v) => new([(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v]);

    /// <summary>Sugere o tipo pelo que respondeu. É só uma sugestão: a pessoa confirma antes de adicionar.</summary>
    public static DeviceCategory Suggest(IReadOnlyCollection<int> openPorts, string? sysDescr, string? hostname)
    {
        var text = ((sysDescr ?? "") + " " + (hostname ?? "")).ToLowerInvariant();
        bool Has(params string[] w) => w.Any(text.Contains);
        bool Port(params int[] p) => p.Any(openPorts.Contains);

        if (Has("ups", "smart-ups", "nobreak", "no-break", "apc web", "sms ", "eaton", "upsman"))
            return DeviceCategory.Ups;
        if (Has("nvr", "dvr", "network video recorder"))
            return DeviceCategory.Recorder;
        if (Has("synology", "qnap", "diskstation", "nas", "truenas", "netapp"))
            return DeviceCategory.Storage;
        if (Has("asterisk", "freepbx", "3cx", "pabx", "issabel", "elastix"))
            return DeviceCategory.Pbx;
        if (Has("sat ", "sat-", "nfce", "nfc-e", "dimep sat", "tanca sat"))
            return DeviceCategory.FiscalSat;
        if (Has("relogio", "relógio", "rep-", "henry", "dimep", "control id", "controlid"))
            return DeviceCategory.TimeClock;
        if (Has("airmax", "airos", "nanostation", "litebeam", "powerbeam", "mimosa", "cambium", "radio"))
            return DeviceCategory.Radio;
        if (Has("pdv", "caixa", "checkout"))
            return DeviceCategory.Pos;
        if (Has("printer", "laserjet", "ricoh", "kyocera", "lexmark", "brother", "xerox", "epson", "impressora") || Port(9100, 515, 631))
            return DeviceCategory.Printer;
        if (Has("yealink", "grandstream", "polycom", "voip", "sip phone", "ramal") || Port(5060))
            return DeviceCategory.IpPhone;
        if (Has("hikvision", "dahua", "camera", "câmera", "dvr", "nvr", "ipcam") || Port(554, 37777, 8000))
            return DeviceCategory.Camera;
        if (Has("fortigate", "pfsense", "opnsense", "mikrotik", "routeros", "sophos", "firewall"))
            return DeviceCategory.Firewall;
        if (Has("switch", "catalyst", "procurve", "aruba", "comware", "huawei", "tp-link", "d-link", "jetstream"))
            return DeviceCategory.Switch;
        if (Has("unifi", "access point", "ubiquiti", "wap", "wlan"))
            return DeviceCategory.AccessPoint;
        if (Has("balança", "balanca", "toledo", "filizola", "urano"))
            return DeviceCategory.Scale;
        if (Has("smart tv", "tizen", "webos", "android tv", "bravia"))
            return DeviceCategory.Tv;
        if (Has("windows server", "linux", "vmware", "esxi") && Port(22, 443) && !Port(3389))
            return DeviceCategory.Server;
        if (Has("windows") || Port(3389) || (Port(445) && !Port(9100)))
            return DeviceCategory.Desktop;
        return DeviceCategory.Other;
    }
}
