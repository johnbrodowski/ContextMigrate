using ContextMigrate.Core.Models;
using Microsoft.Playwright;

namespace ContextMigrate.Core.Adapters;

/// <summary>
/// Google Gemini (gemini.google.com). Selectors verified against a live DOM capture (2026-06-15).
/// Input is the Quill <c>.ql-editor</c> (Trusted-Types enforced — handled by
/// <see cref="EditorScripts"/>). The send control is a custom <c>&lt;gem-icon-button&gt;</c>
/// (matched by <c>.send-button</c>, NOT <c>button.send-button</c>); it carries the
/// <c>aria-disabled</c> generation-state flag used by <see cref="WaitForResponseAsync"/>.
/// </summary>
public sealed class GeminiAdapter : IPlatformAdapter
{
    public string Name => "gemini";

    public PlatformSelectors Selectors { get; } = new(
        UrlMatch: "gemini.google.com",
        HomeUrl: "https://gemini.google.com/app",
        MessageContainer: ".query-text, .model-response-text",
        UserMessage: ".query-text",
        AssistantMessage: ".model-response-text",
        InputField: "div.ql-editor",
        SendTrigger: SendTrigger.Button,
        SendButton: ".send-button");

    // A Gemini conversation URL is gemini.google.com/app/{hex} (optionally under /u/N/);
    // the batchexecute hNvQHb reader (and MaZiqc list) uses the "c_{hex}" id format.
    public string? ExtractConversationId(string url)
        => System.Text.RegularExpressions.Regex.Match(url ?? "",
               @"gemini\.google\.com/(?:u/\d+/)?app/(?:c_)?([0-9a-fA-F]{8,})(?=$|[/?#])")
           is { Success: true } m ? "c_" + m.Groups[1].Value : null;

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

        // Record how many answers exist BEFORE sending so WaitForResponseAsync can detect the new one.
        // (Captured pre-send to avoid racing the element the send is about to create.)
        await page.EvaluateAsync(
            "sel => { window.__cmBaseline = document.querySelectorAll(sel).length; window.__cmStable = 0; window.__cmLast = ''; }",
            Selectors.AssistantMessage);

        var button = await page.QuerySelectorAsync(Selectors.SendButton);
        if (button is not null && await button.IsEnabledAsync())
            await button.ClickAsync();
        else
            await page.Locator(Selectors.InputField).PressAsync("Enter");
    }

    public async Task WaitForResponseAsync(IPage page, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // The send button's aria-disabled is NOT a usable "generating" signal: it is also disabled
        // whenever the input box is empty (the resting state right after a send), so it never flips
        // back and the wait hangs the full timeout. Instead, wait for a NEW answer element to appear
        // (count exceeds the pre-send baseline) and for its text to stop growing for a quiet window —
        // a UI-agnostic completion signal that survives Gemini's frequent markup changes.
        await page.WaitForFunctionAsync(
            @"sel => {
                const w = window;
                const base = (typeof w.__cmBaseline === 'number') ? w.__cmBaseline : 0;
                const nodes = document.querySelectorAll(sel);
                if (nodes.length <= base) { w.__cmStable = 0; w.__cmLast = ''; return false; }
                const text = (nodes[nodes.length - 1].innerText || '').trim();
                if (text.length > 0 && text === w.__cmLast) { w.__cmStable = (w.__cmStable || 0) + 1; }
                else { w.__cmStable = 0; w.__cmLast = text; }
                return (w.__cmStable || 0) >= 6; // ~2.1s of no change at 350ms polling
            }",
            Selectors.AssistantMessage,
            new PageWaitForFunctionOptions { Timeout = 120_000, PollingInterval = 350 });
    }
}
