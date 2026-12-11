using System.Text.Json;
using ContextMigrate.Core.Models;
using ContextMigrate.Core.Transports;
using ContextMigrate.Core.Transports.Api;
using Microsoft.Playwright;

namespace ContextMigrate.Core.Export;

/// <summary>
/// Gemini: positional <c>batchexecute</c> RPCs replayed in the logged-in page — <c>MaZiqc</c> (sidebar list,
/// token-paged) and <c>hNvQHb</c> (open chat: a list of turns, newest first). The <c>at</c>/<c>bl</c>/<c>f.sid</c>
/// tokens are scraped from <c>/app</c>.
/// </summary>
public sealed class GeminiExporter : IChatExporter
{
    private const int ListPageSize = 23;
    private const int TurnPageSize = 10;
    private const int MaxPages = 300;
    private (string At, string Bl, string FSid)? _tokens;

    public Action<string>? Log { get; set; }

    public string Provider => "gemini";
    public string UrlMatch => "gemini.google.com";
    public string HomeUrl => "https://gemini.google.com/app";

    public async Task<bool> IsAuthenticatedAsync(IPage page)
    {
        if (!page.Url.Contains(UrlMatch, StringComparison.OrdinalIgnoreCase)) return false;
        _tokens = null;
        return await Tokens(page, CancellationToken.None) is not null;
    }

    public async Task<IReadOnlyList<ChatSummary>> ListAsync(IPage page, bool includeArchived, CancellationToken ct = default,
        Func<ChatSummary, bool>? isCached = null)
    {
        var all = new Dictionary<string, ChatSummary>();
        string? token = null;
        for (var pageNo = 0; pageNo < 500; pageNo++)
        {
            if (pageNo > 0) await ExportThrottle.PauseAsync(1500, ct);
            var args = JsonSerializer.Serialize(new object?[] { ListPageSize, token, new object?[] { null, null, 1, null, null, null, null, null, null, 1 } });
            var payload = await CallAsync(page, "MaZiqc", args, ct);
            var (items, next) = ParseList(payload);
            var before = all.Count;
            foreach (var s in items) all[s.Id] = s;
            if (all.Count == before || string.IsNullOrEmpty(next)) break;   // no new chats → last page
            if (ListPaging.ReachedCached(items, isCached)) break;
            token = next;
        }
        return all.Values.OrderByDescending(c => c.UpdatedAt).ToList();
    }

    public async Task<Session> ReadAsync(IPage page, ChatSummary chat, CancellationToken ct = default)
    {
        // Same paging the web client does when you scroll up: 10 turns per call, newest first, and each
        // response carries the cursor for the next (older) page in payload[1] — null on the last page.
        var turns = new List<JsonElement>();
        var seen = new HashSet<string>();
        string? cursor = null;
        for (var pageNo = 0; pageNo < MaxPages; pageNo++)
        {
            if (pageNo > 0) await ExportThrottle.PauseAsync(1500, ct);
            var args = JsonSerializer.Serialize(new object?[] { chat.Id, TurnPageSize, cursor, 1, new[] { 1 }, new[] { 4, 12 }, null, 1 });
            var payload = await CallAsync(page, "hNvQHb", args, ct);
            var added = 0;
            if (payload.ValueKind == JsonValueKind.Array && payload.GetArrayLength() > 0 && payload[0].ValueKind == JsonValueKind.Array)
                foreach (var t in payload[0].EnumerateArray())
                    if (seen.Add(TurnId(t))) { turns.Add(t.Clone()); added++; }
            var next = payload.ValueKind == JsonValueKind.Array && payload.GetArrayLength() > 1 && payload[1].ValueKind == JsonValueKind.String
                ? payload[1].GetString() : null;
            if (added == 0 || string.IsNullOrEmpty(next) || next == cursor) break;   // last page
            cursor = next;
            if (pageNo == MaxPages - 1) Log?.Invoke($"[gemini] WARNING {chat.Id}: stopped after {MaxPages} pages — older turns are NOT exported.");
        }
        return new Session(Provider, ParseMessages(turns), DateTimeOffset.UtcNow);
    }

