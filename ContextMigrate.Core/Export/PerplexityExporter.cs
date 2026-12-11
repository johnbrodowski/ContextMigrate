using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ContextMigrate.Core.Models;
using ContextMigrate.Core.Transports;
using ContextMigrate.Core.Transports.Api;
using Microsoft.Playwright;

namespace ContextMigrate.Core.Export;

/// <summary>Perplexity: <c>/rest/thread/list_ask_threads</c> (thread list) + <c>/rest/thread/{slug}</c>
/// (entries, paged with a cursor). Each entry is one question and its answer.</summary>
public sealed class PerplexityExporter : IChatExporter
{
    private const string Version = "version=2.18&source=default";
    private const int PageSize = 20;

    public string Provider => "perplexity";
    public string UrlMatch => "perplexity.ai";
    public string HomeUrl => "https://www.perplexity.ai/";
    public Action<string>? Log { get; set; }

    public async Task<bool> IsAuthenticatedAsync(IPage page)
    {
        if (!page.Url.Contains(UrlMatch, StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            var session = JsonNode.Parse(await InPageApi.GetAsync(page, "/api/auth/session", null, Provider));
            return session?["user"] is not null;
        }
        catch (Exception ex) when (ex is TransportException or JsonException) { return false; }
    }

    public async Task<IReadOnlyList<ChatSummary>> ListAsync(IPage page, bool includeArchived, CancellationToken ct = default,
        Func<ChatSummary, bool>? isCached = null)
    {
        var all = new Dictionary<string, ChatSummary>();
        var offset = 0;
        for (var pages = 0; pages < 500; pages++)
        {
            if (pages > 0) await ExportThrottle.PauseAsync(1500, ct);
            var body = JsonSerializer.Serialize(new { limit = PageSize, offset, ascending = false, search_term = "" });
            var items = JsonNode.Parse(await InPageApi.PostJsonAsync(page, "/rest/thread/list_ask_threads?" + Version, body, null, Provider, ct)) as JsonArray
                        ?? throw new TransportException(TransportKind.Api, "perplexity: unexpected chat list response");
            var parsed = items.Select(ParseItem).OfType<ChatSummary>().ToList();
            var added = parsed.Count(c => all.TryAdd(c.Id, c));
            offset += items.Count;
            if (added == 0 || items[^1]?["has_next_page"]?.GetValue<bool>() != true || ListPaging.ReachedCached(parsed, isCached)) break;
        }
        return all.Values.OrderByDescending(c => c.UpdatedAt).ToList();
    }

    public async Task<Session> ReadAsync(IPage page, ChatSummary chat, CancellationToken ct = default)
    {
        var entries = new List<JsonNode>();
        string? cursor = null;
        for (var pages = 0; pages < 200; pages++)
        {
            if (pages > 0) await ExportThrottle.PauseAsync(1500, ct);
            var url = $"/rest/thread/{Uri.EscapeDataString(chat.Id)}?{Version}&with_schematized_response=true&limit=100&from_first=true"
                      + "&supported_block_use_cases=answer_modes"
                      + (cursor is null ? "&offset=0" : "&cursor=" + Uri.EscapeDataString(cursor));
            var response = JsonNode.Parse(await InPageApi.GetAsync(page, url, null, Provider, ct));
            entries.AddRange((response?["entries"] as JsonArray ?? []).OfType<JsonNode>());
            cursor = response?["has_next_page"]?.GetValue<bool>() == true ? response["next_cursor"]?.ToString() : null;
            if (string.IsNullOrEmpty(cursor)) break;
        }
        var messages = ParseEntries(entries);
        if (messages.Count == 0) throw new TransportException(TransportKind.Api, "perplexity: the chat came back with no messages");
        return new Session(Provider, messages, messages[0].Timestamp ?? DateTimeOffset.UtcNow);
    }

    internal static ChatSummary? ParseItem(JsonNode? item)
    {
        if (item?["slug"]?.ToString() is not { Length: > 0 } slug) return null;
        var raw = (JsonObject)item.DeepClone();
        raw.Remove("read_write_token"); // grants write access to the thread
        return new ChatSummary(slug, item["title"]?.ToString() ?? "", null, Time(item["last_query_datetime"]),
            JsonSerializer.SerializeToElement(raw));
    }

    internal static IReadOnlyList<Message> ParseEntries(IEnumerable<JsonNode> entries)
    {
        var messages = new List<Message>();
        foreach (var entry in entries.OfType<JsonObject>())
        {
            var raw = (JsonObject)entry.DeepClone();
            raw.Remove("read_write_token");
            var element = JsonSerializer.SerializeToElement(raw);
            var at = Time(entry["entry_created_datetime"]);
            if (entry["query_str"]?.ToString() is { Length: > 0 } question)
                messages.Add(new Message(Role.User, question, messages.Count, at));
            if (Answer(entry) is { Length: > 0 } answer)
                messages.Add(new Message(Role.Assistant, answer, messages.Count, Time(entry["updated_datetime"]) ?? at, Raw: element));
        }
        return messages;
    }

    // "ask_text" holds the whole answer; some replies carry it only in numbered parts (ask_text_0_markdown, …).
    private static string Answer(JsonObject entry)
    {
        var blocks = (entry["blocks"] as JsonArray ?? [])
            .Where(b => b?["markdown_block"] is not null && b["intended_usage"]?.ToString().StartsWith("ask_text", StringComparison.Ordinal) == true)
            .ToList();
        var whole = blocks.FirstOrDefault(b => b!["intended_usage"]!.ToString() == "ask_text");
        return string.Join("\n\n", (whole is null ? blocks : [whole]).Select(b =>
        {
            var markdown = b!["markdown_block"]!;
            return markdown["answer"]?.ToString() ?? string.Concat((markdown["chunks"] as JsonArray ?? []).Select(c => c?.ToString()));
        }).Where(s => s.Length > 0));
    }

    private static DateTimeOffset? Time(JsonNode? n) =>
        DateTimeOffset.TryParse(n?.ToString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t) ? t : null;
}
