using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace ContextMigrate.Core.Transports.Api;

/// <summary>
/// Client for the standalone ProxyPool app's control API (see ProxyControlApi in the ProxyPool repo).
/// Lets ContextMigrate ask for a concrete proxy filtered by anonymity, exclude ones it has already
/// burned, and report a proxy as failed so the pool rotates away from it.
///
/// Base host:port comes from the <c>CONTEXTMIGRATE_PROXY_API</c> env var (default <c>127.0.0.1:8899</c>).
/// A transport failure (ProxyPool app not running) surfaces as an exception so callers can refuse to
/// connect rather than silently falling back to a direct connection.
/// </summary>
public sealed class ProxyPoolControl : IDisposable
{
    private readonly HttpClient _http;

    /// <summary>The control API base URL, e.g. <c>http://127.0.0.1:8899</c>.</summary>
    public string BaseUrl { get; }

    public ProxyPoolControl()
    {
        var endpoint = Environment.GetEnvironmentVariable("CONTEXTMIGRATE_PROXY_API")?.Trim();
        if (string.IsNullOrEmpty(endpoint)) endpoint = "127.0.0.1:8899";
        BaseUrl = $"http://{endpoint}";
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
    }

    /// <summary>
    /// Asks the pool for a healthy proxy of the given anonymity (<c>mixed</c>|<c>anon</c>|<c>nonanon</c>),
    /// skipping any address in <paramref name="exclude"/>. Returns null when none match; throws when the
    /// ProxyPool app is unreachable.
    /// </summary>
    public async Task<ProxyChoice?> GetProxyAsync(string anon, IEnumerable<string> exclude, CancellationToken ct = default)
    {
        var query = $"anon={Uri.EscapeDataString(anon)}";
        var ex = string.Join(",", exclude);
        if (ex.Length > 0) query += $"&exclude={Uri.EscapeDataString(ex)}";
        // Fallback for environments where SOCKS upstreams won't carry duck.ai's HTTPS: restrict to
        // HTTP/HTTPS-CONNECT proxies. Off by default (SOCKS works on .NET 10); flip the env var to enable.
        var httpsOnly = Environment.GetEnvironmentVariable("CONTEXTMIGRATE_PROXY_HTTPSONLY")?.Trim();
        if (httpsOnly is "1" || string.Equals(httpsOnly, "true", StringComparison.OrdinalIgnoreCase))
            query += "&httpsonly=1";

        using var resp = await _http.GetAsync($"{BaseUrl}/proxy?{query}", ct);
        if (resp.StatusCode == System.Net.HttpStatusCode.NotFound) return null; // no proxy matched
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadFromJsonAsync<ProxyChoice>(ct);
    }

    /// <summary>Reports a proxy address as failed so the pool deprioritises/rotates away from it.</summary>
    public async Task ReportFailureAsync(string address, CancellationToken ct = default)
    {
        using var resp = await _http.PostAsJsonAsync($"{BaseUrl}/report-failure", new { address }, ct);
        resp.EnsureSuccessStatusCode();
    }

    public void Dispose() => _http.Dispose();
}

/// <summary>One proxy returned by the control API. <see cref="Address"/> is scheme-qualified
/// (e.g. <c>socks5://1.2.3.4:1080</c>) and can be passed straight to <c>new WebProxy(Address)</c>.</summary>
public sealed class ProxyChoice
{
    [JsonPropertyName("address")] public string Address { get; set; } = "";
    [JsonPropertyName("host")] public string Host { get; set; } = "";
    [JsonPropertyName("port")] public int Port { get; set; }
    [JsonPropertyName("type")] public string Type { get; set; } = "";
    [JsonPropertyName("anonymity")] public string Anonymity { get; set; } = "";
}
