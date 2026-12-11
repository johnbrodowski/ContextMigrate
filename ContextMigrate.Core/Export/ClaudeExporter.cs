using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ContextMigrate.Core.Models;
using ContextMigrate.Core.Transports;
using ContextMigrate.Core.Transports.Api;
using Microsoft.Playwright;

namespace ContextMigrate.Core.Export;

/// <summary>Claude: <c>chat_conversations_v2</c> (the sidebar list, offset-paged) + the existing <see cref="ClaudeApiReader"/>.</summary>
public sealed class ClaudeExporter : IChatExporter
{
    private const int PageSize = 30;
    private static readonly Dictionary<string, string> Headers = new() { ["anthropic-client-platform"] = "web_claude_ai" };

    public string Provider => "claude";
    public string UrlMatch => "claude.ai";
    public string HomeUrl => "https://claude.ai/";
    public Action<string>? Log { get; set; }

    public async Task<bool> IsAuthenticatedAsync(IPage page) =>
        page.Url.Contains(UrlMatch, StringComparison.OrdinalIgnoreCase)
        && await page.EvaluateAsync<int>("async () => (await fetch('/api/account_profile', { credentials: 'include' })).status") == 200;

    public async Task<IReadOnlyList<ChatSummary>> ListAsync(IPage page, bool includeArchived, CancellationToken ct = default,
        Func<ChatSummary, bool>? isCached = null)
    {
        var org = ClaudeApi.ParseOrgUuid(await InPageApi.GetAsync(page, $"{ClaudePayloads.BaseUrl}/api/organizations", Headers, Provider, ct));
        var all = new Dictionary<string, ChatSummary>();
        foreach (var archived in includeArchived ? new[] { false, true } : new[] { false })
        {
            for (var offset = 0; ; )
            {
                if (offset > 0) await ExportThrottle.PauseAsync(1500, ct);
                var json = await InPageApi.GetAsync(page,
                    $"{ClaudePayloads.BaseUrl}/api/organizations/{org}/chat_conversations_v2?limit={PageSize}&offset={offset}" +
                    $"&archived={(archived ? "true" : "false")}&consistency=strong", Headers, Provider, ct);
                var root = JsonNode.Parse(json);
                var data = root?["data"] as JsonArray ?? [];
                var parsed = data.Select(ParseItem).OfType<ChatSummary>().ToList();
                foreach (var s in parsed) all[s.Id] = s;
                offset += data.Count;
                if (data.Count == 0 || root?["has_more"]?.GetValue<bool>() != true || ListPaging.ReachedCached(parsed, isCached)) break;
            }
        }
        return all.Values.OrderByDescending(c => c.UpdatedAt).ToList();
    }

    /// <summary>The signed-in organization's uuid (file and created-file routes are under it).</summary>
    internal static async Task<string> OrgAsync(IPage page, CancellationToken ct = default) =>
        ClaudeApi.ParseOrgUuid(await InPageApi.GetAsync(page, $"{ClaudePayloads.BaseUrl}/api/organizations", Headers, "claude", ct));

    public Task<Session> ReadAsync(IPage page, ChatSummary chat, CancellationToken ct = default) =>
        new ClaudeApiReader().ReadAsync(new ChatContext { Page = page, ConversationId = chat.Id }, ct);

    internal static ChatSummary? ParseItem(JsonNode? c)
    {
        if (c?["uuid"]?.GetValue<string>() is not { Length: > 0 } id) return null;
        return new ChatSummary(id, c["name"]?.GetValue<string>() ?? "", Date(c["created_at"]), Date(c["updated_at"]),
            JsonSerializer.SerializeToElement(c));
    }

    internal static DateTimeOffset? Date(JsonNode? n) =>
        n is JsonValue v && v.TryGetValue<string>(out var s)
        && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d) ? d : null;
}
