using ContextMigrate.Core.Models;
using Microsoft.Playwright;

namespace ContextMigrate.Core.Adapters;

/// <summary>
/// Google AI Studio (aistudio.google.com) chat prompts. Reads prefer
/// <see cref="Transports.Api.AiStudioApiReader"/> (the prompt id is in the URL, <c>/prompts/{id}</c>); the DOM
/// read below is the fallback. AI Studio is an Angular app with custom elements: each turn is an
/// <c>ms-chat-turn</c> whose <c>.chat-turn-container</c> carries a <c>user</c> or <c>model</c> class, and
/// model "thoughts" render in <c>ms-thought-chunk</c>. The prompt box is a &lt;textarea&gt;; Ctrl+Enter runs it.
/// Google blocks sign-in in automation-launched browsers, so use the <c>chrome</c> engine.
/// Best-effort — verify with Capture DOM if the UI changes.
/// </summary>
public sealed class AiStudioAdapter : IPlatformAdapter
{
    private const string Reply = "ms-chat-turn .chat-turn-container.model";
    private int _repliesBefore;

    public string Name => "aistudio";

    public PlatformSelectors Selectors { get; } = new(
        UrlMatch: "aistudio.google.com",
        HomeUrl: "https://aistudio.google.com/prompts/new_chat",
        MessageContainer: "ms-chat-turn",
        UserMessage: "ms-chat-turn .chat-turn-container.user",
        AssistantMessage: Reply,
        // No bare "textarea": other pages (Build mode) have prompt boxes too, and a message typed there makes an app.
        InputField: "ms-prompt-box textarea, ms-prompt-input-wrapper textarea, footer textarea",
        SendTrigger: SendTrigger.Button,
        SendButton: "ms-run-button button, button[aria-label=\"Run\"]");

    // aistudio.google.com/prompts/{driveId} (optionally under /u/N/); "new_chat" is not an id.
    public string? ExtractConversationId(string url)
        => System.Text.RegularExpressions.Regex.Match(url ?? "",
               @"aistudio\.google\.com/(?:u/\d+/)?prompts/([A-Za-z0-9_-]{20,})")
           is { Success: true } m ? m.Groups[1].Value : null;

    public async Task<IReadOnlyList<Message>> ReadMessagesAsync(IPage page)
    {
        await page.WaitForSelectorAsync(Selectors.MessageContainer, new PageWaitForSelectorOptions { Timeout = 20_000 });
        // Clone each turn and strip thoughts, action buttons and icons before taking its text.
        var turns = await page.EvaluateAsync<string[][]>(@"() => [...document.querySelectorAll('ms-chat-turn')].map(t => {
                const box = t.querySelector('.chat-turn-container');
                const role = box && box.classList.contains('user') ? 'user' : 'model';
                const c = (box || t).cloneNode(true);
                c.querySelectorAll('ms-thought-chunk, button, mat-icon, .actions, .author-label, ms-chat-turn-options').forEach(x => x.remove());
                return [role, c.innerText];
            })");
        var messages = new List<Message>();
        foreach (var t in turns)
        {
            var text = t[1]?.Trim() ?? "";
            if (text.Length == 0) continue;
            var role = t[0] == "user" ? Role.User : Role.Assistant;
            // A reply can render as several consecutive model turns (thoughts, then answer): merge them.
            if (messages.Count > 0 && messages[^1].Role == role)
                messages[^1] = messages[^1] with { Content = messages[^1].Content + "\n\n" + text };
            else
                messages.Add(new Message(role, text, messages.Count));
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
        var run = page.Locator(Selectors.SendButton).First;
        if (await run.CountAsync() > 0 && await run.IsEnabledAsync())
            await run.ClickAsync(new LocatorClickOptions { Timeout = 15_000 });
        else
            await page.Locator(Selectors.InputField).First.PressAsync("Control+Enter");
    }

    public Task WaitForResponseAsync(IPage page, CancellationToken cancellationToken = default)
        => EditorScripts.WaitForStableReplyAsync(page, Reply, _repliesBefore, cancellationToken);
}
