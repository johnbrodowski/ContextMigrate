using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Playwright;

namespace ContextMigrate.Core.Transports;

/// <summary>
/// Harvests session credentials (cookies + exact User-Agent + optional provider page-tokens) from a
/// logged-in Playwright session and persists them so the API transport can run later with <b>no live
/// browser</b>. One file per provider under <c>creds/</c>, DPAPI-encrypted on Windows (CurrentUser).
/// </summary>
public sealed class SessionCredentialStore
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = false };
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("ContextMigrate.SessionCredentials.v1");
    private readonly string _dir;

    public SessionCredentialStore(string? directory = null)
        => _dir = directory ?? Path.Combine(AppContext.BaseDirectory, "creds");

    /// <summary>
    /// Lifts cookies + User-Agent (and optional scraped tokens) from a live context/page and saves them.
    /// Call whenever a Playwright session is healthy so the API path always has fresh credentials.
    /// </summary>
    public async Task<SessionCredentials> HarvestAsync(
        string provider,
        IBrowserContext context,
        IPage page,
        Func<IPage, Task<IReadOnlyDictionary<string, string>>>? scrapeTokens = null,
        string session = DefaultSession)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(provider);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(page);

        var raw = await context.CookiesAsync();
        var cookies = raw.Select(c => new HarvestedCookie(c.Name, c.Value, c.Domain, c.Path)).ToList();
        var ua = await page.EvaluateAsync<string>("() => navigator.userAgent") ?? string.Empty;
        var tokens = scrapeTokens is null ? null : await scrapeTokens(page);

        var creds = new SessionCredentials(
            provider.ToLowerInvariant(), cookies, ua, DateTimeOffset.UtcNow, tokens);
        Save(creds, session);
        return creds;
    }

    /// <summary>The session used when a caller doesn't name one. Stored as the legacy
    /// <c>{provider}.creds</c> filename so pre-multi-session credential files keep working.</summary>
    public const string DefaultSession = "default";

    public void Save(SessionCredentials creds, string session = DefaultSession)
    {
        ArgumentNullException.ThrowIfNull(creds);
        Directory.CreateDirectory(_dir);
        var json = JsonSerializer.SerializeToUtf8Bytes(creds, JsonOpts);
        File.WriteAllBytes(PathFor(creds.Provider, session), Protect(json));
        SetActiveSession(creds.Provider, session); // a freshly harvested session becomes the active one
    }

    public SessionCredentials? Load(string provider, string session = DefaultSession)
    {
        var path = PathFor(provider, session);
        if (!File.Exists(path)) return null;
        try
        {
            var json = Unprotect(File.ReadAllBytes(path));
            return JsonSerializer.Deserialize<SessionCredentials>(json, JsonOpts);
        }
        catch
        {
            return null; // corrupt or undecryptable (e.g. different user) — treat as absent; re-harvest.
        }
    }

    /// <summary>Loads the credentials for the provider's currently-active session.</summary>
    public SessionCredentials? LoadActive(string provider) => Load(provider, GetActiveSession(provider));

    public bool Has(string provider, string session = DefaultSession) => File.Exists(PathFor(provider, session));

    /// <summary>All stored session names for a provider (newest-active first is not guaranteed; sorted).
    /// The legacy <c>{provider}.creds</c> file surfaces as <see cref="DefaultSession"/>.</summary>
    public IReadOnlyList<string> ListSessions(string provider)
    {
        var p = provider.ToLowerInvariant();
        if (!Directory.Exists(_dir)) return [];
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        if (File.Exists(Path.Combine(_dir, $"{p}.creds"))) names.Add(DefaultSession);
        foreach (var f in Directory.EnumerateFiles(_dir, $"{p}.*.creds"))
        {
            var stem = Path.GetFileName(f)[..^".creds".Length]; // "{p}.{session}"
            var session = stem[(p.Length + 1)..];
            if (session.Length > 0) names.Add(session);
        }
        return [.. names];
    }

    public void Delete(string provider, string session)
    {
        var path = PathFor(provider, session);
        if (File.Exists(path)) File.Delete(path);
        if (string.Equals(GetActiveSession(provider), session, StringComparison.OrdinalIgnoreCase))
        {
            // Point active at whatever remains (else fall back to default).
            var remaining = ListSessions(provider).FirstOrDefault() ?? DefaultSession;
            SetActiveSession(provider, remaining);
        }
    }

    /// <summary>The active session name for a provider (defaults to <see cref="DefaultSession"/>).</summary>
    public string GetActiveSession(string provider)
        => ReadActiveMap().TryGetValue(provider.ToLowerInvariant(), out var s) ? s : DefaultSession;

    public void SetActiveSession(string provider, string session)
    {
        var map = ReadActiveMap();
        map[provider.ToLowerInvariant()] = Sanitize(session);
        File.WriteAllBytes(ActiveMapPath, JsonSerializer.SerializeToUtf8Bytes(map, JsonOpts));
    }

    private string ActiveMapPath => Path.Combine(_dir, "active-sessions.json");

    private Dictionary<string, string> ReadActiveMap()
    {
        try
        {
            if (File.Exists(ActiveMapPath))
                return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllBytes(ActiveMapPath), JsonOpts)
                       ?? new();
        }
        catch { /* corrupt map — start fresh */ }
        return new();
    }

    private string PathFor(string provider, string session)
    {
        var p = provider.ToLowerInvariant();
        var s = Sanitize(session);
        // The default session keeps the legacy single-file name for backward compatibility.
        return Path.Combine(_dir, s == DefaultSession ? $"{p}.creds" : $"{p}.{s}.creds");
    }

    /// <summary>Reduces a user-supplied session name to a safe filename segment (no dots/separators).</summary>
    private static string Sanitize(string session)
    {
        if (string.IsNullOrWhiteSpace(session)) return DefaultSession;
        var cleaned = new string(session.Trim().Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray());
        return cleaned.Length == 0 ? DefaultSession : cleaned;
    }

    // At-rest protection: DPAPI (CurrentUser) on Windows; raw bytes elsewhere (non-Windows dev/CI only).
    private static byte[] Protect(byte[] data) =>
        OperatingSystem.IsWindows()
            ? ProtectedData.Protect(data, Entropy, DataProtectionScope.CurrentUser)
            : data;

    private static byte[] Unprotect(byte[] data) =>
        OperatingSystem.IsWindows()
            ? ProtectedData.Unprotect(data, Entropy, DataProtectionScope.CurrentUser)
            : data;
}
