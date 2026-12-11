using ContextMigrate.Core.Adapters;
using ContextMigrate.Core.Browser;
using ContextMigrate.Core.Capture;
using ContextMigrate.Core.Conversion;
using ContextMigrate.Core.Models;
using ContextMigrate.Core.Persistence;
using ContextMigrate.Core.Transports;
using Microsoft.Playwright;

namespace ContextMigrate.Core.Migration;

/// <summary>
/// Orchestrates the migration: Read → Save (canonical) → Convert → Inject (paced) → Verify.
/// Raises <see cref="Progress"/> events for the GUI/CLI to surface.
/// </summary>
public sealed class MigrationEngine
{
    private readonly SessionStore _store;

    public MigrationEngine(SessionStore? store = null) => _store = store ?? new SessionStore();

    /// <summary>Raised on each step; subscribers must marshal to their UI thread.</summary>
    public event Action<MigrationProgress>? Progress;

    public async Task<MigrationResult> MigrateAsync(
        IPlatformAdapter source,
        IPlatformAdapter destination,
        MigrationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(destination);
        options ??= new MigrationOptions();

        await using var browser = await BrowserSession.LaunchAsync(
            options.Engine, options.ProfileName, options.ProfileDirectory);

        Report($"Opening {source.Name}…", 0, 0);
        var sourcePage = await browser.GetOrOpenPageAsync(
            source.Selectors.UrlMatch, source.Selectors.HomeUrl);

        IPage? destinationPage = null;
        if (!options.DryRun && destination.RequiresBrowser)
        {
            Report($"Opening {destination.Name}…", 0, 0);
            destinationPage = await browser.GetOrOpenWindowAsync(
                destination.Selectors.UrlMatch, destination.Selectors.HomeUrl);
        }

        return await RunOnPagesAsync(source, sourcePage, destination, destinationPage!, options, cancellationToken);
    }

    /// <summary>
    /// Runs the migration against <b>already-open</b> source/destination pages — used by the GUI's
    /// two-step flow, where the user first navigates the source window to the conversation to migrate
    /// (and the destination window to the target chat) before this reads and transplants.
    /// <paramref name="destinationPage"/> may be null for a dry run.
    /// </summary>
    public async Task<MigrationResult> RunOnPagesAsync(
        IPlatformAdapter source, IPage sourcePage,
        IPlatformAdapter destination, IPage destinationPage,
        MigrationOptions? options = null, CancellationToken cancellationToken = default,
        SessionCredentials? destinationCredentials = null,
        TransportPreference transport = TransportPreference.Auto,
        SessionCredentials? sourceCredentials = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(sourcePage);
        ArgumentNullException.ThrowIfNull(destination);
        options ??= new MigrationOptions();

        var savedPath = string.Empty;
        var read = 0;
        NetworkCapture? capture = null;
        try
        {
            Report($"Reading messages from {source.Name}…", 0, 0);
            // Read through the resilient reader: under Auto it prefers the API (full conversation with
            // every provider field — tokens, timestamps, model — preserved verbatim in Message.Raw) and
            // falls back to DOM scraping when there is no conversation id/credentials or the API fails.
            var reader = TransportRegistry.CreateReader(source.Name, transport);
            reader.OnSelected = k => Report($"Reading messages from {source.Name} (via {k} transport)…", 0, 0);
            reader.OnFailover = (k, ex) => Report($"{source.Name} {k} read failed: {ex.Message} — falling back…", 0, 0);
            var readCtx = new ChatContext
            {
                Page = sourcePage,
                Credentials = sourceCredentials,
                ConversationId = source.ExtractConversationId(sourcePage.Url)
            };
            var session = await reader.ReadAsync(readCtx, cancellationToken);
            read = session.Messages.Count;

            savedPath = _store.Save(session);
            Report($"Saved {session.Messages.Count} messages → {savedPath}", 0, session.Messages.Count);

            if (options.DryRun)
            {
                Report("Dry run complete — no injection.", session.Messages.Count, session.Messages.Count);
                return new MigrationResult(true, session.Messages.Count, 0, savedPath, "Dry run — no injection.");
            }

            // Browser-free destinations (e.g. DuckDuckGo via the headless API) have no page — the send
            // goes through the API transport. Only require a page when the destination needs a browser.
            if (destination.RequiresBrowser)
                ArgumentNullException.ThrowIfNull(destinationPage);

            // Optional wire tap: record what the destination's own front-end sends during injection.
            // (Needs a live page; skipped for browser-free destinations.)
            capture = string.IsNullOrWhiteSpace(options.NetworkCaptureDirectory) || destinationPage is null
                ? null
                : new NetworkCapture(destinationPage, options.NetworkCaptureDirectory);

            var result = options.Mode == MigrationMode.BlockTransplant
                ? await TransplantAsync(source, destination, destinationPage, session, savedPath, options, destinationCredentials, transport, cancellationToken)
                : await PerTurnReplayAsync(destination, destinationPage, session, savedPath, options, destinationCredentials, transport, cancellationToken);

            if (capture is not null)
                Report($"Captured {capture.Recorded} send-RPC request(s) → {capture.FilePath}",
                    session.Messages.Count, session.Messages.Count);

            return result;
        }
        catch (Exception ex) when (IsPageClosedError(ex))
        {
            // A browser window was closed (by the user or the site) mid-run. Stop cleanly rather than
            // surfacing a raw Playwright "Target page, context or browser has been closed" exception.
            var which = sourcePage.IsClosed ? "source"
                : destinationPage is { IsClosed: true } ? "destination"
                : "browser";
            var capNote = capture is { Recorded: > 0 } c
                ? $" {c.Recorded} request(s) were captured before it closed → {c.FilePath}"
                : string.Empty;
            var msg = $"The {which} window was closed before the run finished — stopped cleanly.{capNote}";
            Report(msg, 0, 0);
            return new MigrationResult(false, read, 0, savedPath, msg);
        }
        finally
        {
            capture?.Dispose();
        }
    }

