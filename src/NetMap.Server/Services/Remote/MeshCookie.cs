using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NetMap.Server.Services;

/// <summary>
/// Cookie no formato do MeshCentral (meshcentral.js encodeCookie/decodeCookieAESGCM, v1.3.2):
/// JSON + "time" (segundos Unix), AES-256-GCM com os 32 primeiros bytes da chave,
/// saída iv(12) | tag(16) | cifrado em base64 trocando '+' por '@' e '/' por '$'.
/// </summary>
public static class MeshCookie
{
    public static string Encode(IDictionary<string, object?> payload, byte[] key, DateTimeOffset now)
    {
        if (key.Length < 32) throw new ArgumentException("Chave do MeshCentral curta demais.", nameof(key));
        var o = new Dictionary<string, object?>(payload) { ["time"] = now.ToUnixTimeSeconds() };
        var plain = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(o));
        var iv = RandomNumberGenerator.GetBytes(12);
        var tag = new byte[16];
        var crypted = new byte[plain.Length];
        using (var aes = new AesGcm(key.AsSpan(0, 32), 16)) aes.Encrypt(iv, plain, crypted, tag);
        var all = new byte[12 + 16 + crypted.Length];
        iv.CopyTo(all, 0); tag.CopyTo(all, 12); crypted.CopyTo(all, 28);
        return Convert.ToBase64String(all).Replace('+', '@').Replace('/', '$');
    }

    /// <summary>Só para testes/diagnóstico: devolve o JSON ou null se a chave não confere.</summary>
    public static JsonObject? Decode(string cookie, byte[] key)
    {
        try
        {
            var all = Convert.FromBase64String(cookie.Replace('@', '+').Replace('$', '/'));
            if (all.Length < 29) return null;
            var plain = new byte[all.Length - 28];
            using (var aes = new AesGcm(key.AsSpan(0, 32), 16)) aes.Decrypt(all.AsSpan(0, 12), all.AsSpan(28), all.AsSpan(12, 16), plain);
            return JsonNode.Parse(plain) as JsonObject;
        }
        catch (Exception e) when (e is FormatException or CryptographicException or JsonException or ArgumentException) { return null; }
    }
}
