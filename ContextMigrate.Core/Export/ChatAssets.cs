using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ContextMigrate.Core.Models;
using ContextMigrate.Core.Transports.Api;
using Microsoft.Playwright;

namespace ContextMigrate.Core.Export;

/// <summary>One image or file a chat refers to. <see cref="File"/> (relative to the export root) is set once it is
/// downloaded; <see cref="Error"/> says why it is not.</summary>
public sealed record ExportedAsset(
    int MessageIndex,
    string Kind,
    string Source,
    string? File = null,
    string? Name = null,
    string? MimeType = null,
    long? Bytes = null,
    string? Error = null);

/// <summary>An asset reference found in a message's provider JSON. <see cref="Extra"/> carries what the resolver
/// needs besides the source (ChatGPT: the message id of a sandbox link).</summary>
internal sealed record AssetRef(int MessageIndex, string Kind, string Source, string? Name, string? MimeType, string? Extra = null);

/// <summary>
/// Finds the generated images, uploads and created files a chat refers to (from each message's provider JSON),
/// downloads them, and writes them with the generated text/code (<see cref="GeneratedArtifacts"/>) next to the chat
/// file: <c>&lt;root&gt;/&lt;provider&gt;/artifacts/&lt;chatId&gt;/</c>. Download links expire, so this happens during the export. Downloads run
/// from inside the signed-in page (its cookies, and its TLS fingerprint for same-origin calls); cross-origin hosts that
/// refuse a page fetch (CORS) are retried through the browser context's request API, which shares the cookies.
/// </summary>
public static class ChatAssets
{
    private static readonly Regex ChatGptSandbox = new(@"sandbox:(/mnt/data/[^\s)\]""'`<>]+)", RegexOptions.Compiled);
    private static readonly Regex ClaudeOutput = new(@"/mnt/user-data/outputs/[^\s)\]""'`<>]+", RegexOptions.Compiled);
    private static readonly Regex GoogleAsset = new(
        @"https://(?:lh3\.googleusercontent\.com/(?!a/|a-/)[^\s""'<>\\]+|contribution\.usercontent\.google\.com/download\?[^\s""'<>\\]+|[a-z0-9-]+\.googleusercontent\.com/gg[^\s""'<>\\]*)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex GrokPath = new(@"^(?:https://assets\.grok\.com/)?(users/[0-9a-f-]{36}/[^\s""'<>]+)$", RegexOptions.Compiled);

    /// <summary>A short stand-in text for a message that has assets but no text (an image-only reply or upload), so
    /// the message is kept instead of being dropped; null when the message has no assets.</summary>
    public static string? Placeholder(string provider, JsonNode? raw, Role role)
    {
        if (raw is null) return null;
        var refs = FindIn(provider, raw, 0, role);
        if (refs.Count == 0)   // a Claude turn can be nothing but a generated document
            return provider == "claude" && GeneratedArtifacts.ClaudeTitles(raw) is { Count: > 0 } titles
                ? $"[generated: {string.Join(", ", titles)}]" : null;
        var names = refs.Select(r => r.Name).Where(n => !string.IsNullOrEmpty(n)).Distinct().ToList();
        var what = refs.All(r => r.Kind.Contains("image")) ? (refs.Count == 1 ? "image" : $"{refs.Count} images") : (refs.Count == 1 ? "file" : $"{refs.Count} files");
        if (refs.Any(r => r.Kind == "generated-image")) what = "generated " + what;
        return names.Count > 0 ? $"[{what}: {string.Join(", ", names)}]" : $"[{what}]";
    }

    /// <summary>Every asset the chat's messages refer to, de-duplicated by source (first message wins).</summary>
    internal static List<AssetRef> Find(string provider, IReadOnlyList<Message> messages)
    {
        var all = new List<AssetRef>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var m in messages)
        {
            if (m.Raw is not { } raw) continue;
            JsonNode? node;
            try { node = JsonNode.Parse(raw.GetRawText()); } catch (JsonException) { continue; }
            if (node is null) continue;
            foreach (var r in FindIn(provider, node, m.Index, m.Role))
                if (seen.Add(r.Source)) all.Add(r);
            if (provider == "chatgpt" && m.Content.Contains("sandbox:", StringComparison.Ordinal))
                foreach (Match x in ChatGptSandbox.Matches(m.Content))
                    if (seen.Add("sandbox:" + x.Groups[1].Value))
                        all.Add(new AssetRef(m.Index, "file", "sandbox:" + x.Groups[1].Value, Path.GetFileName(x.Groups[1].Value), null, node["id"]?.GetValue<string>()));
        }
        return all;
    }

    private static List<AssetRef> FindIn(string provider, JsonNode raw, int index, Role role)
    {
        var list = new List<AssetRef>();
        switch (provider)
        {
            case "chatgpt":
            {
                var generated = role == Role.Assistant || raw["author"]?["role"]?.GetValue<string>() is "tool" or "assistant";
                foreach (var p in raw["content"]?["parts"] as JsonArray ?? [])
                    if (p is JsonObject o && Str(o["content_type"]) == "image_asset_pointer" && Str(o["asset_pointer"]) is { Length: > 0 } ptr)
                        list.Add(new AssetRef(index, generated ? "generated-image" : "image", ptr, null, Str(o["mime_type"])));
                foreach (var a in raw["metadata"]?["attachments"] as JsonArray ?? [])
                    if (Str(a?["id"]) is { Length: > 0 } id)
                        list.Add(new AssetRef(index, Str(a!["mime_type"])?.StartsWith("image/") == true ? "image" : "file",
                            "file-service://" + id, Str(a["name"]), Str(a["mime_type"])));
                break;
            }
            case "claude":
                foreach (var key in new[] { "files_v2", "files" })
                    foreach (var f in raw[key] as JsonArray ?? [])
                    {
                        if (f is not JsonObject o) continue;
                        var url = Str(o["document_asset"]?["url"]) ?? Str(o["preview_asset"]?["url"]) ?? Str(o["preview_url"]) ?? Str(o["thumbnail_url"]);
                        var uuid = Str(o["file_uuid"]) ?? Str(o["uuid"]);
                        if (url is null && uuid is null) continue;
                        list.Add(new AssetRef(index, Str(o["file_kind"]) == "image" ? "image" : "file", url ?? "claude-file:" + uuid, Str(o["file_name"]), null));
                    }
                foreach (var s in Strings(raw))
                    foreach (Match x in ClaudeOutput.Matches(s))
                        list.Add(new AssetRef(index, "file", "claude-output:" + x.Value.TrimEnd('.', ','), Path.GetFileName(x.Value.TrimEnd('.', ',')), null));
                break;
            case "grok":
                foreach (var u in raw["generatedImageUrls"] as JsonArray ?? [])
                    if (GrokUrl(Str(u)) is { } url) list.Add(new AssetRef(index, "generated-image", url, null, null));
                foreach (var u in raw["imageAttachments"] as JsonArray ?? [])
                    if (GrokUrl(Str(u) ?? Str(u?["url"]) ?? Str(u?["imageUrl"])) is { } url) list.Add(new AssetRef(index, "image", url, null, null));
                foreach (var id in raw["fileAttachments"] as JsonArray ?? [])
                    if (Str(id) is { Length: > 0 } s) list.Add(new AssetRef(index, "file", "grok-asset:" + s, null, null));
                foreach (var card in raw["cardAttachmentsJson"] as JsonArray ?? [])   // image cards are JSON strings
                {
                    JsonNode? c = null;
                    try { if (Str(card) is { } js) c = JsonNode.Parse(js); } catch (JsonException) { }
                    foreach (var s in c is null ? [] : Strings(c))
                        if (GrokUrl(s) is { } url) list.Add(new AssetRef(index, "generated-image", url, null, null));
                }
                break;
            case "gemini":
                foreach (var s in Strings(raw))
                    foreach (Match x in GoogleAsset.Matches(s.Replace("\\u003d", "=").Replace("\\u0026", "&")))
                        list.Add(new AssetRef(index, "image", x.Value, null, null));
                break;
            case "deepseek":
                foreach (var frag in raw["fragments"] as JsonArray ?? [])
                    foreach (var f in frag?["files"] as JsonArray ?? [])
                        if (Str(f?["id"]) is { Length: > 0 } id)
                            list.Add(new AssetRef(index, "file", "deepseek-file:" + id, Str(f!["file_name"]), null, Str(f["signed_path"])));
                break;
            case "aistudio":
                InlineData(raw, index, list);
                break;
        }
        return list;
    }

    /// <summary>AI Studio stores pasted/generated media inline as <c>[mimeType, base64]</c> pairs in its positional JSON.</summary>
    private static void InlineData(JsonNode node, int index, List<AssetRef> list)
    {
        if (node is JsonArray arr)
        {
            for (var i = 0; i + 1 < arr.Count; i++)
                if (Str(arr[i]) is { } mime && Regex.IsMatch(mime, @"^(image|audio|video|application)/[\w.+-]+$")
                    && Str(arr[i + 1]) is { Length: > 256 } data && Regex.IsMatch(data[..256], @"^[A-Za-z0-9+/=_-]+$"))
                    list.Add(new AssetRef(index, mime.StartsWith("image/") ? "image" : "file", "inline:" + Hash(data), null, mime, data));
            foreach (var c in arr) if (c is not null) InlineData(c, index, list);
        }
        else if (node is JsonObject obj)
            foreach (var kv in obj) if (kv.Value is not null) InlineData(kv.Value, index, list);
    }

    /// <summary>
    /// Saves the chat's assets and generated content and returns the chat with its asset manifest. Files already on disk (same source)
    /// are not fetched again; a failed asset is recorded with its error and never fails the chat.
    /// </summary>
    public static async Task<ExportedChat> AttachAsync(
        IPage page, IChatExporter exporter, ExportedChat chat, string root, Action<string>? log, CancellationToken ct = default)
    {
        var refs = Find(exporter.Provider, chat.Messages);
        var generated = GeneratedArtifacts.Find(exporter.Provider, chat.Messages);
        if (refs.Count == 0 && generated.Count == 0) return chat with { Assets = [] };

        var dirRel = Path.Combine(ChatExportWriter.SafeName(chat.Provider), "artifacts", ChatExportWriter.SafeName(chat.Id));
        var dir = Path.Combine(root, dirRel);
        // Earlier exports saved downloads in <chatId>_files; move those rather than fetch them again.
        var oldDir = Path.Combine(root, ChatExportWriter.SafeName(chat.Provider), ChatExportWriter.SafeName(chat.Id) + "_files");
        var result = new List<ExportedAsset>();
        string? claudeOrg = null;
        foreach (var r in refs)
        {
            ct.ThrowIfCancellationRequested();
            var hash = Hash(r.Source);
            var existing = Directory.Exists(dir) ? Directory.GetFiles(dir, $"*{hash}*").FirstOrDefault() : null;
            if (existing is null && Directory.Exists(oldDir) && Directory.GetFiles(oldDir, $"*{hash}*").FirstOrDefault() is { } old)
            {
                Directory.CreateDirectory(dir);
                existing = Path.Combine(dir, Path.GetFileName(old));
                File.Move(old, existing);
                if (!Directory.EnumerateFileSystemEntries(oldDir).Any()) Directory.Delete(oldDir);
            }
            if (existing is not null)
            {
                result.Add(new ExportedAsset(r.MessageIndex, r.Kind, r.Source, Rel(root, existing), r.Name, r.MimeType, new FileInfo(existing).Length));
                continue;
            }
            try
            {
                byte[] bytes; string? type; string? name = r.Name;
                if (r.Source.StartsWith("inline:", StringComparison.Ordinal))
                    (bytes, type) = (Convert.FromBase64String(r.Extra!.Replace('-', '+').Replace('_', '/')), r.MimeType);
                else if (r.Source.StartsWith("deepseek-file:", StringComparison.Ordinal) && string.IsNullOrEmpty(r.Extra))
                    throw new InvalidOperationException("DeepSeek gave no download path for this file; name and id are kept.");
                else
                {
                    await ExportThrottle.PauseAsync(600, ct);
                    if (exporter.Provider == "claude" && claudeOrg is null && r.Source.StartsWith("claude-", StringComparison.Ordinal))
                        claudeOrg = await ClaudeExporter.OrgAsync(page, ct);
                    var (url, headers, resolvedName) = await ResolveAsync(page, exporter, chat.Id, r, claudeOrg, ct);
                    name ??= resolvedName;
                    (bytes, type) = await FetchAsync(page, url, headers);
                }
                var file = Path.Combine(dir, $"{r.MessageIndex:D3}-{hash}-{FileName(name, type ?? r.MimeType, r.Kind)}");
                Directory.CreateDirectory(dir);
                await File.WriteAllBytesAsync(file, bytes, ct);
                result.Add(new ExportedAsset(r.MessageIndex, r.Kind, r.Source, Rel(root, file), name, type ?? r.MimeType, bytes.LongLength));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                result.Add(new ExportedAsset(r.MessageIndex, r.Kind, r.Source, Name: r.Name, MimeType: r.MimeType, Error: ex.Message));
            }
        }
        // Generated text and code is already in hand: just write it out.
        foreach (var g in generated)
        {
            var bytes = Encoding.UTF8.GetBytes(g.Content);
            var hash = Hash(g.Name + "\n" + g.Content);
            var file = Path.Combine(dir, $"{g.MessageIndex:D3}-{hash}-{FileName(g.Name, "text/plain", g.Kind)}");
            try
            {
                Directory.CreateDirectory(dir);
                await File.WriteAllBytesAsync(file, bytes, ct);
                result.Add(new ExportedAsset(g.MessageIndex, g.Kind, "generated:" + hash, Rel(root, file), g.Name, "text/plain", bytes.LongLength));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                result.Add(new ExportedAsset(g.MessageIndex, g.Kind, "generated:" + hash, Name: g.Name, Error: ex.Message));
            }
        }
        var failed = result.Count(a => a.Error is not null);
        log?.Invoke($"[{exporter.Provider}]      {result.Count - failed} of {result.Count} artifacts saved"
                    + (failed > 0 ? $" ({failed} not: {result.First(a => a.Error is not null).Error})" : "") + $" → {dirRel.Replace('\\', '/')}");
        return chat with { Assets = result };
    }

    /// <summary>Turns a reference into a downloadable URL (plus headers it needs) using the provider's own routes.</summary>
    private static async Task<(string Url, IReadOnlyDictionary<string, string>? Headers, string? Name)> ResolveAsync(
        IPage page, IChatExporter exporter, string chatId, AssetRef r, string? claudeOrg, CancellationToken ct)
    {
        var s = r.Source;
        switch (exporter.Provider)
        {
            case "chatgpt":
            {
                var headers = exporter is ChatGptExporter g ? await g.AuthHeadersAsync(page) : null;
                string api;
                if (s.StartsWith("sandbox:", StringComparison.Ordinal))
                    api = $"https://chatgpt.com/backend-api/conversation/{chatId}/interpreter/download?message_id={Uri.EscapeDataString(r.Extra ?? "")}&sandbox_path={Uri.EscapeDataString(s[8..])}";
                else
                {
                    var id = s.StartsWith("file-service://") ? s[15..] : s.StartsWith("sediment://") ? s[11..] : s;
                    api = $"https://chatgpt.com/backend-api/files/download/{Uri.EscapeDataString(id.Replace('#', '*'))}?conversation_id={chatId}&inline=false";
                }
                var meta = JsonNode.Parse(await InPageApi.GetAsync(page, api, headers, "chatgpt", ct));
                var url = Str(meta?["download_url"]) ?? throw new InvalidOperationException($"no download_url ({Str(meta?["status"]) ?? Str(meta?["error_code"]) ?? "?"})");
                return (Absolute("https://chatgpt.com", url), url.Contains("chatgpt.com") || url.StartsWith('/') ? headers : null, Str(meta?["file_name"]));
            }
            case "claude":
                if (s.StartsWith("claude-output:", StringComparison.Ordinal))
                    return ($"https://claude.ai/api/organizations/{claudeOrg}/conversations/{chatId}/wiggle/download-file?path={Uri.EscapeDataString(s[14..])}", null, null);
                if (s.StartsWith("claude-file:", StringComparison.Ordinal))
                    return ($"https://claude.ai/api/{claudeOrg}/files/{Uri.EscapeDataString(s[12..])}/preview", null, null);
                return (Absolute("https://claude.ai", s), null, null);
            case "grok":
                if (s.StartsWith("grok-asset:", StringComparison.Ordinal))
                {
                    var meta = JsonNode.Parse(await InPageApi.GetAsync(page, $"https://grok.com/rest/assets/{Uri.EscapeDataString(s[11..])}", null, "grok", ct));
                    var key = Str(meta?["key"]) ?? throw new InvalidOperationException("asset has no key (deleted?)");
                    return ("https://assets.grok.com/" + key, null, Str(meta?["name"]));
                }
                return (s, null, null);
            case "deepseek":   // as the web client builds it: files host + the signed path from the chat just read
                return ($"https://files.deepseeksvc.com/api{r.Extra}&ty=r", null, null);
            default:
                return (s, null, null);
        }
    }

    /// <summary>GET from inside the page; if the browser refuses (CORS on another host), retry through the context's
    /// request API, which carries the same cookies.</summary>
    private static async Task<(byte[] Bytes, string? Type)> FetchAsync(IPage page, string url, IReadOnlyDictionary<string, string>? headers)
    {
        try
        {
            var r = await page.EvaluateAsync<JsonElement>(
                @"async (a) => {
                    const sameOrigin = new URL(a.url, location.href).origin === location.origin;
                    const resp = await fetch(a.url, { headers: a.headers || {}, credentials: sameOrigin ? 'include' : 'omit' });
                    const type = resp.headers.get('content-type') || '';
                    if (!resp.ok) return { status: resp.status, type, data: null };
                    const buf = new Uint8Array(await resp.arrayBuffer());
                    let s = '';
                    for (let i = 0; i < buf.length; i += 0x8000) s += String.fromCharCode.apply(null, buf.subarray(i, i + 0x8000));
                    return { status: resp.status, type, data: btoa(s) };
                }",
                new Dictionary<string, object?> { ["url"] = url, ["headers"] = headers });
            var status = r.GetProperty("status").GetInt32();
            if (r.GetProperty("data").ValueKind == JsonValueKind.String)
                return (Convert.FromBase64String(r.GetProperty("data").GetString()!), NullIfEmpty(r.GetProperty("type").GetString()));
            if (status is not (401 or 403)) throw new InvalidOperationException($"HTTP {status}");
        }
        catch (PlaywrightException) { /* "Failed to fetch" (CORS / network): fall through to the context request */ }

        var resp = await page.Context.APIRequest.GetAsync(url, new APIRequestContextOptions
        {
            Headers = headers?.ToDictionary(kv => kv.Key, kv => kv.Value), Timeout = 120_000
        });
        if (!resp.Ok) throw new InvalidOperationException($"HTTP {resp.Status}");
        return (await resp.BodyAsync(), resp.Headers.TryGetValue("content-type", out var t) ? t : null);
    }

