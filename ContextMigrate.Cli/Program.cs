using System.Text.Json;
using ContextMigrate.Core.Adapters;
using ContextMigrate.Core.Browser;
using ContextMigrate.Core.Conversion;
using ContextMigrate.Core.Export;
using ContextMigrate.Core.Migration;
using ContextMigrate.Core.Transports;
using ContextMigrate.Core.Transports.Api;

// Browser-free duck.ai smoke test: contextmigrate --duck-ask "your message"
// Runs the headless DuckAIChat (VQD handshake over HttpClient — no browser) and prints the debug trace,
// so the exact failure (e.g. a 418 fingerprint rejection) is visible for diffing against a browser HAR.
if (args.Length >= 1 && args[0] == "--duck-ask")
{
    var question = args.Length >= 2 ? args[1] : "Reply with exactly one word so I know you work.";
    using var duck = new DuckAIChat();
    duck.OnDebugOutput += (_, m) => Console.WriteLine(m);
    duck.OnError += (_, ex) => Console.Error.WriteLine($"[error] {ex.Message}");

    Console.WriteLine("Initializing duck.ai (headless, browser-free)…");
    if (!await duck.EnsureInitializedAsync())
    {
        Console.Error.WriteLine("Init failed — VQD handshake rejected.");
        return 4;
    }
    Console.WriteLine($"Asking: {question}");
    try
    {
        var reply = await duck.AskAsync(question);
        Console.WriteLine($"\n=== REPLY ===\n{reply}");
        return 0;
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"Ask failed: {ex.Message}");
        return 4;
    }
}

// Browser-free Gemini smoke test against a captured HAR's cookies:
//   contextmigrate --gemini-har-ask <path-to.har> "your message"
// Loads the session cookies from the HAR, runs the headless GeminiApiSender (short-form f.req), and
// reports whether the server accepted it (conversation ids returned) or rejected the payload.
if (args.Length >= 1 && args[0] == "--gemini-har-ask")
{
    var harPath = args.Length >= 2 ? args[1] : null;
    var message = args.Length >= 3 ? args[2] : "Reply with exactly: PONG.";
    if (harPath is null || !File.Exists(harPath))
    {
        Console.Error.WriteLine("Usage: contextmigrate --gemini-har-ask <file.har> \"message\"");
        return 1;
    }
    var creds = HarCreds.Load(harPath, "gemini", "google.com");
    Console.WriteLine($"Loaded {creds.Cookies.Count} cookies; UA: {creds.UserAgent}");
    var ctx = new ChatContext { Credentials = creds, Diagnostic = Console.WriteLine };
    try
    {
        await new GeminiApiSender().SendAsync(ctx, new OutgoingChat([message]));
        Console.WriteLine("\n=== SUCCESS: short-form f.req accepted (conversation ids returned) ===");
        return 0;
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"\n=== REJECTED ===\n{ex.Message}");
        return 4;
    }
}

// Browser-free Gemini multi-turn chat against a HAR's cookies (dumps the raw StreamGenerate response
// so the reply parser can be built/verified):  contextmigrate --gemini-chat <file.har> "your message"
if (args.Length >= 1 && args[0] == "--gemini-chat")
{
    var harPath = args.Length >= 2 ? args[1] : null;
    var message = args.Length >= 3 ? args[2] : "Reply with exactly: PONG.";
    if (harPath is null || !File.Exists(harPath))
    {
        Console.Error.WriteLine("Usage: contextmigrate --gemini-chat <file.har> \"message\"");
        return 1;
    }
    var creds = HarCreds.Load(harPath, "gemini", "google.com");
    Console.WriteLine($"Loaded {creds.Cookies.Count} cookies; UA: {creds.UserAgent}");
    using var gem = new GeminiChat(creds) { DumpRawResponse = true };
    gem.OnDebugOutput += (_, m) => Console.WriteLine(m);
    gem.OnError += (_, ex) => Console.Error.WriteLine($"[error] {ex.Message}");
    if (!await gem.EnsureInitializedAsync())
    {
        Console.Error.WriteLine("Init failed.");
        return 4;
    }
    try
    {
        var reply = await gem.AskAsync(message);
        Console.WriteLine($"\n=== REPLY ===\n{reply}");
        return 0;
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"Ask failed: {ex.Message}");
        return 4;
    }
}

