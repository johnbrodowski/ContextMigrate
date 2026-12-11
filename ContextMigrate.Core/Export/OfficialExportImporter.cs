using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ContextMigrate.Core.Transports.Api;

namespace ContextMigrate.Core.Export;

/// <summary>
/// Imports a provider's own "export your data" download (no browser, no network) into the same
/// <c>&lt;provider&gt;/&lt;id&gt;.json</c> + <c>index.json</c> + <c>messages.jsonl</c> layout the browser export writes.
/// Input is the downloaded .zip, an extracted folder, or a single conversations .json file.
/// Formats are community-documented (neither provider publishes a schema): ChatGPT
/// <c>conversations*.json</c> = array of <c>{id|conversation_id, title, create_time, update_time, mapping, current_node}</c>
/// (epoch seconds; message tree); Claude <c>conversations.json</c> = array of
/// <c>{uuid, name, created_at, updated_at, chat_messages[{sender, text|content[], created_at}]}</c>.
/// </summary>
public static class OfficialExportImporter
{
    public static readonly IReadOnlyList<string> Providers = ["chatgpt", "claude"];

    private static readonly Regex ConversationFile =
        new(@"^conversations(-\d+)?\.json$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static async Task<ExportResult> ImportAsync(
        string provider, string path, ChatExportWriter writer, bool force, Action<string> log, CancellationToken ct = default)
    {
        provider = provider.ToLowerInvariant();
        Func<JsonElement, ExportedChat?> map = provider switch
        {
            "chatgpt" => MapChatGpt,
            "claude" => MapClaude,
            _ => throw new ArgumentException($"No official-export importer for '{provider}'. Supported: {string.Join(", ", Providers)}.")
        };

        int listed = 0, imported = 0, skipped = 0, failed = 0;
        try
        {
            foreach (var (name, open) in ConversationFiles(path))
            {
                log($"[{provider}] reading {name}");
                await using var stream = open();
                await foreach (var el in JsonSerializer.DeserializeAsyncEnumerable<JsonElement>(stream, cancellationToken: ct))
                {
                    listed++;
                    try
                    {
                        var chat = el.ValueKind == JsonValueKind.Object ? map(el) : null;
                        if (chat is null) { failed++; log($"[{provider}] item {listed}: no conversation id, skipped."); continue; }
                        if (!force && writer.HasAtLeastAsNew(provider, chat.Id, chat.UpdatedAt)) { skipped++; continue; }
                        writer.WriteChat(chat);
                        imported++;
                        if (imported % 100 == 0) log($"[{provider}] {imported} imported…");
                    }
                    catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
                    {
                        failed++;
                        log($"[{provider}] item {listed} FAILED: {ex.Message}");
                    }
                }
            }
        }
        finally { writer.Finish(); }
        return new ExportResult(listed, imported, skipped, failed);
    }

    /// <summary>Yields (display name, opener) for each conversations file in a zip, folder or single file.</summary>
    internal static IEnumerable<(string Name, Func<Stream> Open)> ConversationFiles(string path)
    {
        var found = false;
        if (Directory.Exists(path))
        {
            foreach (var f in Directory.EnumerateFiles(path, "*.json", SearchOption.AllDirectories)
                         .Where(f => ConversationFile.IsMatch(Path.GetFileName(f))).OrderBy(f => f, StringComparer.Ordinal))
            {
                found = true;
                var file = f;
                yield return (file, () => File.OpenRead(file));
            }
        }
        else if (path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && File.Exists(path))
        {
            using var zip = ZipFile.OpenRead(path);
            foreach (var e in zip.Entries.Where(e => ConversationFile.IsMatch(e.Name)).OrderBy(e => e.FullName, StringComparer.Ordinal))
            {
                found = true;
                var entry = e;
                yield return (entry.FullName, () => entry.Open());
            }
        }
        else if (File.Exists(path))
        {
            found = true;
            yield return (path, () => File.OpenRead(path));
        }
        if (!found)
            throw new FileNotFoundException($"No conversations*.json found in '{path}' (expected the downloaded .zip, its extracted folder, or a conversations .json file).");
    }

    internal static ExportedChat? MapChatGpt(JsonElement el)
    {
        var id = Str(el, "conversation_id") ?? Str(el, "id");
        if (string.IsNullOrEmpty(id)) return null;
        var messages = ChatGptExporter.ParseMessages(el.GetRawText());
        return new ExportedChat("chatgpt", id, Str(el, "title") ?? "", Epoch(el, "create_time"), Epoch(el, "update_time"),
            DateTimeOffset.UtcNow, messages, Metadata(el, "mapping"));
    }

    internal static ExportedChat? MapClaude(JsonElement el)
    {
        var id = Str(el, "uuid");
        if (string.IsNullOrEmpty(id)) return null;
        var messages = ClaudeApiReader.ParseMessages(el.GetRawText());
        return new ExportedChat("claude", id, Str(el, "name") ?? "", Iso(el, "created_at"), Iso(el, "updated_at"),
            DateTimeOffset.UtcNow, messages, Metadata(el, "chat_messages"));
    }

    private static string? Str(JsonElement el, string name) =>
        el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static DateTimeOffset? Epoch(JsonElement el, string name) =>
        el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var secs)
            ? DateTimeOffset.FromUnixTimeMilliseconds((long)(secs * 1000)) : null;

    private static DateTimeOffset? Iso(JsonElement el, string name) =>
        Str(el, name) is { } s && DateTimeOffset.TryParse(s, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeUniversal, out var d) ? d : null;

    /// <summary>The conversation's own fields without the bulky message payload (kept per message as <c>raw</c>).</summary>
    private static JsonElement? Metadata(JsonElement el, string dropProperty)
    {
        if (JsonNode.Parse(el.GetRawText()) is not JsonObject obj) return null;
        obj.Remove(dropProperty);
        return JsonSerializer.SerializeToElement(obj);
    }
}
