using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using NetMap.Shared;

namespace NetMap.Agent.Server;

public interface IServerClient
{
    Task<AgentConfig> GetConfigAsync(CancellationToken ct);
    Task SendReportAsync(AgentReport report, CancellationToken ct);

    /// <summary>POST /api/agent/scans/{id} — resultado parcial ou final de uma varredura de rede.</summary>
    Task SendScanReportAsync(Guid scanId, ScanReport report, CancellationToken ct);

    /// <summary>Lista de portas dos equipamentos (servidor 1.1.18+; servidor antigo responde 404).</summary>
    Task SendInterfacesAsync(InterfaceReport report, CancellationToken ct) => Task.CompletedTask;
}

/// <summary>HTTP com o servidor NetMap (cabeçalho X-Agent-Key).</summary>
public sealed class ServerClient : IServerClient, IDisposable
{
    private readonly HttpClient? _http;
    private readonly string? _configError;

    public ServerClient(IOptions<AgentOptions> options)
    {
        var o = options.Value;
        if (!Uri.TryCreate(o.ServerUrl?.TrimEnd('/') + "/", UriKind.Absolute, out var baseUri)
            || baseUri.Scheme is not ("http" or "https"))
        {
            _configError = "Agent:ServerUrl não configurado ou inválido no appsettings.json";
            return;
        }
        if (string.IsNullOrWhiteSpace(o.Key))
        {
            _configError = "Agent:Key (chave do agente) não configurada no appsettings.json";
            return;
        }

        // Sem redirecionamento automático: o .NET reenviaria o cabeçalho X-Agent-Key para outro endereço.
        var handler = new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5), AllowAutoRedirect = false };
        if (o.IgnoreTlsErrors)
            handler.SslOptions.RemoteCertificateValidationCallback = (_, _, _, _) => true;

        _http = new HttpClient(handler) { BaseAddress = baseUri, Timeout = TimeSpan.FromSeconds(15) };
        _http.DefaultRequestHeaders.Add("X-Agent-Key", o.Key);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"AtivosTI-Agente/{AgentVersion.Current}");
    }

    public async Task<AgentConfig> GetConfigAsync(CancellationToken ct)
    {
        var http = Http();
        using var resp = await http.GetAsync("api/agent/config", ct);
        Ensure(resp);
        return await resp.Content.ReadFromJsonAsync<AgentConfig>(JsonDefaults.Options, ct)
               ?? throw new InvalidOperationException("Servidor devolveu configuração vazia");
    }

    public Task SendReportAsync(AgentReport report, CancellationToken ct) => PostJsonAsync("api/agent/report", report, ct);

    public Task SendInterfacesAsync(InterfaceReport report, CancellationToken ct) => PostJsonAsync("api/agent/interfaces", report, ct);

    public Task SendScanReportAsync(Guid scanId, ScanReport report, CancellationToken ct) =>
        PostJsonAsync($"api/agent/scans/{scanId:D}", report, ct);

    private async Task PostJsonAsync<T>(string path, T body, CancellationToken ct)
    {
        var http = Http();
        // Serializa antes para enviar com Content-Length (alguns proxies/IIS antigos não gostam de chunked).
        using var content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(body, JsonDefaults.Options));
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        using var resp = await http.PostAsync(path, content, ct);
        Ensure(resp);
    }

    private HttpClient Http() => _http ?? throw new InvalidOperationException(_configError);

    private static void Ensure(HttpResponseMessage resp)
    {
        if (resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new HttpRequestException($"Servidor recusou a chave do agente (HTTP {(int)resp.StatusCode})", null, resp.StatusCode);
        resp.EnsureSuccessStatusCode();
    }

    public void Dispose() => _http?.Dispose();
}
