using ContextMigrate.Core.Models;
using Microsoft.Playwright;

namespace ContextMigrate.Core.Adapters;

/// <summary>
/// ChatGPT (chatgpt.com). Messages carry <c>data-message-author-role</c>; the input is
/// the contenteditable <c>#prompt-textarea</c> div; send is <c>button[data-testid="send-button"]</c>.
/// </summary>
public sealed class ChatGptAdapter : IPlatformAdapter
{
    public string Name => "chatgpt";

    public PlatformSelectors Selectors { get; } = new(
        UrlMatch: "chatgpt.com",
        HomeUrl: "https://chatgpt.com/",
        MessageContainer: "[data-message-author-role]",
        UserMessage: "[data-message-author-role=\"user\"]",
        AssistantMessage: "[data-message-author-role=\"assistant\"]",
        // The composer was a ProseMirror div #prompt-textarea; the 2026 UI uses a plain textarea[name=prompt] and a
        // send button identified only by its aria-label. Both are accepted.
        InputField: "#prompt-textarea, textarea[name=\"prompt\"]",
        SendTrigger: SendTrigger.Button,
        SendButton: "button[data-testid=\"send-button\"], #composer-submit-button, button[aria-label=\"Send message\"]");

    // A ChatGPT conversation URL is chatgpt.com/c/{uuid} or chatgpt.com/g/{gizmo}/c/{uuid};
    // that uuid is what the /backend-api/conversation/{id} reader needs.
    public string? ExtractConversationId(string url)
        => System.Text.RegularExpressions.Regex.Match(url ?? "",
               @"chatgpt\.com/(?:g/[^/?#]+/)?c/([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})(?=$|[/?#])")
           is { Success: true } m ? m.Groups[1].Value : null;

    public async Task<IReadOnlyList<Message>> ReadMessagesAsync(IPage page)
    {
        await page.WaitForSelectorAsync(Selectors.MessageContainer,
            new PageWaitForSelectorOptions { Timeout = 20_000 });

        var nodes = await page.QuerySelectorAllAsync(Selectors.MessageContainer);
        var messages = new List<Message>();
        var index = 0;

        foreach (var node in nodes)
        {
            var role = await node.GetAttributeAsync("data-message-author-role");
            var mapped = role switch
            {
                "user" => Role.User,
                "assistant" => Role.Assistant,
                _ => (Role?)null
            };
            if (mapped is null)
                continue;

            var text = (await node.InnerTextAsync())?.Trim() ?? string.Empty;
            if (text.Length == 0)
                continue;

            messages.Add(new Message(mapped.Value, text, index++));
        }

        return messages;
    }

    public async Task FillInputAsync(IPage page, string text)
    {
        var input = page.Locator(Selectors.InputField).Locator("visible=true").First;
        await input.WaitForAsync(new LocatorWaitForOptions { Timeout = 20_000 });
        if (await input.EvaluateAsync<bool>("e => e.tagName === 'TEXTAREA'"))
            await input.FillAsync(text);                                                     // current UI: plain textarea
        else
            await EditorScripts.FillContentEditableAsync(page, "#prompt-textarea", text);   // older ProseMirror composer
    }

    public async Task InjectMessageAsync(IPage page, Message message)
    {
        await FillInputAsync(page, message.Content);
        var send = page.Locator(Selectors.SendButton).Locator("visible=true").First;
        try { await send.ClickAsync(new LocatorClickOptions { Timeout = 15_000 }); }
        catch (TimeoutException) { await page.Locator(Selectors.InputField).Locator("visible=true").First.PressAsync("Enter"); }
    }

    public async Task WaitForResponseAsync(IPage page, CancellationToken cancellationToken = default)
    {
        const string stopButton = "button[data-testid=\"stop-button\"]";

        // Give generation a moment to begin (stop button appears while streaming).
        try
        {
            await page.WaitForSelectorAsync(stopButton,
                new PageWaitForSelectorOptions { Timeout = 5_000 });
        }
        catch (TimeoutException)
        {
            // Response may have been instant; fall through to the hidden-wait.
        }

        cancellationToken.ThrowIfCancellationRequested();

        await page.WaitForSelectorAsync(stopButton, new PageWaitForSelectorOptions
        {
            State = WaitForSelectorState.Hidden,
            Timeout = 120_000
        });
    }
}
