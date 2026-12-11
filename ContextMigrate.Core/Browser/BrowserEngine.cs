namespace ContextMigrate.Core.Browser;

/// <summary>
/// Which Playwright browser engine to drive. Each maps to a self-managed binary staged under
/// <c>ms-playwright/&lt;name&gt;-&lt;revision&gt;</c> and to its own persistent-profile subtree —
/// a persistent profile is engine-specific and must not be shared across engines.
/// </summary>
public enum BrowserEngine
{
    /// <summary>The staged Playwright Chromium build, launched with a persistent context.</summary>
    Chromium,
    Firefox,
    Webkit,

    /// <summary>
    /// The user's installed Google Chrome, started clean (no automation flags) and attached over
    /// CDP. Used to get past login-layer anti-automation (Cloudflare / Google) that blocks a
    /// Playwright-launched browser — the user logs in normally and we attach to drive read/inject.
    /// </summary>
    Chrome
}
