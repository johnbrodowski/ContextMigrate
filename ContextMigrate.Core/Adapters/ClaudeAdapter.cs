using ContextMigrate.Core.Models;
using Microsoft.Playwright;

namespace ContextMigrate.Core.Adapters;

/// <summary>
/// Claude (claude.ai). Input is the contenteditable <c>.ProseMirror</c> editor, which
/// ignores plain fills — we use the innerHTML + input-event pattern. User turns carry
/// <c>data-testid="user-message"</c>; assistant turns use the <c>font-claude-message</c> class.
/// </summary>
public sealed class ClaudeAdapter : IPlatformAdapter
{
    public string Name => "claude";

    public PlatformSelectors Selectors { get; } = new(
        UrlMatch: "claude.ai",
        HomeUrl: "https://claude.ai/new",
        MessageContainer: "[data-testid=\"user-message\"], div.font-claude-message",
        UserMessage: "[data-testid=\"user-message\"]",
        AssistantMessage: "div.font-claude-message",
        InputField: "div.ProseMirror",
        SendTrigger: SendTrigger.Button,
        SendButton: "button[aria-label=\"Send message\"]");

    // A Claude conversation URL is claude.ai/chat/{uuid}; that uuid is what the
    // /api/organizations/{org}/chat_conversations/{id} API reader needs.
    public string? ExtractConversationId(string url)
        => System.Text.RegularExpressions.Regex.Match(url ?? "",
               @"claude\.ai/chat/([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})")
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
        await page.WaitForSelectorAsync(Selectors.InputField,
            new PageWaitForSelectorOptions { Timeout = 20_000 });
        await EditorScripts.FillContentEditableAsync(page, Selectors.InputField, text);
    }

    public async Task InjectMessageAsync(IPage page, Message message)
    {
        await FillInputAsync(page, message.Content);

        // Prefer the send button; fall back to Enter if the label changes.
        var button = await page.QuerySelectorAsync(Selectors.SendButton);
        if (button is not null && await button.IsEnabledAsync())
            await button.ClickAsync();
        else
            await page.Locator(Selectors.InputField).PressAsync("Enter");
    }

    public async Task WaitForResponseAsync(IPage page, CancellationToken cancellationToken = default)
    {
        const string stopButton = "button[aria-label=\"Stop response\"]";

        try
        {
            await page.WaitForSelectorAsync(stopButton,
                new PageWaitForSelectorOptions { Timeout = 5_000 });
        }
        catch (TimeoutException)
        {
            // Instant / no streaming indicator — proceed to the hidden-wait.
        }

        cancellationToken.ThrowIfCancellationRequested();

        await page.WaitForSelectorAsync(stopButton, new PageWaitForSelectorOptions
        {
            State = WaitForSelectorState.Hidden,
            Timeout = 120_000
        });
    }
}
