using ContextMigrate.Core.Adapters;
using ContextMigrate.Core.Models;

namespace ContextMigrate.Core.Transports;

/// <summary>Shared failure classification for the DOM transports.</summary>
internal static class DomTransportErrors
{
    /// <summary>A browser/page-closed signal — the user closed the window mid-run. Not a failover
    /// trigger; it propagates so the engine stops cleanly (mirrors MigrationEngine.IsPageClosedError).</summary>
    internal static bool IsPageClosed(Exception ex)
    {
        for (Exception? e = ex; e is not null; e = e.InnerException)
        {
            var m = e.Message;
            if (!string.IsNullOrEmpty(m) &&
                (m.Contains("has been closed", StringComparison.OrdinalIgnoreCase) ||
                 m.Contains("Target closed", StringComparison.OrdinalIgnoreCase) ||
                 m.Contains("Browser closed", StringComparison.OrdinalIgnoreCase)))
                return true;
        }
        return false;
    }

    /// <summary>True if <paramref name="ex"/> should be wrapped as a <see cref="TransportException"/>
    /// (i.e. trigger failover). Cancellation and page-closed are excluded — they propagate.</summary>
    internal static bool ShouldFailover(Exception ex) =>
        ex is not OperationCanceledException && !IsPageClosed(ex);
}

/// <summary>Reads the source conversation by scraping the open page via the existing DOM adapter.</summary>
public sealed class DomReader(IPlatformAdapter adapter) : IChatReader
{
    public TransportKind Kind => TransportKind.Dom;
    public string Provider => adapter.Name;
    public bool CanServe(ChatContext ctx) => ctx.Page is not null;

    public async Task<Session> ReadAsync(ChatContext ctx, CancellationToken ct = default)
    {
        if (ctx.Page is null)
            throw new TransportException(Kind, "DOM read needs an open page.");
        try
        {
            var messages = await adapter.ReadMessagesAsync(ctx.Page);
            return new Session(adapter.Name, messages, DateTimeOffset.UtcNow);
        }
        catch (Exception ex) when (DomTransportErrors.ShouldFailover(ex))
        {
            throw new TransportException(Kind, $"DOM read failed: {ex.Message}", ex);
        }
    }
}

/// <summary>Sends into a chat by driving the input/send controls via the existing DOM adapter.</summary>
public sealed class DomSender(IPlatformAdapter adapter) : IChatSender
{
    public TransportKind Kind => TransportKind.Dom;
    public string Provider => adapter.Name;
    public bool CanServe(ChatContext ctx) => ctx.Page is not null;

    public async Task SendAsync(ChatContext ctx, OutgoingChat chat, CancellationToken ct = default)
    {
        if (ctx.Page is null)
            throw new TransportException(Kind, "DOM send needs an open page.");
        try
        {
            var index = 0;
            foreach (var message in chat.Messages)
            {
                ct.ThrowIfCancellationRequested();
                await adapter.InjectMessageAsync(ctx.Page, new Message(Role.User, message, index++));
                await adapter.WaitForResponseAsync(ctx.Page, ct);
            }
            if (!string.IsNullOrWhiteSpace(chat.TrailingFill))
                await adapter.FillInputAsync(ctx.Page, chat.TrailingFill);
        }
        catch (Exception ex) when (DomTransportErrors.ShouldFailover(ex))
        {
            throw new TransportException(Kind, $"DOM send failed: {ex.Message}", ex);
        }
    }
}