// Live Grok chat: exercises the GrokChat client the Test Chat tab uses — opens the session's Chrome
// profile, sends a message through grok's composer, and reads the reply back over the in-page API.
//   contextmigrate --grok-chat "your message" [session]
if (args.Length >= 1 && args[0] == "--grok-chat")
{
    var message = args.Length >= 2 ? args[1] : "Reply with exactly one word so I know you work.";
    var session = args.Length >= 3 ? args[2] : "default";
    using var grok = new GrokChat(session);
    grok.OnDebugOutput += (_, m) => Console.WriteLine(m);
    grok.OnError += (_, ex) => Console.Error.WriteLine($"[error] {ex.Message}");
    Console.WriteLine($"Connecting Grok (session \"{session}\") — sign into the Chrome window if prompted…");
    if (!await grok.EnsureInitializedAsync())
    {
        Console.Error.WriteLine("Not logged in / init failed.");
        return 4;
    }
    try
    {
        Console.WriteLine($"You: {message}");
        var reply = await grok.AskAsync(message);
        Console.WriteLine($"\n=== GROK REPLY ===\n{reply}");
        return string.IsNullOrEmpty(reply) ? 5 : 0;
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"Grok chat failed: {ex.Message}");
        return 4;
    }
}

// Live Grok in-page read: opens grok.com in installed Chrome (CDP), waits for login, then runs the real
// Debug: opens a provider's saved login profile headless (as Test chat does) and prints the page's message boxes and
// send/run buttons, to fix composer selectors when a site changes its UI. Sends nothing.
//   contextmigrate --probe-composer <provider> <profile-dir | http://127.0.0.1:<devtools-port>>
if (args.Length >= 3 && args[0] == "--probe-composer")
{
    var adapter = PlatformRegistry.Create(args[1]);
    Microsoft.Playwright.IPage page;
    await using BrowserSession? probe = args[2].StartsWith("http") ? null
        : await BrowserSession.LaunchAsync(BrowserEngine.Chrome, explicitProfileDir: args[2], headless: true);
    using var pw = await Microsoft.Playwright.Playwright.CreateAsync();
    if (probe is null)   // an already-running Chrome's DevTools address: inspect its tab as it is, without navigating
    {
        var browser = await pw.Chromium.ConnectOverCDPAsync(args[2]);
        page = browser.Contexts.SelectMany(c => c.Pages).First(p => p.Url.Contains(adapter.Selectors.UrlMatch));
    }
    else
    {
        page = await probe.GetOrOpenPageAsync(adapter.Selectors.UrlMatch, adapter.Selectors.HomeUrl);
        await Task.Delay(8000);
    }
    Console.WriteLine(await page.EvaluateAsync<string>("""
        () => {
          const path = e => { const p = []; for (let x = e.parentElement; x && p.length < 6; x = x.parentElement) p.push(x.tagName.toLowerCase() + (x.id ? '#' + x.id : '')); return p.join(' < '); };
          const vis = e => !!(e.offsetWidth || e.offsetHeight);
          const boxes = [...document.querySelectorAll('textarea, [contenteditable="true"], input[type=text]')].map(e => ({
            tag: e.tagName, id: e.id, name: e.getAttribute('name'), aria: e.getAttribute('aria-label'),
            placeholder: e.getAttribute('placeholder') || e.getAttribute('data-placeholder'), testid: e.getAttribute('data-testid'),
            cls: String(e.className).slice(0, 60), visible: vis(e), path: path(e) }));
          const buttons = [...document.querySelectorAll('button')].filter(b => vis(b) && /send|run|submit|stop/i.test(
              (b.getAttribute('aria-label') || '') + ' ' + (b.getAttribute('data-testid') || '') + ' ' + b.type + ' ' + b.innerText.slice(0, 30)))
            .map(b => ({ aria: b.getAttribute('aria-label'), testid: b.getAttribute('data-testid'), id: b.id, type: b.type,
              text: b.innerText.trim().slice(0, 30), disabled: b.disabled, path: path(b) }));
          return JSON.stringify({ url: location.href, title: document.title, boxes, buttons }, null, 2);
        }
        """));
    return 0;
}

