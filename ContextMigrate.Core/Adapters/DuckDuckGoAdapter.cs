using ContextMigrate.Core.Models;
using Microsoft.Playwright;

namespace ContextMigrate.Core.Adapters;

/// <summary>
/// DuckDuckGo AI Chat (duck.ai). Sends through the in-page API path (<c>DuckInPage</c>): duck.ai gates its
/// chat endpoint behind a VQD bot-challenge whose fingerprint can only be produced by a real browser, so the
/// engine opens a duck.ai window (<see cref="RequiresBrowser"/> is <c>true</c>) and the sender solves the
/// challenge inside it. DOM transport is not implemented (duck.ai is stateless server-side and the in-page
/// API covers sending); the selectors are retained for reference and the DOM methods throw if ever invoked.
/// </summary>
public sealed class DuckDuckGoAdapter : IPlatformAdapter
{
    public string Name => "duckduckgo";

    /// <summary>Needs a live page: the in-page sender solves duck.ai's VQD challenge in the real browser
    /// (a headless client's faked DOM/bot fingerprint is rejected with 418).</summary>
    public bool RequiresBrowser => true;

    // Selectors mirror the duck.ai web UI (from the original PuppeteerSharp client) for future DOM use.
    public PlatformSelectors Selectors { get; } = new(
        UrlMatch: "duck.ai",
        HomeUrl: "https://duck.ai/",
        MessageContainer: "div[data-activeresponse=\"true\"]",
        UserMessage: "div[data-activeresponse=\"true\"]",
        AssistantMessage: "div[data-activeresponse=\"true\"]",
        InputField: "textarea[name=\"user-prompt\"]",
        SendTrigger: SendTrigger.Button,
        SendButton: "button[type=\"submit\"][aria-label=\"Send\"]");

    private static NotSupportedException NotImplemented() => new(
        "DuckDuckGo is wired as a browser-free API destination; DOM transport is not implemented.");

    public Task<IReadOnlyList<Message>> ReadMessagesAsync(IPage page) => throw NotImplemented();
    public Task FillInputAsync(IPage page, string text) => throw NotImplemented();
    public Task InjectMessageAsync(IPage page, Message message) => throw NotImplemented();
    public Task WaitForResponseAsync(IPage page, CancellationToken cancellationToken = default) => throw NotImplemented();
}
