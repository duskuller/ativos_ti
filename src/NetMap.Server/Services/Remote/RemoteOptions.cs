using System.Net;

namespace NetMap.Server.Services;

/// <summary>Seção "Remote" do appsettings (escrita pelo deploy/remoto/install-meshcentral.ps1).</summary>
public sealed class RemoteOptions
{
    public bool Enabled { get; set; }
    /// <summary>Endereço do MeshCentral que navegadores e PCs usam (ex.: https://servidor:4430).</summary>
    public string? PublicUrl { get; set; }
    /// <summary>Endereço que o servidor do Ativos TI usa para falar com o MeshCentral.</summary>
    public string InternalUrl { get; set; } = "wss://127.0.0.1:4430";
    /// <summary>loginCookieEncryptionKey do MeshCentral (80 bytes em hex).</summary>
    public string? LoginKeyHex { get; set; }
    public string ServiceUser { get; set; } = "ativosti-svc";

    public byte[] Key => Convert.FromHexString(LoginKeyHex ?? "");

    /// <summary>Certificado próprio do MeshCentral só é aceito quando ele roda na mesma máquina.</summary>
    public bool TrustAnyCertificate =>
        Uri.TryCreate(InternalUrl, UriKind.Absolute, out var u)
        && (u.IsLoopback || (IPAddress.TryParse(u.Host.Trim('[', ']'), out var ip) && IPAddress.IsLoopback(ip)));

    public bool IsUsable(out string? motivo)
    {
        motivo = null;
        if (!Enabled) { motivo = "Acesso remoto desligado (Remote:Enabled)."; return false; }
        if (!Uri.TryCreate(PublicUrl, UriKind.Absolute, out var p) || p.Scheme is not ("https" or "http"))
        { motivo = "Remote:PublicUrl ausente ou inválida."; return false; }
        if (!Uri.TryCreate(InternalUrl, UriKind.Absolute, out var i) || i.Scheme is not ("wss" or "ws"))
        { motivo = "Remote:InternalUrl inválida (use wss://...)."; return false; }
        try { if (Key.Length != 80) { motivo = "Remote:LoginKeyHex inválida (precisa ter 160 caracteres hex)."; return false; } }
        catch (FormatException) { motivo = "Remote:LoginKeyHex inválida (precisa ter 160 caracteres hex)."; return false; }
        return true;
    }
}
