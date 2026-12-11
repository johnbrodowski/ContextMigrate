namespace ContextMigrate.Core.Transports;

/// <summary>One cookie harvested from a logged-in browser session.</summary>
public sealed record HarvestedCookie(string Name, string Value, string Domain, string Path);

/// <summary>
/// Credentials lifted from a logged-in Playwright session so the API transport can run with <b>no
/// live browser</b>: the session cookies, the exact browser User-Agent (so Cloudflare
/// <c>cf_clearance</c> stays valid), and any provider page-tokens (e.g. Gemini <c>SNlM0e</c>, ChatGPT
/// bearer token). Harvesting/persistence is implemented in Stage 2 (<c>SessionCredentialStore</c>);
/// this is the shape the API clients consume.
/// </summary>
public sealed record SessionCredentials(
    string Provider,
    IReadOnlyList<HarvestedCookie> Cookies,
    string UserAgent,
    DateTimeOffset HarvestedAt,
    IReadOnlyDictionary<string, string>? Tokens = null)
{
    /// <summary>Whether these credentials are present and not obviously stale.</summary>
    public bool IsUsable(TimeSpan maxAge) =>
        Cookies.Count > 0
        && !string.IsNullOrEmpty(UserAgent)
        && DateTimeOffset.UtcNow - HarvestedAt <= maxAge;
}