    private static string TurnId(JsonElement t) =>
        t.ValueKind == JsonValueKind.Array && t.GetArrayLength() > 0 && t[0].ValueKind == JsonValueKind.Array && t[0].GetArrayLength() > 1
        && t[0][1].ValueKind == JsonValueKind.String ? t[0][1].GetString()! : t.GetRawText();

    private async Task<(string At, string Bl, string FSid)?> Tokens(IPage page, CancellationToken ct)
    {
        if (_tokens is not null) return _tokens;
        var html = await InPageApi.GetAsync(page, $"{GeminiPayloads.BaseUrl}/app", null, Provider, ct);
        var at = GeminiPayloads.AtToken().Match(html);
        var bl = GeminiPayloads.BlToken().Match(html);
        var fsid = GeminiPayloads.FSidToken().Match(html);
        if (!at.Success || at.Groups[1].Value.Length == 0 || !bl.Success) return null;
        return _tokens = (at.Groups[1].Value, bl.Groups[1].Value, fsid.Success ? fsid.Groups[1].Value : "");
    }

    /// <summary>One batchexecute call; returns the decoded inner payload of the matching <c>wrb.fr</c> envelope.</summary>
    private async Task<JsonElement> CallAsync(IPage page, string rpcId, string argsJson, CancellationToken ct)
    {
        var t = await Tokens(page, ct) ?? throw new TransportException(TransportKind.Api, "Gemini: could not scrape at/bl tokens (not signed in).");
        var fReq = JsonSerializer.Serialize(new object?[] { new object?[] { new object?[] { rpcId, argsJson, null, "generic" } } });
        var url = $"{GeminiPayloads.BaseUrl}/_/BardChatUi/data/batchexecute?rpcids={rpcId}&source-path=/app" +
                  $"&bl={Uri.EscapeDataString(t.Bl)}&f.sid={Uri.EscapeDataString(t.FSid)}&hl=en&_reqid={Random.Shared.Next(100000, 999999)}&rt=c";
        var body = $"f.req={Uri.EscapeDataString(fReq)}&at={Uri.EscapeDataString(t.At)}&";
        var raw = await InPageApi.PostJsonAsync(page, url, body, new Dictionary<string, string>
        {
            ["content-type"] = "application/x-www-form-urlencoded;charset=UTF-8",
            ["x-same-domain"] = "1"
        }, Provider, ct);
        return ExtractPayload(raw, rpcId)
            ?? throw new TransportException(TransportKind.Api, $"Gemini {rpcId}: no wrb.fr payload in response (schema changed or not signed in).");
    }

    /// <summary>Finds <c>["wrb.fr","&lt;rpcId&gt;","&lt;json&gt;"]</c> in a <c>)]}'</c>-prefixed chunked response.</summary>
    internal static JsonElement? ExtractPayload(string raw, string rpcId)
    {
        foreach (var line in raw.Split('\n'))
        {
            var s = line.Trim();
            if (s.Length < 2 || s[0] != '[') continue;
            try
            {
                using var doc = JsonDocument.Parse(s);
                foreach (var env in doc.RootElement.EnumerateArray())
                {
                    if (env.ValueKind == JsonValueKind.Array && env.GetArrayLength() >= 3
                        && env[0].ValueKind == JsonValueKind.String && env[0].GetString() == "wrb.fr"
                        && env[1].ValueKind == JsonValueKind.String && env[1].GetString() == rpcId
                        && env[2].ValueKind == JsonValueKind.String)
                        return JsonDocument.Parse(env[2].GetString()!).RootElement.Clone();
                }
            }
            catch (JsonException) { /* length line or partial chunk */ }
        }
        return null;
    }