// GrokApiReader over the live page (response-node + load-responses) and prints the canonical messages.
// Reads the given conversation id, or the most recent conversation if none is supplied.
//   contextmigrate --grok-read [conversationId]
if (args.Length >= 1 && args[0] == "--grok-read")
{
    var explicitId = args.Length >= 2 ? args[1] : null;
    await using var session = await BrowserSession.LaunchAsync(BrowserEngine.Chrome, profileName: "default");
    var page = await session.GetOrOpenPageAsync("grok.com", "https://grok.com/");
    Console.WriteLine("Opened grok.com. COMPLETE THE SIGN-IN in the Chrome window (Google → x.ai) — " +
                      "waiting until the page is back on grok.com and authenticated…");
    var authed = false;
    for (var i = 0; i < 80; i++)
    {
        try
        {
            // Only trust a 200 when the page is actually on grok.com — otherwise a mid-OAuth relative
            // fetch (e.g. accounts.google.com) can return a stray 200 and break the gate prematurely.
            var onGrok = page.Url.Contains("grok.com", StringComparison.OrdinalIgnoreCase);
            var status = onGrok
                ? await page.EvaluateAsync<int>(
                    "async () => (await fetch('/rest/user-settings', { credentials: 'include' })).status")
                : -1;
            if (i % 5 == 0) Console.WriteLine($"  …{(onGrok ? "grok.com" : "off-site")} user-settings status: {status}");
            if (onGrok && status == 200) { authed = true; break; }
        }
        catch { /* page mid-navigation */ }
        await Task.Delay(3000);
    }
    if (!authed) { Console.Error.WriteLine("Not authenticated on grok.com after 4 min — aborting."); return 4; }

    try
    {
        Console.WriteLine($"Authenticated on {page.Url}");
        // Resolve a conversation id: the supplied one, else the most recent from the list.
        var convId = explicitId ?? await page.EvaluateAsync<string?>(
            "async () => { const r = await fetch('/rest/app-chat/conversations?pageSize=1', { credentials: 'include' }); " +
            "const j = await r.json(); return (j.conversations || [])[0]?.conversationId || null; }");
        if (string.IsNullOrEmpty(convId)) { Console.Error.WriteLine("No conversation id found to read."); return 5; }
        Console.WriteLine($"Reading conversation {convId} via GrokApiReader (in-page)…");

        var ctx = new ChatContext { Page = page, ConversationId = convId, Diagnostic = Console.WriteLine };
        var sessionResult = await new GrokApiReader().ReadAsync(ctx);
        Console.WriteLine($"\n=== {sessionResult.Messages.Count} MESSAGES ===");
        foreach (var m in sessionResult.Messages)
        {
            var text = m.Content.Length > 200 ? m.Content[..200] + "…" : m.Content;
            Console.WriteLine($"[{m.Role}] {text}");
        }
        return sessionResult.Messages.Count > 0 ? 0 : 5;
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"Grok read failed: {ex.Message}");
        return 4;
    }
}