    private static string FileName(string? name, string? mime, string kind)
    {
        var baseName = string.IsNullOrWhiteSpace(name) ? kind : Path.GetFileName(name);
        baseName = ChatExportWriter.SafeName(baseName);
        if (baseName.Length > 80) baseName = baseName[..60] + baseName[^20..];
        if (Path.HasExtension(baseName)) return baseName;
        var ext = (mime ?? "").Split(';')[0].Trim().ToLowerInvariant() switch
        {
            "image/png" => ".png", "image/jpeg" or "image/jpg" => ".jpg", "image/webp" => ".webp", "image/gif" => ".gif",
            "image/svg+xml" => ".svg", "application/pdf" => ".pdf", "text/plain" => ".txt", "text/csv" => ".csv",
            "application/json" => ".json", "text/html" => ".html", "audio/mpeg" => ".mp3", "audio/wav" or "audio/x-wav" => ".wav",
            "video/mp4" => ".mp4", "application/zip" => ".zip", _ => ".bin"
        };
        return baseName + ext;
    }

    private static string? GrokUrl(string? s) =>
        s is null ? null : GrokPath.Match(s) is { Success: true } m ? "https://assets.grok.com/" + m.Groups[1].Value : null;

    private static string Absolute(string origin, string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme.StartsWith("http") ? url : origin + (url.StartsWith('/') ? url : "/" + url);

    private static string Rel(string root, string file) => Path.GetRelativePath(root, file).Replace('\\', '/');

    private static string Hash(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)))[..10].ToLowerInvariant();

    private static string? NullIfEmpty(string? s) => string.IsNullOrEmpty(s) ? null : s;

    private static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static IEnumerable<string> Strings(JsonNode node)
    {
        switch (node)
        {
            case JsonValue v when v.TryGetValue<string>(out var s): yield return s; break;
            case JsonArray a: foreach (var c in a) if (c is not null) foreach (var s in Strings(c)) yield return s; break;
            case JsonObject o: foreach (var kv in o) if (kv.Value is not null) foreach (var s in Strings(kv.Value)) yield return s; break;
        }
    }
}
