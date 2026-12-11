using ContextMigrate.Core.Models;
using Microsoft.Playwright;

namespace ContextMigrate.Core.Adapters;

/// <summary>
/// DeepSeek (chat.deepseek.com). Reads prefer <see cref="Transports.Api.DeepSeekApiReader"/> (the chat id is
/// in the URL); the DOM read below is the fallback. DeepSeek's class names are mostly hashed, so the
/// selectors lean on its stable <c>ds-</c> design-system classes: each turn is a <c>.ds-message</c>, and an
/// assistant turn renders its answer in <c>.ds-markdown</c> (user turns have none). The composer is a plain
/// &lt;textarea&gt; that sends on Enter. Best-effort — verify with Capture DOM if the UI changes.
/// </summary>
public sealed class DeepSeekAdapter : IPlatformAdapter
{
    private const string Reply = ".ds-message .ds-markdown";
    private int _repliesBefore;

    public string Name => "deepseek";

    public PlatformSelectors Selectors { get; } = new(
        UrlMatch: "chat.deepseek.com",
        HomeUrl: "https://chat.deepseek.com/",
        MessageContainer: ".ds-message",
        UserMessage: ".ds-message:not(:has(.ds-markdown))",
        AssistantMessage: ".ds-message:has(.ds-markdown)",
        InputField: "textarea#chat-input, textarea",
        SendTrigger: SendTrigger.Enter,
        SendButton: "div[role=\"button\"][aria-disabled=\"false\"]");

    // chat.deepseek.com/a/chat/s/{uuid}
    public string? ExtractConversationId(string url)
        => System.Text.RegularExpressions.Regex.Match(url ?? "",
               @"chat\.deepseek\.com/.*?/s/([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})")
           is { Success: true } m ? m.Groups[1].Value : null;

    public async Task<IReadOnlyList<Message>> ReadMessagesAsync(IPage page)
    {
        await page.WaitForSelectorAsync(Selectors.MessageContainer, new PageWaitForSelectorOptions { Timeout = 20_000 });
        // Assistant answer = its .ds-markdown blocks that are not inside the collapsible "thinking" panel.
        var turns = await page.EvaluateAsync<string[][]>(@"() => [...document.querySelectorAll('.ds-message')].map(m => {
                const md = [...m.querySelectorAll('.ds-markdown')].filter(x => !x.closest('[class*=""think""]'));
                return md.length ? ['assistant', md.map(x => x.innerText).join('\n\n')] : ['user', m.innerText];
            })");
        var messages = new List<Message>();
        foreach (var t in turns)
        {
            var text = t[1]?.Trim() ?? "";
            if (text.Length > 0) messages.Add(new Message(t[0] == "user" ? Role.User : Role.Assistant, text, messages.Count));
        }
        return messages;
    }

    public async Task FillInputAsync(IPage page, string text)
    {
        var input = page.Locator(Selectors.InputField).First;
        await input.WaitForAsync(new LocatorWaitForOptions { Timeout = 20_000 });
        await input.FillAsync(text);
    }

    public async Task InjectMessageAsync(IPage page, Message message)
    {
        _repliesBefore = await EditorScripts.CountAsync(page, Reply);
        await FillInputAsync(page, message.Content);
        await page.Locator(Selectors.InputField).First.PressAsync("Enter");
    }

    public Task WaitForResponseAsync(IPage page, CancellationToken cancellationToken = default)
        => EditorScripts.WaitForStableReplyAsync(page, Reply, _repliesBefore, cancellationToken);
}
