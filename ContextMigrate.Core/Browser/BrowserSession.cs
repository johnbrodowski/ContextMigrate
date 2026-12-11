using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using ContextMigrate.Core.Transports;
using Microsoft.Playwright;

namespace ContextMigrate.Core.Browser;

/// <summary>
/// Owns a visible browser launched with a persistent profile, so the user logs into each
/// platform once and the profile is reused on later runs.
/// <para>
/// Two launch modes:
/// <list type="bullet">
/// <item><b>Persistent context</b> (Chromium/Firefox/WebKit) — a <b>self-managed</b> binary staged
/// under <c>ms-playwright/&lt;name&gt;-&lt;revision&gt;</c>; <c>playwright install</c> is never used.</item>
/// <item><b>Chrome over CDP</b> (<see cref="BrowserEngine.Chrome"/>) — the user's installed Google
/// Chrome, started clean (no automation flags) and attached over CDP. This is the way past
/// login-layer anti-automation (Cloudflare / Google) that blocks a Playwright-launched browser.</item>
/// </list>
/// </para>
/// </summary>
public sealed class BrowserSession : IAsyncDisposable
{
    private IPlaywright _playwright;
    private IBrowserContext _context;
    private IBrowser? _browser;        // set only in CDP-attached mode
    private Process? _chromeProcess;   // the Chrome we started, in CDP-attached mode
    private string? _profileDir;       // Chrome-over-CDP only: lets the session restart itself headless/visible
    private bool _headless;

    private BrowserSession(
        IPlaywright playwright, IBrowserContext context,
        IBrowser? browser = null, Process? chromeProcess = null)
    {
        _playwright = playwright;
        _context = context;
        _browser = browser;
        _chromeProcess = chromeProcess;
    }

    /// <summary>Root holding self-managed browser binaries and the <c>pw-profile</c> tree.</summary>
    public static string MsPlaywrightRoot =>
        Path.Combine(AppContext.BaseDirectory, "ms-playwright");

