using ContextMigrate.Core.Models;
using Microsoft.Playwright;

namespace ContextMigrate.Core.Adapters;

/// <summary>
/// One web AI platform. All adapters share this interface; only selectors and the
/// per-platform DOM quirks (in each implementation) differ.
/// </summary>
public interface IPlatformAdapter
{
    /// <summary>Canonical platform key, e.g. "chatgpt", "claude".</summary>
    string Name { get; }

    /// <summary>False for providers wired as browser-free (API-only) destinations — the engine opens no
    /// window for them and the send goes through the headless API transport. Default true: DOM and
    /// in-page providers need a live page.</summary>
    bool RequiresBrowser => true;

    /// <summary>Selectors / URL for this platform.</summary>
    PlatformSelectors Selectors { get; }

    /// <summary>Extract the ordered message list from the source page's DOM.</summary>
    Task<IReadOnlyList<Message>> ReadMessagesAsync(IPage page);

    /// <summary>Fill the input field with <paramref name="text"/> but do NOT send — used to
    /// leave a trailing prompt in the box for the user to review and send.</summary>
    Task FillInputAsync(IPage page, string text);

    /// <summary>Fill the input field with the message and trigger send.</summary>
    Task InjectMessageAsync(IPage page, Message message);

    /// <summary>Wait until the platform has finished responding / is ready for the next input.</summary>
    Task WaitForResponseAsync(IPage page, CancellationToken cancellationToken = default);

    /// <summary>Extract the source conversation id from the live page <paramref name="url"/>, so the API
    /// reader can fetch the full conversation (with all provider metadata). Returns null when this
    /// platform has no API reader, or the URL is not on a specific conversation — the read then falls
    /// back to scraping the open page via the DOM. Default: null (DOM-only platforms need not override).</summary>
    string? ExtractConversationId(string url) => null;
}
