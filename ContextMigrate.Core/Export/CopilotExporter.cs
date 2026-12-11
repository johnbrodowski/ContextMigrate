using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ContextMigrate.Core.Models;
using ContextMigrate.Core.Transports;
using ContextMigrate.Core.Transports.Api;
using Microsoft.Playwright;

namespace ContextMigrate.Core.Export;

/// <summary>Microsoft Copilot (copilot.com). The sidebar list is embedded in the <c>/chat</c> page
/// (<c>__staticRouterHydrationData</c>); a chat is read from <c>/chat/conversation/{id}</c> asked for as the web
/// client does, which answers with one JSON object per line.</summary>
public sealed partial class CopilotExporter : IChatExporter
{
    public string Provider => "copilot";
    public string UrlMatch => "copilot.com";
    public string HomeUrl => "https://copilot.com/chat";
    public Action<string>? Log { get; set; }

    public async Task<bool> IsAuthenticatedAsync(IPage page)
    {
        if (!page.Url.Contains(UrlMatch, StringComparison.OrdinalIgnoreCase)) return false;
        try { return ParseHistory(await GetPageAsync(page)) is not null; }
        catch (TransportException) { return false; }
    }

    public async Task<IReadOnlyList<ChatSummary>> ListAsync(IPage page, bool includeArchived, CancellationToken ct = default,
        Func<ChatSummary, bool>? isCached = null)
    {
        var history = ParseHistory(await GetPageAsync(page, ct))
            ?? throw new TransportException(TransportKind.Api, "copilot: no chat list in the page (not signed in?)");
        // A sync cursor means the page carried only the first part of the list. No account seen so far had one.
        if (history["syncState"]?.ToString() is { Length: > 0 })
            Log?.Invoke("[copilot] the site holds more chats than it put in the page; older ones are not listed.");
        return ParseList(history);
    }

    public async Task<Session> ReadAsync(IPage page, ChatSummary chat, CancellationToken ct = default)
    {
        var body = await InPageApi.GetAsync(page, "/chat/conversation/" + Uri.EscapeDataString(chat.Id),
            new Dictionary<string, string> { ["accept"] = "application/json", ["x-route-id"] = "chat-history", ["x-streaming"] = "true" },
            Provider, ct);
        var (messages, complete) = ParseConversation(body);
        if (messages.Count == 0) throw new TransportException(TransportKind.Api, "copilot: the chat came back with no messages");
        if (!complete) Log?.Invoke($"[copilot] '{chat.Title}' may be cut short: the site did not mark the last page.");
        return new Session(Provider, messages, chat.CreatedAt ?? DateTimeOffset.UtcNow);
    }

    private Task<string> GetPageAsync(IPage page, CancellationToken ct = default) =>
        InPageApi.GetAsync(page, "/chat", new Dictionary<string, string> { ["accept"] = "text/html" }, Provider, ct);

    [GeneratedRegex("""__staticRouterHydrationData\s*=\s*JSON\.parse\(("(?:[^"\\]|\\.)*")\)""")]
    private static partial Regex HydrationData();

    internal static JsonNode? ParseHistory(string html)
    {
        var match = HydrationData().Match(html);
        if (!match.Success) return null;
        try
        {
            var data = JsonNode.Parse(JsonSerializer.Deserialize<string>(match.Groups[1].Value)!);
            var queries = data?["loaderData"]?["root"]?["__queryState"]?["queries"] as JsonArray;
            return queries?.Select(q => q?["state"]?["data"] is JsonObject d ? d["conversationPageHistoryList"] : null)
                .FirstOrDefault(h => h is not null);
        }
        catch (JsonException) { return null; }
    }

    internal static IReadOnlyList<ChatSummary> ParseList(JsonNode history) =>
        (history["chats"] as JsonArray ?? [])
            .Where(c => c?["isMessageless"]?.GetValue<bool>() != true && c?["conversationId"] is not null)
            .Select(c => new ChatSummary(c!["conversationId"]!.GetValue<string>(), c["chatName"]?.GetValue<string>() ?? "",
                Time(c["createTimeUtc"]), Time(c["updateTimeUtc"]), JsonSerializer.SerializeToElement(c)))
            .OrderByDescending(c => c.UpdatedAt)
            .ToList();

    internal static (IReadOnlyList<Message> Messages, bool Complete) ParseConversation(string ndjson)
    {
        var found = new List<(Role Role, string Text, DateTimeOffset? At, JsonObject Raw)>();
        var seen = new HashSet<string>();
        var complete = false;
        foreach (var line in ndjson.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var node = JsonNode.Parse(line);
            if (node?["isLastPage"]?.GetValue<bool>() == true) complete = true;
            foreach (var m in node?["messages"] as JsonArray ?? [])
            {
                // Besides the two speakers the stream carries tool context and progress notes (they have a messageType).
                if (m is not JsonObject o || o["messageType"]?.ToString() is { Length: > 0 } and not "Chat") continue;
                Role? role = o["author"]?.ToString() switch { "user" => Role.User, "bot" => Role.Assistant, _ => null };
                if (role is null || o["text"]?.ToString() is not { Length: > 0 } text) continue;
                if (o["messageId"]?.ToString() is { Length: > 0 } id && !seen.Add(id)) continue;
                var raw = (JsonObject)o.DeepClone();
                raw.Remove("locationInfo"); // where the user was; no part of the chat
                var at = DateTimeOffset.TryParse(o["createdAt"]?.ToString(), CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal, out var t) ? t : (DateTimeOffset?)null;
                found.Add((role.Value, text, at, raw));
            }
        }
        // Pages arrive newest first; OrderBy is stable, so equal or missing times keep their order.
        var messages = found.OrderBy(f => f.At)
            .Select((f, i) => new Message(f.Role, f.Text, i, f.At, Raw: JsonSerializer.SerializeToElement(f.Raw)))
            .ToList();
        return (messages, complete);
    }

    private static DateTimeOffset? Time(JsonNode? n) =>
        n is JsonValue v && v.TryGetValue<double>(out var x) && x > 0
            ? DateTimeOffset.FromUnixTimeMilliseconds((long)(x < 100_000_000_000 ? x * 1000 : x))
            : null;
}