// Convert already-exported chats into formats other apps can load (under <out>/_converted/<format>/).
//   contextmigrate --convert <lmstudio|chatgpt|claudecode|all> [--out dir]
if (args.Length >= 2 && args[0] == "--convert")
{
    var outDirConvert = "export";
    for (var i = 2; i < args.Length; i++)
    {
        switch (args[i])
        {
            case "--out" when i + 1 < args.Length: outDirConvert = args[++i]; break;
            default: Console.Error.WriteLine($"Unknown convert option: {args[i]}"); return 1;
        }
    }
    try
    {
        var convertWriter = new ChatExportWriter(outDirConvert);
        ChatConverters.Convert(args[1], convertWriter, Console.WriteLine);
        return 0;
    }
    catch (ArgumentException ex)
    {
        Console.Error.WriteLine(ex.Message);
        return 1;
    }
}

// Import a provider's own "export your data" download (no browser, no network) into the same export layout.
//   contextmigrate --import <chatgpt|claude> <zip|folder|conversations.json> [--out dir] [--force]
if (args.Length >= 3 && args[0] == "--import")
{
    var outDirImport = "export";
    var forceImport = false;
    for (var i = 3; i < args.Length; i++)
    {
        switch (args[i])
        {
            case "--out" when i + 1 < args.Length: outDirImport = args[++i]; break;
            case "--force": forceImport = true; break;
            default: Console.Error.WriteLine($"Unknown import option: {args[i]}"); return 1;
        }
    }
    if (!OfficialExportImporter.Providers.Contains(args[1], StringComparer.OrdinalIgnoreCase))
    {
        Console.Error.WriteLine($"Cannot import '{args[1]}'. Supported: {string.Join(", ", OfficialExportImporter.Providers)}");
        return 1;
    }
    try
    {
        var importWriter = new ChatExportWriter(outDirImport);
        var r = await OfficialExportImporter.ImportAsync(args[1], args[2], importWriter, forceImport, Console.WriteLine);
        Console.WriteLine($"[{args[1].ToLowerInvariant()}] done: {r.Exported} imported, {r.Skipped} already up to date, {r.Failed} failed (of {r.Listed}).");
        Console.WriteLine($"Export written to {importWriter.Root}");
        return r.Failed > 0 ? 4 : 0;
    }
    catch (Exception ex) when (ex is FileNotFoundException or InvalidDataException or ArgumentException)
    {
        Console.Error.WriteLine($"Import failed: {ex.Message}");
        return 4;
    }
}

// Bulk export for a local RAG: replays each site's sidebar-list + open-chat requests from inside the
// logged-in Chrome page and writes per-chat JSON, index.json and messages.jsonl under --out.
//   contextmigrate --export <claude|grok|all> [--out dir] [--profile name] [--include-archived] [--force] [--relist] [--no-assets] [--limit N]
if (args.Length >= 2 && args[0] == "--export")
{
    string outDir = "export", profile = "default";
    bool includeArchived = false, force = false, relist = false, assets = true;
    int? limit = null;
    var delayMs = 4000;
    for (var i = 2; i < args.Length; i++)
    {
        switch (args[i])
        {
            case "--delay-ms" when i + 1 < args.Length && int.TryParse(args[i + 1], out var d): delayMs = d; i++; break;
            case "--out" when i + 1 < args.Length: outDir = args[++i]; break;
            case "--profile" when i + 1 < args.Length: profile = args[++i]; break;
            case "--limit" when i + 1 < args.Length && int.TryParse(args[i + 1], out var n): limit = n; i++; break;
            case "--include-archived": includeArchived = true; break;
            case "--force": force = true; break;
            case "--relist": relist = true; break;
            case "--no-assets": assets = false; break;
            default: Console.Error.WriteLine($"Unknown export option: {args[i]}"); return 1;
        }
    }

    var exporters = args[1].Equals("all", StringComparison.OrdinalIgnoreCase)
        ? ChatExporters.All
        : ChatExporters.Find(args[1]) is { } one ? [one] : null;
    if (exporters is null)
    {
        Console.Error.WriteLine($"Unknown provider '{args[1]}'. Exportable: all, {string.Join(", ", ChatExporters.All.Select(e => e.Provider))}");
        return 1;
    }

    var writer = new ChatExportWriter(outDir);
    var options = new ExportOptions(outDir, includeArchived, force, limit, delayMs, FullList: relist, DownloadAssets: assets);
    await using var exportSession = await BrowserSession.LaunchAsync(BrowserEngine.Chrome, profileName: profile);
    var exitCode = 0;
    foreach (var exporter in exporters)
    {
        try
        {
            var r = await ChatExportRunner.RunAsync(exportSession, exporter, writer, options, Console.WriteLine);
            Console.WriteLine($"[{exporter.Provider}] done: {r.Exported} exported, {r.Skipped} up to date, {r.Failed} failed (of {r.Listed}).");
            if (r.Failed > 0) exitCode = 4;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[{exporter.Provider}] export failed: {ex.Message}");
            exitCode = 4;
        }
    }
    Console.WriteLine($"Export written to {writer.Root}");
    return exitCode;
}