    /// <summary>
    /// True if <paramref name="ex"/> (or any inner exception) is a browser/page-closed signal —
    /// the expected outcome when a window is closed mid-run, not a real fault. Lets callers report
    /// it cleanly instead of dumping a raw Playwright exception.
    /// </summary>
    public static bool IsPageClosedError(Exception ex)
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

    /// <summary>
    /// Sends a framing preamble, then the whole conversation as one context block, then leaves the
    /// trailing prompt UNSENT in the input box for the user to review and send.
    /// </summary>
    private async Task<MigrationResult> TransplantAsync(
        IPlatformAdapter source, IPlatformAdapter destination, IPage? destinationPage,
        Session session, string savedPath, MigrationOptions options,
        SessionCredentials? destinationCredentials, TransportPreference transport, CancellationToken cancellationToken)
    {
        var preamble = MigrationRoutine.Format(
            options.Preamble ?? MigrationRoutine.DefaultPreamble, source.Name, destination.Name);
        var trailing = MigrationRoutine.Format(
            options.TrailingPrompt ?? MigrationRoutine.DefaultTrailingPrompt, source.Name, destination.Name);
        var block = MessageConverter.ToContextBlock(session, options.Strategy);

        const int total = 2; // preamble + context block (trailing is fill-only)

        // Preamble (if any) then the context block, delivered through the resilient sender: DOM drives
        // the page exactly as before; the API transport joins them into one turn. Trailing is left
        // UNSENT in the input box on the DOM path (dropped on the API path — there is no input box).
        var messages = new List<string>(2);
        if (!string.IsNullOrWhiteSpace(preamble)) messages.Add(preamble);
        messages.Add(block);

        Report("Sending conversation as context…", 1, total);
        var sender = TransportRegistry.CreateSender(destination.Name, transport);
        sender.OnSelected = k => Report($"Sending conversation as context (via {k} transport)…", 1, total);
        sender.OnFailover = (k, ex) => Report($"{destination.Name} {k} transport failed: {ex.Message} — falling back…", 1, total);
        var ctx = new ChatContext { Page = destinationPage, Credentials = destinationCredentials, Diagnostic = m => Report(m, 0, 0) };
        await sender.SendAsync(ctx,
            new OutgoingChat(messages, string.IsNullOrWhiteSpace(trailing) ? null : trailing), cancellationToken);

        var summary = $"Transplanted {session.Messages.Count} messages into {destination.Name} as context. "
            + (string.IsNullOrWhiteSpace(trailing)
                ? "Done."
                : "Your prompt is waiting in the input box — review and press Send.");
        Report(summary, total, total);
        return new MigrationResult(true, session.Messages.Count, session.Messages.Count, savedPath, summary);
    }

    /// <summary>
    /// Per-turn replay: re-sends only the original <b>user</b> turns, one at a time, waiting for the
    /// destination to answer each. This produces a real back-and-forth, but the assistant replies are
    /// the destination's own — a chat UI has no way to author the original assistant turns.
    /// </summary>
    private async Task<MigrationResult> PerTurnReplayAsync(
        IPlatformAdapter destination, IPage? destinationPage,
        Session session, string savedPath, MigrationOptions options,
        SessionCredentials? destinationCredentials, TransportPreference transport, CancellationToken cancellationToken)
    {
        var userTurns = session.Messages
            .Where(m => m.Role == Role.User)
            .OrderBy(m => m.Index)
            .Select(m => m.Content)
            .ToList();

        Report($"Replaying {userTurns.Count} user message(s)…", 0, userTurns.Count);
        var sender = TransportRegistry.CreateSender(destination.Name, transport);
        sender.OnSelected = k => Report($"Replaying {userTurns.Count} user message(s) (via {k} transport)…", 0, userTurns.Count);
        sender.OnFailover = (k, ex) => Report($"{destination.Name} {k} transport failed: {ex.Message} — falling back…", 0, userTurns.Count);
        var ctx = new ChatContext { Page = destinationPage, Credentials = destinationCredentials, Diagnostic = m => Report(m, 0, 0) };
        await sender.SendAsync(ctx, new OutgoingChat(userTurns), cancellationToken);

        var summary = $"Replayed {userTurns.Count} user message(s) into {destination.Name}; it generated its own replies.";
        Report(summary, userTurns.Count, userTurns.Count);
        return new MigrationResult(true, session.Messages.Count, userTurns.Count, savedPath, summary);
    }

    private void Report(string status, int current, int total)
        => Progress?.Invoke(new MigrationProgress(status, current, total));
}
