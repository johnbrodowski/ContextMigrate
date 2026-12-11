using System.Text;
using System.Text.Json;
using ContextMigrate.Core.Adapters;
using Microsoft.Playwright;

namespace ContextMigrate.Core.Capture;

/// <summary>One adapter selector run against the live DOM, with what it matched.</summary>
public sealed record SelectorProbe(
    string Name,
    string Selector,
    int MatchCount,
    string? Error,
    IReadOnlyList<string> Samples);

/// <summary>Everything written for a single capture, also serialized to <c>probe.json</c>.</summary>
public sealed record CaptureManifest(
    string Provider,
    string Url,
    string Title,
    DateTimeOffset CapturedAt,
    IReadOnlyList<SelectorProbe> Probes);

/// <summary>
/// Captures the live rendered DOM of a logged-in provider page plus a "selector probe" — for each
/// of the adapter's <see cref="PlatformSelectors"/>, how many elements it matched and a sample of
/// their text. This is the artifact used to verify/tune adapter selectors (notably Grok/Gemini)
/// without guessing. Writes plain files: <c>dom.html</c> and <c>probe.json</c>.
/// </summary>
public static class DomCapture
{
    private const int MaxSamplesPerSelector = 3;
    private const int MaxSampleLength = 160;

    /// <summary>
    /// Walks the live DOM into a structured tree (tag / id / class / text / attributes / bounds /
    /// children). Ported from the original PlaywrightDomMapper. Serializes to a string <b>in the
    /// page</b> and returns that, so deeply nested DOMs don't trip Playwright's protocol
    /// deserialization depth limit (MaxDepth 64). Written verbatim to <c>domtree.json</c>.
    /// </summary>
    private const string DomWalkScript = @"() => {
        function walk(node) {
            const rect = node.getBoundingClientRect ? node.getBoundingClientRect() : null;
            return {
                tag: node.tagName || null,
                id: node.id || null,
                class: typeof node.className === 'string' ? node.className : null,
                text: node.childNodes.length === 1 ? (node.textContent || '').trim().slice(0, 200) : null,
                attributes: node.attributes
                    ? Object.fromEntries(Array.from(node.attributes).map(a => [a.name, a.value]))
                    : null,
                bounds: rect ? { x: rect.x, y: rect.y, width: rect.width, height: rect.height } : null,
                children: Array.from(node.children || []).map(walk)
            };
        }
        return JSON.stringify(walk(document.documentElement), null, 2);
    }";

    /// <summary>
    /// Snapshots <paramref name="page"/> and probes <paramref name="adapter"/>'s selectors into
    /// <paramref name="outputDirectory"/> (created if missing). Returns the manifest.
    /// </summary>
    public static async Task<CaptureManifest> CaptureAsync(
        IPage page, IPlatformAdapter adapter, string outputDirectory)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(adapter);
        Directory.CreateDirectory(outputDirectory);

        // 1. Live rendered DOM (raw HTML + structured tree).
        var html = await page.ContentAsync();
        await File.WriteAllTextAsync(Path.Combine(outputDirectory, "dom.html"), html);

        try
        {
            // Serialized in-page (see DomWalkScript), so this returns a ready-to-write string.
            var treeJson = await page.EvaluateAsync<string>(DomWalkScript);
            await File.WriteAllTextAsync(Path.Combine(outputDirectory, "domtree.json"), treeJson);
        }
        catch
        {
            // DOM-walk is best-effort; raw dom.html + probe.json still capture the essentials.
        }

        // 2. Selector probe.
        var s = adapter.Selectors;
        var probes = new List<SelectorProbe>
        {
            await ProbeAsync(page, "MessageContainer", s.MessageContainer),
            await ProbeAsync(page, "UserMessage", s.UserMessage),
            await ProbeAsync(page, "AssistantMessage", s.AssistantMessage),
            await ProbeAsync(page, "InputField", s.InputField),
            await ProbeAsync(page, "SendButton", s.SendButton),
        };

        var manifest = new CaptureManifest(adapter.Name, page.Url, await page.TitleAsync(),
            DateTimeOffset.Now, probes);

        var json = JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(Path.Combine(outputDirectory, "probe.json"), json);

        return manifest;
    }

    /// <summary>Runs one selector, capturing match count and a few text samples (never throws).</summary>
    private static async Task<SelectorProbe> ProbeAsync(IPage page, string name, string selector)
    {
        try
        {
            var nodes = await page.QuerySelectorAllAsync(selector);
            var samples = new List<string>();
            foreach (var node in nodes.Take(MaxSamplesPerSelector))
            {
                var text = (await node.InnerTextAsync() ?? string.Empty).Trim();
                samples.Add(Truncate(text, MaxSampleLength));
            }
            return new SelectorProbe(name, selector, nodes.Count, null, samples);
        }
        catch (Exception ex)
        {
            return new SelectorProbe(name, selector, 0, ex.Message, []);
        }
    }

    /// <summary>Single-line, length-capped sample text for the probe report and log summary.</summary>
    public static string Truncate(string text, int max)
    {
        var oneLine = text.ReplaceLineEndings(" ").Trim();
        return oneLine.Length <= max ? oneLine : oneLine[..max] + "…";
    }

    /// <summary>Human-readable one-line-per-selector summary for the GUI/CLI log.</summary>
    public static string Summarize(CaptureManifest manifest)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Capture: {manifest.Provider} ({manifest.Url})");
        foreach (var p in manifest.Probes)
        {
            sb.Append($"  {p.Name} [{p.Selector}] → ");
            sb.AppendLine(p.Error is not null ? $"ERROR: {p.Error}" : $"{p.MatchCount} match(es)");
            foreach (var sample in p.Samples)
                sb.AppendLine($"      • {sample}");
        }
        return sb.ToString().TrimEnd();
    }
}