var opts = ParseArgs(args);
if (opts is null)
{
    PrintUsage();
    return 1;
}

var (from, to, dryRun, strategy, engineChoice, profileName, captureDir) = opts.Value;

IPlatformAdapter source, destination;
try
{
    source = PlatformRegistry.Create(from);
    destination = PlatformRegistry.Create(to);
}
catch (ArgumentException ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}

var engine = new MigrationEngine();
engine.Progress += p => Console.WriteLine($"  [{p.Current}/{p.Total}] {p.Status}");

Console.WriteLine($"Migrating {from} → {to}{(dryRun ? " (dry run)" : "")}…");
Console.WriteLine("A browser window will open. Log into the platforms if prompted, then leave it open.");

try
{
    var result = await engine.MigrateAsync(source, destination,
        new MigrationOptions
        {
            DryRun = dryRun,
            Strategy = strategy,
            Engine = engineChoice,
            ProfileName = profileName,
            NetworkCaptureDirectory = captureDir
        });

    Console.WriteLine();
    Console.WriteLine(result.Message);
    Console.WriteLine($"Saved session: {result.SavedPath}");

    if (dryRun && File.Exists(result.SavedPath))
    {
        Console.WriteLine();
        Console.WriteLine("--- canonical session JSON ---");
        Console.WriteLine(await File.ReadAllTextAsync(result.SavedPath));
    }

    return result.Success ? 0 : 2;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"Migration failed: {ex.Message}");
    return 3;
}

static (string From, string To, bool DryRun, InjectionStrategy Strategy, BrowserEngine Engine, string? Profile, string? CaptureDir)? ParseArgs(string[] args)
{
    string? from = null, to = null, profile = null, captureDir = null;
    var dryRun = false;
    var strategy = InjectionStrategy.RolePrefixed;
    var engine = BrowserEngine.Chromium;

    for (var i = 0; i < args.Length; i++)
    {
        switch (args[i])
        {
            case "--from" when i + 1 < args.Length: from = args[++i]; break;
            case "--to" when i + 1 < args.Length: to = args[++i]; break;
            case "--dry-run": dryRun = true; break;
            case "--passthrough": strategy = InjectionStrategy.PassThrough; break;
            case "--profile" when i + 1 < args.Length: profile = args[++i]; break;
            case "--capture-net" when i + 1 < args.Length: captureDir = args[++i]; break;
            case "--engine" when i + 1 < args.Length:
                if (!Enum.TryParse(args[++i], ignoreCase: true, out engine))
                {
                    Console.Error.WriteLine($"Unknown engine '{args[i]}'. Supported: chromium, firefox, webkit, chrome.");
                    return null;
                }
                break;
            case "-h" or "--help": return null;
            default:
                Console.Error.WriteLine($"Unknown or incomplete argument: {args[i]}");
                return null;
        }
    }

    if (string.IsNullOrWhiteSpace(from) || string.IsNullOrWhiteSpace(to))
        return null;

    return (from, to, dryRun, strategy, engine, profile, captureDir);
}

