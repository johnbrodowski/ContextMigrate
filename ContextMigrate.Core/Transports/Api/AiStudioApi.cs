using System.Text.Json;
using System.Text.Json.Nodes;
using ContextMigrate.Core.Models;
using Microsoft.Playwright;

namespace ContextMigrate.Core.Transports.Api;

/// <summary>
/// Google AI Studio (aistudio.google.com) internal API, from <c>HARs/google-ai-studio.har</c>. The web client
/// calls <c>alkalimakersuite-pa.clients6.google.com/$rpc/…MakerSuiteService/&lt;Method&gt;</c> with
/// <c>application/json+protobuf</c> bodies (positional JSON arrays), the page's public API key
/// (<c>x-goog-api-key</c>, from <c>WIZ_global_data.WIu0Nc</c>) and Google's cookie-derived
/// <c>Authorization: SAPISIDHASH …</c> header. All of that is reproduced inside the signed-in page.
/// <para>Chats are Drive-backed "prompts": <c>ListPrompts</c> pages the library, <c>ResolveDriveResource</c>
/// returns one prompt with its chunk list. Sends stay on the DOM (generation is not in the HAR).</para>
/// </summary>
internal static class AiStudioApi
{
    public const string Origin = "https://aistudio.google.com";
    private const string RpcBase =
        "https://alkalimakersuite-pa.clients6.google.com/$rpc/google.internal.alkali.applications.makersuite.v1.MakerSuiteService/";
    // The page's own web key (WIZ_global_data) is used when it exposes one. Optional override/fallback for when
    // it does not: set CONTEXTMIGRATE_AISTUDIO_API_KEY. No key is bundled in the source.
    private static readonly string FallbackApiKey =
        Environment.GetEnvironmentVariable("CONTEXTMIGRATE_AISTUDIO_API_KEY") ?? "";