    /// <summary>List payload: <c>[null, nextToken, [[id, title, null, null, null, [sec, nanos], …], …]]</c>.</summary>
    internal static (List<ChatSummary> Items, string? NextToken) ParseList(JsonElement payload)
    {
        var items = new List<ChatSummary>();
        if (payload.ValueKind != JsonValueKind.Array || payload.GetArrayLength() < 3) return (items, null);
        var next = payload[1].ValueKind == JsonValueKind.String ? payload[1].GetString() : null;
        if (payload[2].ValueKind != JsonValueKind.Array) return (items, next);
        foreach (var c in payload[2].EnumerateArray())
        {
            if (c.ValueKind != JsonValueKind.Array || c.GetArrayLength() < 2 || c[0].ValueKind != JsonValueKind.String) continue;
            var id = c[0].GetString()!;
            var title = c[1].ValueKind == JsonValueKind.String ? c[1].GetString()! : "";
            var updated = c.GetArrayLength() > 5 ? Stamp(c[5]) : null;
            items.Add(new ChatSummary(id, title, null, updated, c.Clone()));
        }
        return (items, next);
    }

    /// <summary>Read payload: <c>[[turn, …], …]</c> newest first; turn = <c>[ids, ids, [[userText], …],
    /// [[candidate, …], null, null, chosenId, …], …, [sec, nanos]]</c> and candidate = <c>[id, [replyText], …]</c>.</summary>
    internal static IReadOnlyList<Message> ParseMessages(JsonElement payload) =>
        ParseMessages(payload.ValueKind == JsonValueKind.Array && payload.GetArrayLength() > 0 && payload[0].ValueKind == JsonValueKind.Array
            ? payload[0].EnumerateArray().ToList() : []);

    internal static IReadOnlyList<Message> ParseMessages(IEnumerable<JsonElement> rawTurns)
    {
        var turns = new List<(DateTimeOffset? Ts, string? User, string? Reply, JsonElement Raw)>();
        foreach (var t in rawTurns)
        {
            if (t.ValueKind != JsonValueKind.Array || t.GetArrayLength() < 4) continue;
            turns.Add((Stamp(t[t.GetArrayLength() - 1]), UserText(t[2]), ReplyText(t[3]), t.Clone()));
        }
        var result = new List<Message>();
        foreach (var t in turns.OrderBy(t => t.Ts ?? DateTimeOffset.MinValue))
        {
            if (!string.IsNullOrEmpty(t.User)) result.Add(new Message(Role.User, t.User, result.Count, t.Ts, null, t.Raw));
            if (!string.IsNullOrEmpty(t.Reply)) result.Add(new Message(Role.Assistant, t.Reply, result.Count, t.Ts, null, t.Raw));
        }
        return result;
    }

    private static string? UserText(JsonElement e) =>
        e.ValueKind == JsonValueKind.Array && e.GetArrayLength() > 0 && e[0].ValueKind == JsonValueKind.Array
        && e[0].GetArrayLength() > 0 && e[0][0].ValueKind == JsonValueKind.String ? e[0][0].GetString() : null;

    private static string? ReplyText(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Array || e.GetArrayLength() == 0 || e[0].ValueKind != JsonValueKind.Array) return null;
        var chosen = e.GetArrayLength() > 3 && e[3].ValueKind == JsonValueKind.String ? e[3].GetString() : null;
        JsonElement? pick = null;
        foreach (var cand in e[0].EnumerateArray())
        {
            if (cand.ValueKind != JsonValueKind.Array || cand.GetArrayLength() < 2) continue;
            pick ??= cand;
            if (chosen is not null && cand[0].ValueKind == JsonValueKind.String && cand[0].GetString() == chosen) { pick = cand; break; }
        }
        return pick is { } p && p[1].ValueKind == JsonValueKind.Array && p[1].GetArrayLength() > 0
               && p[1][0].ValueKind == JsonValueKind.String ? p[1][0].GetString() : null;
    }

    private static DateTimeOffset? Stamp(JsonElement e) =>
        e.ValueKind == JsonValueKind.Array && e.GetArrayLength() >= 1 && e[0].TryGetInt64(out var sec)
            ? DateTimeOffset.FromUnixTimeSeconds(sec).AddTicks(e.GetArrayLength() > 1 && e[1].TryGetInt64(out var ns) ? ns / 100 : 0)
            : null;
}