static void PrintUsage()
{
    Console.WriteLine("ContextMigrate — migrate a chat session between web AI platforms.");
    Console.WriteLine();
    Console.WriteLine("Usage:");
    Console.WriteLine("  contextmigrate --from <platform> --to <platform> [--engine <engine>] [--profile <name>] [--dry-run] [--passthrough]");
    Console.WriteLine("                  Migration is experimental: only DuckDuckGo, which is sent the whole conversation each turn, works as expected.");
    Console.WriteLine("  contextmigrate --export <provider|all> [--out dir] [--profile name] [--include-archived] [--force] [--limit N]");
    Console.WriteLine($"                  Export all chats to per-chat JSON + index.json + messages.jsonl ({string.Join(", ", ChatExporters.All.Select(e => e.Provider))}).");
    Console.WriteLine("  contextmigrate --import <chatgpt|claude> <zip|folder|conversations.json> [--out dir] [--force]");
    Console.WriteLine("                  Import a provider's official data export into the same layout (no browser needed).");
    Console.WriteLine("  contextmigrate --convert <lmstudio|chatgpt|claudecode|all> [--out dir]");
    Console.WriteLine("                  Convert already-exported chats into other apps' formats under <out>/_converted/<format>/.");
    Console.WriteLine();
    Console.WriteLine($"  Platforms: {string.Join(", ", PlatformRegistry.Names)}");
    Console.WriteLine("  Engines:   chromium (default), firefox, webkit, chrome");
    Console.WriteLine("  --engine        Browser engine. chromium/firefox/webkit use a self-managed staged binary;");
    Console.WriteLine("                  chrome attaches to your installed Google Chrome over CDP (for login-locked sites).");
    Console.WriteLine("  --profile       Per-session/user login profile name (default: default).");
    Console.WriteLine("  --dry-run       Read + save + convert only; print canonical JSON, no injection.");
    Console.WriteLine("  --passthrough   Inject content verbatim (default prefixes each message's role).");
    Console.WriteLine("  --capture-net   Directory to write network.jsonl — taps the destination page's send-RPC");
    Console.WriteLine("                  traffic during injection (method, URL, raw POST body) for inspection.");
}

/// <summary>Builds <see cref="SessionCredentials"/> from the cookies + User-Agent in a captured HAR,
/// for browser-free verification of an API transport against a real logged-in session.</summary>
static class HarCreds
{
    public static SessionCredentials Load(string harPath, string provider, string hostContains)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(harPath));
        var entries = doc.RootElement.GetProperty("log").GetProperty("entries");
        var cookies = new Dictionary<string, HarvestedCookie>(StringComparer.Ordinal);
        var ua = "";
        foreach (var e in entries.EnumerateArray())
        {
            var req = e.GetProperty("request");
            var url = req.GetProperty("url").GetString() ?? "";
            if (!url.Contains(hostContains, StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var h in req.GetProperty("headers").EnumerateArray())
            {
                var name = h.GetProperty("name").GetString() ?? "";
                var val = h.GetProperty("value").GetString() ?? "";
                if (ua.Length == 0 && name.Equals("user-agent", StringComparison.OrdinalIgnoreCase))
                    ua = val;
                if (!name.Equals("cookie", StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var pair in val.Split(';', StringSplitOptions.RemoveEmptyEntries))
                {
                    var kv = pair.Split('=', 2);
                    if (kv.Length != 2) continue;
                    var cn = kv[0].Trim();
                    // Google session cookies live on .google.com; send them there for the headless client.
                    cookies[cn] = new HarvestedCookie(cn, kv[1].Trim(), ".google.com", "/");
                }
            }
        }
        return new SessionCredentials(provider, cookies.Values.ToList(), ua, DateTimeOffset.UtcNow);
    }
}
