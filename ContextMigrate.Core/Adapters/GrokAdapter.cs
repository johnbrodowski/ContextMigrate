using ContextMigrate.Core.Models;
using Microsoft.Playwright;

namespace ContextMigrate.Core.Adapters;

/// <summary>
/// Grok (grok.com). Selectors verified against a live DOM capture (2026-06-15): roles are
/// distinguished by <c>data-testid</c>, and the composer is a ProseMirror <c>contenteditable</c>
/// (the page also has a hidden mirror &lt;textarea&gt; that must NOT be targeted). Grok sends on
/// Enter; the submit button has no stable selector and is best-effort only.
/// </summary>
public sealed class GrokAdapter : IPlatformAdapter
{
    public string Name => "grok";

    public PlatformSelectors Selectors { get; } = new(
        UrlMatch: "grok.com",
        HomeUrl: "https://grok.com/",
        MessageContainer: "div.message-bubble",
        UserMessage: "[data-testid=\"user-message\"]",
        AssistantMessage: "[data-testid=\"assistant-message\"]",
        InputField: "div[contenteditable=\"true\"][role=\"textbox\"]",
        SendTrigger: SendTrigger.Enter,
        SendButton: "button[type=\"submit\"]");

    // A Grok conversation URL carries the conversation GUID in its path (e.g. grok.com/chat/{guid});
    // that id is what the /rest/app-chat/conversations/{id} API reader needs.
    public string? ExtractConversationId(string url)
        => System.Text.RegularExpressions.Regex.Match(url ?? "",
               @"grok\.com/(?:[^/?#]+/)*([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})")
           is { Success: true } m ? m.Groups[1].Value : null;

    public async Task<IReadOnlyList<Message>> ReadMessagesAsync(IPage page)
    {
        var combined = $"{Selectors.UserMessage}, {Selectors.AssistantMessage}";
        var nodes = await page.QuerySelectorAllAsync(combined);
        var messages = new List<Message>();
        var index = 0;

        foreach (var node in nodes)
        {
            var isUser = await node.EvaluateAsync<bool>(
                "(el, sel) => el.matches(sel)", Selectors.UserMessage);
            var text = (await node.InnerTextAsync())?.Trim() ?? string.Empty;
            if (text.Length == 0)
                continue;

            messages.Add(new Message(isUser ? Role.User : Role.Assistant, text, index++));
        }

        return messages;
    }

    public async Task FillInputAsync(IPage page, string text)
    {
        // Grok's composer is ProseMirror — like Claude, a plain fill is ignored, so use the
        // innerHTML + input-event pattern.
        await page.WaitForSelectorAsync(Selectors.InputField,
            new PageWaitForSelectorOptions { Timeout = 20_000 });
        await EditorScripts.FillContentEditableAsync(page, Selectors.InputField, text);
    }

    public async Task InjectMessageAsync(IPage page, Message message)
    {
        await FillInputAsync(page, message.Content);

        if (Selectors.SendTrigger == SendTrigger.Button)
        {
            var button = await page.QuerySelectorAsync(Selectors.SendButton);
            if (button is not null && await button.IsEnabledAsync())
            {
                await button.ClickAsync();
                return;
            }
        }

        await page.Locator(Selectors.InputField).First.PressAsync("Enter");
    }

    public async Task WaitForResponseAsync(IPage page, CancellationToken cancellationToken = default)
    {
        // Without a confirmed streaming indicator, fall back to a fixed settle delay.
        cancellationToken.ThrowIfCancellationRequested();
        await Task.Delay(TimeSpan.FromSeconds(3), cancellationToken);
    }
}
