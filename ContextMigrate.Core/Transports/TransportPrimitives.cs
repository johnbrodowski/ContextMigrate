using ContextMigrate.Core.Models;
using Microsoft.Playwright;

namespace ContextMigrate.Core.Transports;

/// <summary>Which mechanism a transport uses to talk to a provider.</summary>
public enum TransportKind
{
    /// <summary>Drive the provider's web UI through Playwright (the DOM).</summary>
    Dom,
    /// <summary>Call the provider's internal HTTP API directly, with no live browser.</summary>
    Api
}

/// <summary>Caller preference for which transport to try first; <see cref="Auto"/> uses the default order.</summary>
public enum TransportPreference { Auto, Dom, Api }

/// <summary>
/// Thrown by a transport when it fails in a way that should trigger <b>failover</b> to another
/// transport (a broken selector, a timeout, an auth/HTTP error). Cancellation and a user-closed
/// browser window are <i>not</i> wrapped in this — they propagate so the engine can stop cleanly.
/// </summary>
public sealed class TransportException : Exception
{
    public TransportKind Transport { get; }
    public TransportException(TransportKind transport, string message, Exception? inner = null)
        : base(message, inner) => Transport = transport;
}

/// <summary>Everything a transport might need to serve a request; each transport reads only the parts
/// it uses (DOM → <see cref="Page"/>; API → <see cref="Credentials"/>).</summary>
public sealed class ChatContext
{
    /// <summary>Open destination/source page — required by the DOM transport.</summary>
    public IPage? Page { get; init; }

    /// <summary>Harvested session credentials — required by the API transport (Stage 2+).</summary>
    public SessionCredentials? Credentials { get; init; }

    /// <summary>Source conversation id, when reading via the API rather than the open page.</summary>
    public string? ConversationId { get; init; }

    /// <summary>Optional sink for fine-grained transport diagnostics (e.g. the DuckDuckGo headless
    /// client's per-step debug/error output). Routed to the GUI/CLI log when set; ignored otherwise.</summary>
    public Action<string>? Diagnostic { get; init; }
}

/// <summary>The messages to deliver into a (new) destination chat for the summary method.</summary>
/// <param name="Messages">Each is sent as a user turn; the transport waits for the response after each.</param>
/// <param name="TrailingFill">DOM only: left UNSENT in the input box for the user to review/send.
/// Ignored by the API transport (there is no input box to leave it in).</param>
public sealed record OutgoingChat(IReadOnlyList<string> Messages, string? TrailingFill = null);

/// <summary>Common surface shared by readers and senders so the registry can order them uniformly.</summary>
public interface IChatTransport
{
    TransportKind Kind { get; }
    string Provider { get; }
    /// <summary>True if this transport has what it needs in <paramref name="ctx"/> to attempt the work.</summary>
    bool CanServe(ChatContext ctx);
}

/// <summary>Reads a source conversation into the canonical <see cref="Session"/>.</summary>
public interface IChatReader : IChatTransport
{
    Task<Session> ReadAsync(ChatContext ctx, CancellationToken ct = default);
}

/// <summary>Delivers an <see cref="OutgoingChat"/> into a (new) destination chat.</summary>
public interface IChatSender : IChatTransport
{
    Task SendAsync(ChatContext ctx, OutgoingChat chat, CancellationToken ct = default);
}
