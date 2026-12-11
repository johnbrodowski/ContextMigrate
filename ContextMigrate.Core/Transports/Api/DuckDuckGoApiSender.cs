using ContextMigrate.Core.Models;

namespace ContextMigrate.Core.Transports.Api;

/// <summary>
/// DuckDuckGo (duck.ai) sender. Delivers the combined context block into a fresh duck.ai conversation over
/// the internal <c>/duckchat</c> API. Preferred path is <b>in-page</b> (<see cref="DuckInPage"/>): the VQD
/// bot-challenge is solved inside the live Playwright page, so its <c>client_hashes</c> carry an authentic
/// DOM/bot fingerprint and duck.ai accepts the turn — the headless C# solver can only fake those as "0",
/// which the server 418s. The browser-free <see cref="DuckAIChat"/> path remains as a fallback for runs
/// with no live page (it gets a valid token but is rejected on the fingerprint; see the CHANGELOG). Same
/// block-transplant model as the other API senders: the whole prior conversation goes as one context turn.
/// </summary>
public sealed class DuckDuckGoApiSender : IChatSender
{
    // duck.ai's default free model (no PLUS/PRO subscription required).
    private const string Model = "tinfoil/gpt-oss-120b";

    public TransportKind Kind => TransportKind.Api;
    public string Provider => "duckduckgo";

    // Either a live duck.ai page (preferred — authentic VQD fingerprint) or the headless fallback.
    public bool CanServe(ChatContext ctx) => true;

    public Task SendAsync(ChatContext ctx, OutgoingChat chat, CancellationToken ct = default)
        => ApiHttp.GuardAsync(Provider, ct, async () =>
    {
        if (chat.Messages.Count == 0) return;
        var message = ApiHttp.Combine(chat, ctx, Provider);

        // Preferred: solve VQD and send from inside the logged-in page (authentic DOM/bot fingerprint).
        if (ctx.Page is not null)
        {
            var reply = await DuckInPage.SendAsync(ctx.Page, Model, message, Provider, ct);
            ctx.Diagnostic?.Invoke($"[duckduckgo] reply ({reply.Length} chars): {reply}");
            return;
        }

        // Headless fallback (no browser available): valid token, but duck.ai rejects the faked fingerprint.
        using var duck = new DuckAIChat();
        if (ctx.Diagnostic is not null)
        {
            duck.OnDebugOutput += (_, msg) => ctx.Diagnostic(msg);
            duck.OnError += (_, ex) => ctx.Diagnostic($"[DuckDuckGo] {ex.Message}");
        }
        if (!await duck.EnsureInitializedAsync())
            throw new TransportException(Kind,
                "DuckDuckGo API: failed to initialize a duck.ai session (VQD handshake). Credentials/network or the challenge solver may need attention.");

        // One turn carrying the combined summary block; duck.ai's reply is drained for completion.
        await duck.AskAsync(message);
    });
}
