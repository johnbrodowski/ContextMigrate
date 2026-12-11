using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ContextMigrate.Core.Browser;

/// <summary>
/// Downloads self-managed browser binaries — no <c>playwright install</c>. For each of Chromium,
/// Firefox and WebKit it reads Playwright's <c>browsers.json</c> (the highest revision Playwright
/// currently pins), downloads + extracts that build into
/// <c>ms-playwright/&lt;name&gt;-&lt;revision&gt;</c>, then removes older revisions of that browser so
/// only the newest remains. Ported and reworked from the original ContextMigrator updater.
/// </summary>
public sealed class PlaywrightBrowserUpdater
{
    /// <summary>The three engines this project drives via a staged binary (Chrome uses CDP instead).</summary>
    private static readonly string[] Targets = ["chromium", "firefox", "webkit"];

    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    private readonly HttpClient _http;
    private readonly string _root;
    private readonly string _browsersJsonUrl;
    private readonly string _playwrightCdn;
    private readonly string _chromeForTesting;

    /// <summary>Progress/log lines, raised from the calling thread; subscribers must marshal to UI.</summary>
    public event Action<string>? Log;

    public PlaywrightBrowserUpdater(
        string browsersRootPath,
        HttpClient? http = null,
        string browsersJsonUrl = "https://raw.githubusercontent.com/microsoft/playwright/refs/heads/main/packages/playwright-core/browsers.json",
        string playwrightCdn = "https://playwright-verizon.azureedge.net/builds",
        string chromeForTesting = "https://storage.googleapis.com/chrome-for-testing-public")
    {
        _root = browsersRootPath;
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        _browsersJsonUrl = browsersJsonUrl;
        _playwrightCdn = playwrightCdn;
        _chromeForTesting = chromeForTesting;
    }

    /// <summary>
    /// Updates chromium, firefox and webkit to their highest pinned revision, replacing older
    /// staged copies. With <paramref name="force"/>, re-downloads even if the highest is present.
    /// </summary>
    public async Task UpdateAllAsync(bool force = false, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(_root);

        Report("Fetching browsers.json…");
        var json = await _http.GetStringAsync(_browsersJsonUrl, cancellationToken);
        var data = JsonSerializer.Deserialize<BrowsersData>(json, JsonOpts);
        if (data?.Browsers is null)
        {
            Report("browsers.json had no 'browsers' array — nothing to do.");
            return;
        }

        foreach (var name in Targets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var entry = data.Browsers.FirstOrDefault(
                b => string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase));
            if (entry is null)
            {
                Report($"{name}: not present in browsers.json, skipping.");
                continue;
            }
            await UpdateOneAsync(entry, force, cancellationToken);
        }

        Report("Done.");
    }

    private async Task UpdateOneAsync(BrowserEntry entry, bool force, CancellationToken cancellationToken)
    {
        var folderName = $"{entry.Name}-{entry.Revision}";
        var targetDir = Path.Combine(_root, folderName);

        if (!force && Directory.Exists(targetDir))
        {
            Report($"{entry.Name}: already at highest revision {entry.Revision}.");
        }
        else
        {
            var url = GetDownloadUrl(entry);
            if (url is null)
            {
                Report($"{entry.Name}: no download URL available, skipping.");
                return;
            }

            Report($"{entry.Name}: downloading revision {entry.Revision}…");
            await DownloadAndExtractAsync(url, targetDir, cancellationToken);
            Report($"{entry.Name}: installed → {targetDir}");
        }

        PruneOlderRevisions(entry.Name, keep: folderName);
    }

    /// <summary>Removes other numeric-revision folders for this browser, leaving only the newest.</summary>
    private void PruneOlderRevisions(string name, string keep)
    {
        var prefix = name + "-";
        foreach (var dir in Directory.GetDirectories(_root))
        {
            var dirName = Path.GetFileName(dir);
            if (dirName == keep) continue;
            if (!dirName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;

            // Only numeric-revision siblings (so "chromium-headless-shell-*" is never touched).
            if (!int.TryParse(dirName[prefix.Length..], out _)) continue;

            try
            {
                Directory.Delete(dir, recursive: true);
                Report($"{name}: removed older {dirName}");
            }
            catch (Exception ex)
            {
                Report($"{name}: could not remove {dirName}: {ex.Message}");
            }
        }
    }

    private async Task DownloadAndExtractAsync(string url, string targetDir, CancellationToken cancellationToken)
    {
        var tempZip = Path.GetTempFileName();
        var tempExtract = Path.Combine(Path.GetTempPath(), "cm-pw-" + Guid.NewGuid().ToString("N"));
        try
        {
            using (var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken))
            {
                response.EnsureSuccessStatusCode();
                await using var fs = new FileStream(tempZip, FileMode.Create, FileAccess.Write, FileShare.None);
                await response.Content.CopyToAsync(fs, cancellationToken);
            }

            Directory.CreateDirectory(tempExtract);
            ZipFile.ExtractToDirectory(tempZip, tempExtract);

            // Replace any existing target so the newest fully supersedes the old.
            if (Directory.Exists(targetDir)) Directory.Delete(targetDir, recursive: true);
            Directory.CreateDirectory(targetDir);

            var items = Directory.GetFileSystemEntries(tempExtract);
            if (items.Length == 1 && Directory.Exists(items[0]))
            {
                // Single top-level dir (e.g. chrome-win64). Normalise "-win64" → "-win" to match
                // Playwright's naming and BrowserSession.ResolveExecutablePath (chrome-win/chrome.exe).
                var extractedDir = items[0];
                var extractedName = Path.GetFileName(extractedDir);
                var subDirName = extractedName.EndsWith("-win64", StringComparison.OrdinalIgnoreCase)
                    ? extractedName[..^"64".Length]
                    : extractedName;
                Directory.Move(extractedDir, Path.Combine(targetDir, subDirName));
            }
            else
            {
                // Multiple items (e.g. webkit) — move each directly into the version folder.
                foreach (var item in items)
                {
                    var dest = Path.Combine(targetDir, Path.GetFileName(item));
                    if (Directory.Exists(item)) Directory.Move(item, dest);
                    else File.Move(item, dest);
                }
            }
        }
        finally
        {
            try { if (File.Exists(tempZip)) File.Delete(tempZip); } catch { /* best effort */ }
            try { if (Directory.Exists(tempExtract)) Directory.Delete(tempExtract, recursive: true); } catch { /* best effort */ }
        }
    }

    private string? GetDownloadUrl(BrowserEntry entry) => entry.Name.ToLowerInvariant() switch
    {
        "chromium" => string.IsNullOrEmpty(entry.BrowserVersion)
            ? null
            : $"{_chromeForTesting}/{entry.BrowserVersion}/win64/chrome-win64.zip",
        "firefox" or "webkit" => $"{_playwrightCdn}/{entry.Name}/{entry.Revision}/{entry.Name}-win64.zip",
        _ => null
    };

    private void Report(string message) => Log?.Invoke(message);

    private sealed class BrowsersData
    {
        [JsonPropertyName("browsers")]
        public List<BrowserEntry>? Browsers { get; set; }
    }

    private sealed class BrowserEntry
    {
        [JsonPropertyName("name")] public string Name { get; set; } = "";
        [JsonPropertyName("revision")] public string Revision { get; set; } = "";
        [JsonPropertyName("browserVersion")] public string? BrowserVersion { get; set; }
        [JsonPropertyName("installByDefault")] public bool InstallByDefault { get; set; }
    }
}
