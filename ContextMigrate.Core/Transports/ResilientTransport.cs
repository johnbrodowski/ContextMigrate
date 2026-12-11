using ContextMigrate.Core.Models;

namespace ContextMigrate.Core.Transports;

/// <summary>
/// Reads through an ordered list of <see cref="IChatReader"/>s: tries each that can serve the request,
/// falling back to the next on a <see cref="TransportException"/>. Cancellation and a user-closed
/// window propagate immediately (no failover). Reports which transport ultimately served.
/// </summary>
public sealed class ResilientReader(IReadOnlyList<IChatReader> orderedByPreference) : IChatReader
{
    public TransportKind Kind => LastUsed ?? (orderedByPreference.Count > 0 ? orderedByPreference[0].Kind : TransportKind.Dom);
    public string Provider => orderedByPreference.Count > 0 ? orderedByPreference[0].Provider : "";
    public TransportKind? LastUsed { get; private set; }
    public Action<TransportKind>? OnSelected { get; set; }
    /// <summary>Raised when a transport throws and we fall back to the next — the failing transport and its
    /// error. Without this the earlier transport's exception is swallowed (only the last is rethrown).</summary>
    public Action<TransportKind, TransportException>? OnFailover { get; set; }

    public bool CanServe(ChatContext ctx) => orderedByPreference.Any(r => r.CanServe(ctx));

    public async Task<Session> ReadAsync(ChatContext ctx, CancellationToken ct = default)
    {
        var candidates = orderedByPreference.Where(r => r.CanServe(ctx)).ToList();
        if (candidates.Count == 0)
            throw new InvalidOperationException("No reader can serve this request (no page and no credentials).");

        TransportException? last = null;
        foreach (var reader in candidates)
        {
            try
            {
                var session = await reader.ReadAsync(ctx, ct);
                LastUsed = reader.Kind;
                OnSelected?.Invoke(reader.Kind);
                return session;
            }
            catch (TransportException ex)
            {
                OnFailover?.Invoke(reader.Kind, ex);
                last = ex; // try the next transport
            }
        }
        throw last!; // candidates non-empty, so at least one TransportException was recorded
    }
}

/// <summary>
/// Sends through an ordered list of <see cref="IChatSender"/>s with the same failover semantics as
/// <see cref="ResilientReader"/>.
/// </summary>
public sealed class ResilientSender(IReadOnlyList<IChatSender> orderedByPreference) : IChatSender
{
    public TransportKind Kind => LastUsed ?? (orderedByPreference.Count > 0 ? orderedByPreference[0].Kind : TransportKind.Dom);
    public string Provider => orderedByPreference.Count > 0 ? orderedByPreference[0].Provider : "";
    public TransportKind? LastUsed { get; private set; }
    public Action<TransportKind>? OnSelected { get; set; }
    /// <summary>Raised when a transport throws and we fall back to the next — the failing transport and its
    /// error. Without this the earlier transport's exception is swallowed (only the last is rethrown).</summary>
    public Action<TransportKind, TransportException>? OnFailover { get; set; }

    public bool CanServe(ChatContext ctx) => orderedByPreference.Any(s => s.CanServe(ctx));

    public async Task SendAsync(ChatContext ctx, OutgoingChat chat, CancellationToken ct = default)
    {
        var candidates = orderedByPreference.Where(s => s.CanServe(ctx)).ToList();
        if (candidates.Count == 0)
            throw new InvalidOperationException("No sender can serve this request (no page and no credentials).");

        TransportException? last = null;
        foreach (var sender in candidates)
        {
            try
            {
                await sender.SendAsync(ctx, chat, ct);
                LastUsed = sender.Kind;
                OnSelected?.Invoke(sender.Kind);
                return;
            }
            catch (TransportException ex)
            {
                OnFailover?.Invoke(sender.Kind, ex);
                last = ex; // try the next transport
            }
        }
        throw last!;
    }
}
