using System.Text.Json;
using System.Text.Json.Serialization;

namespace ContextMigrate.Core.Export;

/// <summary>
/// Writes the export tree:
/// <c>&lt;root&gt;/&lt;provider&gt;/&lt;id&gt;.json</c> (full fidelity, incl. provider Raw),
/// <c>&lt;root&gt;/index.json</c> (one row per chat, merged across runs) and
/// <c>&lt;root&gt;/messages.jsonl</c> (one message per line, rebuilt from the per-chat files — the file
/// RAG ingesters load).
/// </summary>
public sealed class ChatExportWriter
{
    internal static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    private static readonly JsonSerializerOptions LineOptions = new(JsonOptions) { WriteIndented = false };

    private readonly Dictionary<(string Provider, string Id), ExportIndexEntry> _index = new();

    public string Root { get; }
    private string IndexPath => Path.Combine(Root, "index.json");
    private string JsonlPath => Path.Combine(Root, "messages.jsonl");

    public ChatExportWriter(string root)
    {
        Root = Path.GetFullPath(root);
        Directory.CreateDirectory(Root);
        if (File.Exists(IndexPath))
        {
            try
            {
                var rows = JsonSerializer.Deserialize<List<ExportIndexEntry>>(File.ReadAllText(IndexPath), JsonOptions);
                foreach (var r in rows ?? []) _index[(r.Provider, r.Id)] = r;
            }
            catch (JsonException) { /* corrupt index → treat as empty; chats are re-exported */ }
        }

        // An interrupted run writes chat files but not the index (saved in Finish): adopt those files so a
        // resume doesn't re-request chats that are already on disk.
        foreach (var file in Directory.EnumerateFiles(Root, "*.json", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(Root, file).Replace('\\', '/');
            if (relative.Equals("index.json", StringComparison.OrdinalIgnoreCase)) continue;
            // Chat files are exactly <provider>/<id>.json; skip the saved lists, converted outputs and downloaded assets.
            if (relative.Count(c => c == '/') != 1
                || relative.StartsWith(ChatListCache.FolderName + "/", StringComparison.OrdinalIgnoreCase)
                || relative.StartsWith(ChatConverters.FolderName + "/", StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                var chat = JsonSerializer.Deserialize<ExportedChat>(File.ReadAllText(file), JsonOptions);
                if (chat is null || string.IsNullOrEmpty(chat.Provider) || string.IsNullOrEmpty(chat.Id)) continue;
                if (_index.ContainsKey((chat.Provider, chat.Id))) continue;
                _index[(chat.Provider, chat.Id)] = new ExportIndexEntry(
                    chat.Provider, chat.Id, chat.Title, chat.CreatedAt, chat.UpdatedAt, chat.ExportedAt, chat.Messages.Count, relative,
                    chat.Assets?.Count);
            }
            catch (JsonException) { /* not one of ours */ }
        }
    }

    /// <summary>True when this chat was already exported at the same <c>UpdatedAt</c> and its file still exists.</summary>
    public bool IsUpToDate(string provider, ChatSummary chat) =>
        chat.UpdatedAt is { } updated
        && _index.TryGetValue((provider, chat.Id), out var row)
        && row.UpdatedAt == updated
        && File.Exists(Path.Combine(Root, row.File));

    /// <summary>True when an exported copy exists whose <c>UpdatedAt</c> is the same as or newer than <paramref name="updated"/>
    /// (2 s tolerance for float-epoch vs ISO rounding), so an import never clobbers a browser-exported chat.</summary>
    public bool HasAtLeastAsNew(string provider, string id, DateTimeOffset? updated) =>
        updated is { } u
        && _index.TryGetValue((provider, id), out var row)
        && row.UpdatedAt is { } have && have >= u - TimeSpan.FromSeconds(2)
        && File.Exists(Path.Combine(Root, row.File));

    /// <summary>Index rows already exported for a provider, newest first.</summary>
    public IReadOnlyList<ExportIndexEntry> Entries(string provider) =>
        _index.Values.Where(r => r.Provider.Equals(provider, StringComparison.OrdinalIgnoreCase))
              .OrderByDescending(r => r.UpdatedAt).ToList();

    /// <summary>All indexed chats across every provider, newest first.</summary>
    public IReadOnlyList<ExportIndexEntry> AllEntries() =>
        _index.Values.OrderByDescending(r => r.UpdatedAt).ToList();

    /// <summary>True when a chat file for this id exists on disk (whatever its age).</summary>
    public bool Has(string provider, string id) =>
        _index.TryGetValue((provider, id), out var row) && File.Exists(Path.Combine(Root, row.File));

    /// <summary>Loads an already-exported chat from disk, or null when it isn't there / can't be read.</summary>
    public ExportedChat? TryRead(string provider, string id)
    {
        if (!_index.TryGetValue((provider, id), out var row)) return null;
        var file = Path.Combine(Root, row.File);
        if (!File.Exists(file)) return null;
        try { return JsonSerializer.Deserialize<ExportedChat>(File.ReadAllText(file), JsonOptions); }
        catch (JsonException) { return null; }
    }

    public void WriteChat(ExportedChat chat)
    {
        var relative = Path.Combine(SafeName(chat.Provider), SafeName(chat.Id) + ".json");
        var path = Path.Combine(Root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(chat, JsonOptions));
        _index[(chat.Provider, chat.Id)] = new ExportIndexEntry(
            chat.Provider, chat.Id, chat.Title, chat.CreatedAt, chat.UpdatedAt, chat.ExportedAt,
            chat.Messages.Count, relative.Replace('\\', '/'), chat.Assets?.Count);
    }

    /// <summary>True when the chat's images/files were never fetched (exported before asset download, or with it off).</summary>
    public bool NeedsAssets(string provider, string id) =>
        _index.TryGetValue((provider, id), out var row) && row.AssetCount is null;

    /// <summary>Persists <c>index.json</c> and rebuilds <c>messages.jsonl</c> from every indexed chat file.</summary>
    public void Finish()
    {
        var rows = _index.Values.OrderBy(r => r.Provider).ThenByDescending(r => r.UpdatedAt).ToList();
        File.WriteAllText(IndexPath, JsonSerializer.Serialize(rows, JsonOptions));

        using var writer = new StreamWriter(JsonlPath, append: false, new System.Text.UTF8Encoding(false));
        foreach (var row in rows)
        {
            var file = Path.Combine(Root, row.File);
            if (!File.Exists(file)) continue;
            var chat = JsonSerializer.Deserialize<ExportedChat>(File.ReadAllText(file), JsonOptions);
            if (chat is null) continue;
            foreach (var m in chat.Messages)
            {
                writer.WriteLine(JsonSerializer.Serialize(new
                {
                    id = $"{chat.Provider}:{chat.Id}:{m.Index}",
                    provider = chat.Provider,
                    chatId = chat.Id,
                    chatTitle = chat.Title,
                    chatCreatedAt = chat.CreatedAt,
                    chatUpdatedAt = chat.UpdatedAt,
                    index = m.Index,
                    role = m.Role,
                    content = m.Content,
                    timestamp = m.Timestamp
                }, LineOptions));
            }
        }
    }

    internal static string SafeName(string value)
    {
        var bad = Path.GetInvalidFileNameChars();
        var cleaned = new string(value.Select(c => bad.Contains(c) ? '_' : c).ToArray()).Trim();
        return string.IsNullOrEmpty(cleaned) ? "chat" : cleaned;
    }
}
