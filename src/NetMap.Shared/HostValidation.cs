using System.Net;
using System.Net.Sockets;

namespace NetMap.Shared;

/// <summary>Valida o endereço de um equipamento: IPv4 completo, IPv6 ou nome de host (ex.: impressora01.empresa.local).</summary>
public static class HostValidation
{
    public static bool IsValidTarget(string? value)
    {
        var v = value?.Trim();
        if (string.IsNullOrEmpty(v) || v.Length > 253) return false;

        // Só dígitos e pontos: precisa ser um IPv4 completo (rejeita "10.0.0.999" e "10.1").
        if (v.All(c => char.IsAsciiDigit(c) || c == '.'))
        {
            var parts = v.Split('.');
            return parts.Length == 4 && parts.All(p => p.Length is > 0 and <= 3 && int.Parse(p) <= 255);
        }
        if (v.Contains(':')) return IPAddress.TryParse(v, out var ip6) && ip6.AddressFamily == AddressFamily.InterNetworkV6;

        // Nome de host: rótulos com letras, dígitos e hífen; o último rótulo não pode ser só números.
        if (Uri.CheckHostName(v) != UriHostNameType.Dns) return false;
        var last = v.TrimEnd('.').Split('.')[^1];
        return last.Any(char.IsAsciiLetter);
    }
}