    /// <summary>
    /// Launches the persistent profile at
    /// <c>ms-playwright/pw-profile/&lt;engine&gt;/&lt;profileName&gt;</c> for <paramref name="engine"/>.
    /// For <see cref="BrowserEngine.Chrome"/> this starts installed Chrome and attaches over CDP.
    /// </summary>
    public static async Task<BrowserSession> LaunchAsync(
        BrowserEngine engine,
        string? profileName = null,
        string? explicitProfileDir = null,
        bool headless = false,
        string? harPath = null,
        string? userAgent = null)
    {
        var profileDir = explicitProfileDir ?? ResolveProfileDirectory(MsPlaywrightRoot, engine, profileName);
        Directory.CreateDirectory(profileDir);

        if (engine == BrowserEngine.Chrome)
            return await LaunchChromeOverCdpAsync(profileDir, headless, userAgent);

        var executablePath = ResolveExecutablePath(MsPlaywrightRoot, engine);

        var playwright = await Playwright.CreateAsync();
        var browserType = SelectBrowserType(playwright, engine);

        var options = new BrowserTypeLaunchPersistentContextOptions
        {
            Headless = headless,
            ExecutablePath = executablePath,
            ViewportSize = ViewportSize.NoViewport
        };

        // Optional full-session HAR: records every request/response (with bodies embedded) for the
        // whole context — including how the site hydrates an existing conversation. Flushed on close.
        if (!string.IsNullOrWhiteSpace(harPath))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(harPath)!);
            options.RecordHarPath = harPath;
            options.RecordHarMode = HarMode.Full;
            options.RecordHarContent = HarContentPolicy.Embed;
        }

        // Drop the most obvious automation fingerprints — some providers serve a bot-challenge HTML
        // page to a flagged browser, which breaks their login JS. Chromium-only flags.
        if (engine == BrowserEngine.Chromium)
        {
            options.IgnoreDefaultArgs = new[] { "--enable-automation" };
            options.Args = new[] { "--disable-blink-features=AutomationControlled", "--disable-popup-blocking" };
        }

        var context = await browserType.LaunchPersistentContextAsync(profileDir, options);

        // Hide navigator.webdriver on every page (current and future), across all engines.
        await context.AddInitScriptAsync(
            "Object.defineProperty(navigator, 'webdriver', { get: () => undefined });");

        return new BrowserSession(playwright, context);
    }

    /// <summary>
    /// Starts the user's installed Google Chrome with a remote-debugging port and a dedicated
    /// <c>--user-data-dir</c> (no automation flags), then attaches over CDP. Because Chrome is
    /// started as an ordinary process, <c>navigator.webdriver</c> is false and it is
    /// indistinguishable from a hand-opened browser — the user logs in normally and we drive it.
    /// </summary>
    private static async Task<BrowserSession> LaunchChromeOverCdpAsync(string profileDir, bool headless, string? userAgent = null)
    {
        var chromePath = ResolveCdpBrowserPath(MsPlaywrightRoot, DefaultChromeCandidates());
        var port = GetFreePort();

        var psi = new ProcessStartInfo(chromePath) { UseShellExecute = false };
        psi.ArgumentList.Add($"--remote-debugging-port={port}");
        psi.ArgumentList.Add($"--user-data-dir={profileDir}");
        psi.ArgumentList.Add("--no-first-run");
        psi.ArgumentList.Add("--no-default-browser-check");
        if (headless) psi.ArgumentList.Add("--headless=new");
        // Headless Chrome announces itself as "HeadlessChrome"; reuse the visible browser's UA so cookies bound to it
        // (Cloudflare cf_clearance) keep working after a login is handed over.
        if (!string.IsNullOrWhiteSpace(userAgent)) psi.ArgumentList.Add($"--user-agent={userAgent}");

        var process = Process.Start(psi)
            ?? throw new InvalidOperationException($"Failed to start Chrome at {chromePath}.");

        var playwright = await Playwright.CreateAsync();
        try
        {
            var browser = await ConnectOverCdpWithRetryAsync(playwright, port);
            var context = browser.Contexts.FirstOrDefault() ?? await browser.NewContextAsync();
            return new BrowserSession(playwright, context, browser, process) { _profileDir = profileDir, _headless = headless };
        }
        catch
        {
            playwright.Dispose();
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { /* best effort */ }
            process.Dispose();
            throw;
        }
    }

    /// <summary>Per-session/user profile path for an engine: <c>pw-profile/&lt;engine&gt;/&lt;profileName&gt;</c>.</summary>
    public static string ResolveProfileDirectory(string msPlaywrightRoot, BrowserEngine engine, string? profileName)
    {
        var name = string.IsNullOrWhiteSpace(profileName) ? "default" : profileName.Trim();
        return Path.Combine(msPlaywrightRoot, "pw-profile", engine.ToString().ToLowerInvariant(), name);
    }

    /// <summary>
    /// Locates the self-managed executable for <paramref name="engine"/> under
    /// <paramref name="msPlaywrightRoot"/>, choosing the highest revision when several are staged.
    /// Pure (no Playwright dependency) so it is unit-testable against a temp directory tree.
    /// </summary>
    public static string ResolveExecutablePath(string msPlaywrightRoot, BrowserEngine engine)
    {
        var (folderPrefix, relativeExe) = engine switch
        {
            BrowserEngine.Chromium => ("chromium-", Path.Combine("chrome-win", "chrome.exe")),
            BrowserEngine.Firefox => ("firefox-", Path.Combine("firefox", "firefox.exe")),
            BrowserEngine.Webkit => ("webkit-", "Playwright.exe"),
            BrowserEngine.Chrome => throw new InvalidOperationException(
                "Chrome (CDP) mode prefers installed Google Chrome — call ResolveCdpBrowserPath."),
            _ => throw new ArgumentOutOfRangeException(nameof(engine), engine, "Unknown browser engine.")
        };

        if (!Directory.Exists(msPlaywrightRoot))
            throw new DirectoryNotFoundException(
                $"Browser binaries folder not found: {msPlaywrightRoot}. " +
                $"Stage the {engine} binary as {folderPrefix}<revision>/{relativeExe} (no 'playwright install').");

        // Folders named "<prefix><revision>" where <revision> is purely numeric. This excludes
        // siblings like "chromium-headless-shell-1214" from matching the "chromium-" prefix.
        var bestDir = Directory.GetDirectories(msPlaywrightRoot)
            .Select(d => (dir: d, name: Path.GetFileName(d)))
            .Where(x => x.name.StartsWith(folderPrefix, StringComparison.OrdinalIgnoreCase))
            .Select(x => (x.dir, revText: x.name[folderPrefix.Length..]))
            .Where(x => int.TryParse(x.revText, out _))
            .OrderByDescending(x => int.Parse(x.revText))
            .Select(x => x.dir)
            .FirstOrDefault();

        if (bestDir is null)
            throw new FileNotFoundException(
                $"No staged {engine} binary under {msPlaywrightRoot} matching {folderPrefix}<revision>/. " +
                $"Expected something like {folderPrefix}1234/{relativeExe} (no 'playwright install').");

        var exePath = Path.Combine(bestDir, relativeExe);
        if (!File.Exists(exePath))
            throw new FileNotFoundException(
                $"Found {Path.GetFileName(bestDir)} but its executable is missing: {exePath}.", exePath);

        return exePath;
    }

    /// <summary>The browser for <see cref="BrowserEngine.Chrome"/>: installed Google Chrome, else the staged
    /// Chromium under <paramref name="msPlaywrightRoot"/> started the same way; throws if neither is there.</summary>
    public static string ResolveCdpBrowserPath(string msPlaywrightRoot, IEnumerable<string> chromeCandidates)
    {
        if (FindFirstExisting(chromeCandidates) is { } chrome) return chrome;
        try
        {
            return ResolveExecutablePath(msPlaywrightRoot, BrowserEngine.Chromium);
        }
        catch (IOException ex)
        {
            throw new FileNotFoundException(
                "Google Chrome was not found, and no Chromium has been downloaded. Install Chrome (looked under " +
                "Program Files, Program Files (x86), and LocalAppData), or click Update Browsers on the Settings page.", ex);
        }
    }

    /// <summary>Standard install paths for Google Chrome on Windows.</summary>
    internal static IEnumerable<string> DefaultChromeCandidates()
    {
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "Google", "Chrome", "Application", "chrome.exe");
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            "Google", "Chrome", "Application", "chrome.exe");
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Google", "Chrome", "Application", "chrome.exe");
    }

    /// <summary>First path that exists, or null. Pure (file-system only) so it is unit-testable.</summary>
    public static string? FindFirstExisting(IEnumerable<string> candidates)
        => candidates.FirstOrDefault(File.Exists);

    private static int GetFreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static async Task<IBrowser> ConnectOverCdpWithRetryAsync(IPlaywright pw, int port, int timeoutMs = 20_000)
    {
        var endpoint = $"http://localhost:{port}";
        var sw = Stopwatch.StartNew();
        Exception? last = null;
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            try { return await pw.Chromium.ConnectOverCDPAsync(endpoint); }
            catch (Exception ex) { last = ex; await Task.Delay(300); }
        }
        throw new TimeoutException(
            $"Could not connect to Chrome's debugging endpoint at {endpoint} within {timeoutMs} ms.", last);
    }

    private static IBrowserType SelectBrowserType(IPlaywright playwright, BrowserEngine engine) => engine switch
    {
        BrowserEngine.Chromium => playwright.Chromium,
        BrowserEngine.Firefox => playwright.Firefox,
        BrowserEngine.Webkit => playwright.Webkit,
        _ => throw new ArgumentOutOfRangeException(nameof(engine), engine, "Unknown persistent-context engine.")
    };

    /// <summary>
    /// Returns an open tab whose URL contains <paramref name="urlMatch"/>; if none is
    /// open, opens one and navigates to <paramref name="homeUrl"/>.
    /// </summary>
    public async Task<IPage> GetOrOpenPageAsync(string urlMatch, string homeUrl)
    {
        foreach (var existing in _context.Pages)
        {
            if (existing.Url.Contains(urlMatch, StringComparison.OrdinalIgnoreCase))
            {
                await existing.BringToFrontAsync();
                return existing;
            }
        }

        var page = _context.Pages.FirstOrDefault(p =>
                       string.IsNullOrEmpty(p.Url) || p.Url == "about:blank")
                   ?? await _context.NewPageAsync();

        await page.GotoAsync(homeUrl, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded });
        await page.BringToFrontAsync();
        return page;
    }

    /// <summary>
    /// Like <see cref="GetOrOpenPageAsync"/> but opens a separate browser <b>window</b> (so source
    /// and destination can sit side by side). Falls back to a tab if the popup can't be opened.
    /// </summary>
    public async Task<IPage> GetOrOpenWindowAsync(string urlMatch, string homeUrl)
    {
        foreach (var existing in _context.Pages)
        {
            if (existing.Url.Contains(urlMatch, StringComparison.OrdinalIgnoreCase))
            {
                await existing.BringToFrontAsync();
                return existing;
            }
        }

        var opener = _context.Pages.FirstOrDefault();
        if (opener is not null)
        {
            try
            {
                var popupTask = _context.WaitForPageAsync(new BrowserContextWaitForPageOptions { Timeout = 8_000 });
                await opener.EvaluateAsync(
                    "u => window.open(u, '_blank', 'popup,width=1200,height=900')", homeUrl);
                var popup = await popupTask;
                await popup.WaitForLoadStateAsync(LoadState.DOMContentLoaded);
                await popup.BringToFrontAsync();
                return popup;
            }
            catch
            {
                // Popup blocked or unsupported (e.g. some engines) — fall back to a tab.
            }
        }

        return await GetOrOpenPageAsync(urlMatch, homeUrl);
    }

    /// <summary>
    /// Harvests this logged-in session's cookies + User-Agent for <paramref name="provider"/> into the
    /// <paramref name="store"/>, so the standalone API transport can run later with no live browser.
    /// Best-effort: never throws out (a harvest failure must not break a migration).
    /// </summary>
    public async Task<bool> HarvestCredentialsAsync(
        SessionCredentialStore store, string provider, IPage page,
        string session = SessionCredentialStore.DefaultSession)
    {
        try { await store.HarvestAsync(provider, _context, page, session: session); return true; }
        catch { return false; /* harvesting is opportunistic — ignore failures */ }
    }

    /// <summary>A logged-in browser's live state, kept in memory for the life of the app (never written to disk), so a
    /// later browser on the same profile — typically a headless one — starts already signed in even when the login
    /// lives in session cookies that Chrome discards on exit.</summary>
    public sealed record BrowserHandoff(IReadOnlyList<Microsoft.Playwright.Cookie> Cookies, string UserAgent);

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, BrowserHandoff> Handoffs =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The handoff last captured for a profile name, if any.</summary>
    public static BrowserHandoff? GetHandoff(string profileName) =>
        Handoffs.TryGetValue(profileName, out var h) ? h : null;

    /// <summary>Snapshots this session's cookies (session cookies included) and User-Agent under
    /// <paramref name="profileName"/>. Call while the browser is still open and logged in.</summary>
    public async Task<BrowserHandoff> CaptureHandoffAsync(IPage page, string profileName)
    {
        var cookies = (await _context.CookiesAsync()).Select(c => new Microsoft.Playwright.Cookie
        {
            Name = c.Name, Value = c.Value, Domain = c.Domain, Path = c.Path,
            Expires = c.Expires > 0 ? c.Expires : null,   // -1 = session cookie: leave it a session cookie
            HttpOnly = c.HttpOnly, Secure = c.Secure, SameSite = c.SameSite
        }).ToList();
        var ua = await page.EvaluateAsync<string>("() => navigator.userAgent") ?? string.Empty;
        var handoff = new BrowserHandoff(cookies, ua);
        Handoffs[profileName] = handoff;
        return handoff;
    }

    /// <summary>Loads a captured login into this browser. Call before navigating to the site.</summary>
    public async Task ApplyHandoffAsync(BrowserHandoff handoff)
    {
        if (handoff.Cookies.Count > 0) await _context.AddCookiesAsync(handoff.Cookies);
    }

    /// <summary>True when this session is a Chrome that can restart itself in the other mode.</summary>
    public bool CanSwitchMode => _profileDir is not null;

    public bool IsHeadless => _headless;

    /// <summary>Restarts this session's Chrome headless or visible on the same profile, carrying the login over (session
    /// cookies included, and the visible User-Agent so Cloudflare cookies stay valid). Pages opened before the switch are
    /// gone: reopen them afterwards. No-op when already in that mode.</summary>
    public async Task SwitchModeAsync(bool headless)
    {
        if (_profileDir is null || _headless == headless) return;

        var cookies = (await _context.CookiesAsync()).Select(c => new Microsoft.Playwright.Cookie
        {
            Name = c.Name, Value = c.Value, Domain = c.Domain, Path = c.Path,
            Expires = c.Expires > 0 ? c.Expires : null,
            HttpOnly = c.HttpOnly, Secure = c.Secure, SameSite = c.SameSite
        }).ToList();
        string? ua = null;
        if (headless && _context.Pages.FirstOrDefault() is { } p)
            try { ua = await p.EvaluateAsync<string>("() => navigator.userAgent"); } catch { /* fall back to default UA */ }

        try { await _browser!.CloseAsync(); } catch { /* best effort */ }
        TerminateChrome();
        _playwright.Dispose();

        var fresh = await LaunchChromeOverCdpAsync(_profileDir, headless, ua);
        _playwright = fresh._playwright; _context = fresh._context; _browser = fresh._browser;
        _chromeProcess = fresh._chromeProcess; _headless = headless;
        if (cookies.Count > 0) await _context.AddCookiesAsync(cookies);
    }

    public async ValueTask DisposeAsync()
    {
        if (_browser is not null)
        {
            // CDP-attached: disconnect Playwright, then close the Chrome we started so the profile
            // flushes and unlocks (CDP disconnect alone leaves the real Chrome running).
            try { await _browser.CloseAsync(); } catch { /* best effort */ }
            TerminateChrome();
        }
        else
        {
            // Persistent context owns the browser; closing it flushes any HAR and closes the window.
            try { await _context.CloseAsync(); } catch { /* best effort */ }
            try { await _context.DisposeAsync(); } catch { /* best effort */ }
        }

        _playwright.Dispose();
    }

    private void TerminateChrome()
    {
        if (_chromeProcess is null) return;
        try
        {
            if (!_chromeProcess.HasExited)
            {
                _chromeProcess.CloseMainWindow();
                if (!_chromeProcess.WaitForExit(3000))
                    _chromeProcess.Kill(entireProcessTree: true);
            }
        }
        catch { /* best effort */ }
        finally { _chromeProcess.Dispose(); }
    }
}