    /// <summary>POST one MakerSuiteService RPC from inside the page and return the JSON response text.</summary>
    public static async Task<string> RpcAsync(IPage page, string method, string body, CancellationToken ct = default)
    {
        try
        {
            return await page.EvaluateAsync<string>(
                @"async (a) => {
                    const cookie = n => { const c = document.cookie.split('; ').find(x => x.startsWith(n + '=')); return c ? c.slice(n.length + 1) : ''; };
                    const sha1 = async s => [...new Uint8Array(await crypto.subtle.digest('SHA-1', new TextEncoder().encode(s)))]
                        .map(b => b.toString(16).padStart(2, '0')).join('');
                    const ts = Math.floor(Date.now() / 1000);
                    const parts = [];
                    for (const [name, label] of [['SAPISID', 'SAPISIDHASH'], ['__Secure-1PAPISID', 'SAPISID1PHASH'], ['__Secure-3PAPISID', 'SAPISID3PHASH']]) {
                        const v = cookie(name);
                        if (v) parts.push(label + ' ' + ts + '_' + await sha1(ts + ' ' + v + ' ' + a.origin));
                    }
                    if (!parts.length) throw new Error('no SAPISID cookie (not signed in to Google?)');
                    let key = a.key;
                    try { const w = window.WIZ_global_data; if (w && typeof w.WIu0Nc === 'string' && w.WIu0Nc.startsWith('AIza')) key = w.WIu0Nc; } catch { }
                    if (!key) throw new Error('no API key exposed by the page (set CONTEXTMIGRATE_AISTUDIO_API_KEY)');
                    const resp = await fetch(a.url, { method: 'POST', credentials: 'include', body: a.body, headers: {
                        'content-type': 'application/json+protobuf', 'authorization': parts.join(' '),
                        'x-goog-api-key': key, 'x-goog-authuser': '0' } });
                    const text = await resp.text();
                    if (!resp.ok) throw new Error('HTTP ' + resp.status + ': ' + text.slice(0, 200));
                    return text;
                }",
                new Dictionary<string, object?>
                {
                    ["url"] = RpcBase + method, ["body"] = body, ["origin"] = Origin, ["key"] = FallbackApiKey
                });
        }
        catch (Exception ex) when (DomTransportErrors.ShouldFailover(ex))
        {
            throw new TransportException(TransportKind.Api, $"aistudio {method} failed: {ex.Message}", ex);
        }
    }

    /// <summary><c>ListPrompts</c> response <c>[[item…], nextPageToken?]</c>. Item: <c>[ "prompts/&lt;id&gt;", …,
    /// [4] = [title, null, owner, null, [[updatedSec, nanos], editor], …] ]</c>.</summary>
    internal static (List<(string Id, string Title, DateTimeOffset? Updated, JsonNode Raw)> Items, string? Next) ParseList(string json)
    {
        var root = JsonNode.Parse(json) as JsonArray;
        var items = new List<(string, string, DateTimeOffset?, JsonNode)>();
        foreach (var it in root?.ElementAtOrDefault(0) as JsonArray ?? [])
        {
            if (Str(it, 0) is not { } name || !name.StartsWith("prompts/", StringComparison.Ordinal)) continue;
            var meta = At(it, 4);
            items.Add((name["prompts/".Length..], Str(meta, 0) ?? "", Time(At(At(meta, 4), 0)), it!));
        }
        var next = root?.Count > 1 ? Str(root, 1) : null;
        return (items, string.IsNullOrEmpty(next) ? null : next);
    }

    /// <summary><c>ResolveDriveResource</c> response <c>[[prompt]]</c>, prompt <c>[13][0]</c> = chunks. Chunk:
    /// <c>[0]</c> text, <c>[8]</c> role ("user"/"model"), <c>[18]</c> token count, <c>[19]</c> = 1 for a thought
    /// chunk, <c>[32]</c> = [sec, nanos]. Thought chunks are left out of the prose; consecutive chunks of one role
    /// (e.g. a reply split around its thoughts) merge into one message whose <see cref="Message.Raw"/> is the
    /// array of its chunks. The model id (prompt <c>[3][2]</c>) goes in the assistant messages' metadata.</summary>
    internal static List<Message> ParsePrompt(string json)
    {
        var prompt = (JsonNode.Parse(json) as JsonArray)?.ElementAtOrDefault(0) as JsonArray
            ?? throw new TransportException(TransportKind.Api, "AI Studio: ResolveDriveResource returned no prompt.");
        var model = Str(prompt.ElementAtOrDefault(3), 2);
        var chunks = At(At(prompt, 13), 0) as JsonArray ?? [];

        var result = new List<Message>();
        Role? role = null; var text = new List<string>(); var raw = new JsonArray(); DateTimeOffset? ts = null;
        void Flush()
        {
            if (role is { } r && text.Count > 0)
                result.Add(new Message(r, string.Join("\n\n", text), result.Count, ts,
                    r == Role.Assistant && model is not null ? new Dictionary<string, string> { ["model"] = model } : null,
                    JsonSerializer.SerializeToElement(raw)));
            text = []; raw = []; ts = null;
        }
        foreach (var c in chunks)
        {
            if (c is not JsonArray chunk) continue;
            var r = Str(chunk, 8) == "user" ? Role.User : Role.Assistant;
            if (r != role) { Flush(); role = r; }
            raw.Add(chunk.DeepClone());
            ts ??= Time(chunk.ElementAtOrDefault(32));
            var isThought = chunk.ElementAtOrDefault(19) is JsonValue tv && tv.TryGetValue<int>(out var t) && t == 1;
            if (!isThought && Str(chunk, 0) is { Length: > 0 } s && s.Trim().Length > 0) text.Add(s.Trim());
        }
        Flush();
        return result;
    }

    internal static string? Str(JsonNode? arr, int i) =>
        At(arr, i) is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    /// <summary>Element <paramref name="i"/> of a positional array, or null when absent / not an array.</summary>
    private static JsonNode? At(JsonNode? arr, int i) => (arr as JsonArray)?.ElementAtOrDefault(i);

    /// <summary><c>["1794945905", 750000000]</c> (seconds as a string, nanos) → time.</summary>
    internal static DateTimeOffset? Time(JsonNode? n) =>
        n is JsonArray { Count: > 0 } a && a[0] is JsonValue v
        && (v.TryGetValue<string>(out var s) && long.TryParse(s, out var sec) || v.TryGetValue<long>(out sec)) && sec > 0
            ? DateTimeOffset.FromUnixTimeSeconds(sec) : null;
}

/// <summary>Reads an AI Studio chat (Drive prompt id) over the in-page MakerSuite API.</summary>
public sealed class AiStudioApiReader : IChatReader
{
    public TransportKind Kind => TransportKind.Api;
    public string Provider => "aistudio";

    // Auth is cookie-derived inside the page, so a live page is required.
    public bool CanServe(ChatContext ctx) => !string.IsNullOrEmpty(ctx.ConversationId) && ctx.Page is not null;

    public Task<Session> ReadAsync(ChatContext ctx, CancellationToken ct = default)
        => ApiHttp.GuardAsync(Provider, ct, async () =>
    {
        if (ctx.Page is null || string.IsNullOrEmpty(ctx.ConversationId))
            throw new TransportException(Kind, "AI Studio API read needs a live page and a prompt id.");
        var json = await AiStudioApi.RpcAsync(ctx.Page, "ResolveDriveResource",
            JsonSerializer.Serialize(new[] { ctx.ConversationId }), ct);
        return new Session(Provider, AiStudioApi.ParsePrompt(json), DateTimeOffset.UtcNow);
    });
}
