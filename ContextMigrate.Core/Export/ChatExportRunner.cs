using System.Text.Json;
using ContextMigrate.Core.Browser;
using Microsoft.Playwright;

namespace ContextMigrate.Core.Export;

/// <summary>Drives one provider's export: open its tab, wait for login, list every chat, read each, write files.</summary>
public static class ChatExportRunner
{
    /// <summary>The whole job for one provider: open + sign in, list, then export what is new or changed.</summary>
    public static async Task<ExportResult> RunAsync(
        BrowserSession session, IChatExporter exporter, ChatExportWriter writer, ExportOptions options,
        Action<string> log, CancellationToken ct = default)
    {
        var page = await OpenProviderAsync(session, exporter, log, ct);
        // Saved list + incremental head (Force or FullList re-lists everything).
        var chats = await ChatListCache.ListAsync(page, exporter, writer.Root, options.IncludeArchived,
            options.FullList || options.Force, log, ct);
        if (options.Limit is { } limit) chats = chats.Take(limit).ToList();
        return await ExportChatsAsync(page, exporter, writer, options, chats, log, ct);
    }

    /// <summary>Opens (or reuses) the provider's tab and waits until the user is signed in.</summary>
    public static async Task<IPage> OpenProviderAsync(
        BrowserSession session, IChatExporter exporter, Action<string> log, CancellationToken ct = default)
    {
        exporter.Log = log;
        var page = await session.GetOrOpenPageAsync(exporter.UrlMatch, exporter.HomeUrl);

        // Already running in the background (an earlier sign-in was handed over): if this provider is signed in too,
        // carry on; if not, bring the window back for the sign-in.
        if (session.IsHeadless)
        {
            if (await WaitAuthenticatedAsync(page, exporter, 6, ct)) return page;
            log($"[{exporter.Provider}] not signed in — opening the browser window to sign in…");
            await session.SwitchModeAsync(headless: false);
            page = await session.GetOrOpenPageAsync(exporter.UrlMatch, exporter.HomeUrl);
        }
        else log($"[{exporter.Provider}] Opened {exporter.HomeUrl}. Sign in in the browser window if prompted — waiting…");

        if (!await WaitAuthenticatedAsync(page, exporter, 80, ct))
        {
            ct.ThrowIfCancellationRequested();
            throw new InvalidOperationException($"{exporter.Provider}: not signed in after 4 minutes.");
        }

        // Signed in: move the browser to the background so the window can be closed. If the site won't accept the
        // background browser, go back to the window and keep it.
        if (session.CanSwitchMode && !session.IsHeadless)
        {
            log($"[{exporter.Provider}] signed in — moving to a background browser; you can close the window.");
            await session.SwitchModeAsync(headless: true);
            var bg = await session.GetOrOpenPageAsync(exporter.UrlMatch, exporter.HomeUrl);
            if (await WaitAuthenticatedAsync(bg, exporter, 6, ct)) return bg;

            log($"[{exporter.Provider}] the site did not accept the background browser — reopening the window; keep it open.");
            await session.SwitchModeAsync(headless: false);
            page = await session.GetOrOpenPageAsync(exporter.UrlMatch, exporter.HomeUrl);
            if (!await WaitAuthenticatedAsync(page, exporter, 6, ct))
                throw new InvalidOperationException($"{exporter.Provider}: signed out while switching browser mode.");
        }
        return page;
    }

    private static async Task<bool> WaitAuthenticatedAsync(IPage page, IChatExporter exporter, int ticks, CancellationToken ct)
    {
        for (var i = 0; i < ticks && !ct.IsCancellationRequested; i++)
        {
            try { if (await exporter.IsAuthenticatedAsync(page)) return true; }
            catch (PlaywrightException) { /* page mid-navigation */ }
            await Task.Delay(3000, ct);
        }
        return false;
    }

    /// <summary>Reads one chat and returns it in the on-disk shape (no pause — callers pace themselves).</summary>
    public static async Task<ExportedChat> ReadChatAsync(
        IPage page, IChatExporter exporter, ChatSummary chat, CancellationToken ct = default)
    {
        var read = await exporter.ReadAsync(page, chat, ct);
        return new ExportedChat(exporter.Provider, chat.Id, chat.Title, chat.CreatedAt, chat.UpdatedAt,
            DateTimeOffset.UtcNow, read.Messages, chat.Raw);
    }

    /// <summary>The same jittered, drifting pause the export loop uses before each read.</summary>
    public static Task PauseBeforeReadAsync(int delayMs, CancellationToken ct = default) =>
        ExportThrottle.ReadPauseAsync(delayMs, ct);

    /// <summary>
    /// Exports the given chats. Chats already up to date are skipped (unless <c>Force</c>); chats present in
    /// <paramref name="alreadyRead"/> (e.g. previewed in the UI) are written without another request; every other
    /// read is paced, counts toward <c>MaxReads</c>, and three failures in a row stop the run.
    /// </summary>
    public static async Task<ExportResult> ExportChatsAsync(
        IPage page, IChatExporter exporter, ChatExportWriter writer, ExportOptions options,
        IReadOnlyList<ChatSummary> chats, Action<string> log, CancellationToken ct = default,
        IReadOnlyDictionary<string, ExportedChat>? alreadyRead = null)
    {
        exporter.Log = log;
        var canFetchAssets = options.DownloadAssets && (object?)page is not null;   // tests pass no page
        int exported = 0, skipped = 0, failed = 0, n = 0, consecutiveFailures = 0, reads = 0;

        // Images/files the chat refers to are saved next to it; an asset problem never fails the chat.
        async Task<ExportedChat> WithAssets(ExportedChat c)
        {
            if (!canFetchAssets) return c;
            try { return await ChatAssets.AttachAsync(page, exporter, c, writer.Root, log, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log($"[{exporter.Provider}]      images/files not saved for {c.Id}: {ex.Message}");
                return c;
            }
        }

        try
        {
            foreach (var chat in chats)
            {
                ct.ThrowIfCancellationRequested();
                n++;
                if (!options.Force && writer.IsUpToDate(exporter.Provider, chat))
                {
                    // Exported before images/files were saved: fetch them from the chat already on disk (no re-read).
                    if (canFetchAssets && writer.NeedsAssets(exporter.Provider, chat.Id)
                        && writer.TryRead(exporter.Provider, chat.Id) is { } old)
                        writer.WriteChat(await WithAssets(old));
                    skipped++;
                    continue;
                }

                if (alreadyRead is not null && alreadyRead.TryGetValue(chat.Id, out var have))
                {
                    writer.WriteChat(await WithAssets(have));
                    exported++;
                    log($"[{exporter.Provider}] {n}/{chats.Count} {have.Messages.Count,4} msgs  {Truncate(chat.Title)}  (already read)");
                    continue;
                }

                if (consecutiveFailures >= MaxConsecutiveFailures)
                {
                    log($"[{exporter.Provider}] stopping after {MaxConsecutiveFailures} failures in a row (rate limit or block?). Re-run later; finished chats are kept.");
                    break;
                }
                if (options.MaxReads is { } cap && reads >= cap)
                {
                    log($"[{exporter.Provider}] reached the limit of {cap} chats for this run — stopping. Finished chats are kept; run again after the cool-down.");
                    break;
                }

                // Be gentle with the provider: jittered pause before every read (also after a failure).
                await ExportThrottle.ReadPauseAsync(options.DelayMs, ct);
                reads++;
                try
                {
                    var done = await ReadChatAsync(page, exporter, chat, ct);
                    consecutiveFailures = 0;
                    writer.WriteChat(await WithAssets(done));
                    exported++;
                    log($"[{exporter.Provider}] {n}/{chats.Count} {done.Messages.Count,4} msgs  {Truncate(chat.Title)}");
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    failed++;
                    consecutiveFailures++;
                    log($"[{exporter.Provider}] {n}/{chats.Count} FAILED {chat.Id}: {ex.Message}");
                }
            }
        }
        finally { writer.Finish(); }

        return new ExportResult(chats.Count, exported, skipped, failed);
    }

    private const int MaxConsecutiveFailures = 3;

    private static string Truncate(string s) => s.Length > 60 ? s[..60] + "…" : s;
}

/// <summary>Jittered pause (0.5x–1.5x of the requested delay) so requests never arrive in a machine-regular burst.</summary>
internal static class ExportThrottle
{
    private static readonly object Gate = new();
    private static double _pace = 1.0;   // slow-moving speed factor (random walk): stretches run faster, then slower
    private static int _sinceBreak;

    /// <summary>Short jittered pause for list paging.</summary>
    public static Task PauseAsync(int delayMs, CancellationToken ct) =>
        delayMs <= 0 ? Task.CompletedTask : Task.Delay((int)(delayMs * (0.5 + Random.Shared.NextDouble())), ct);

    /// <summary>Pause before a chat read: drifting pace + per-request jitter, with an occasional longer break.</summary>
    public static Task ReadPauseAsync(int delayMs, CancellationToken ct) =>
        delayMs <= 0 ? Task.CompletedTask : Task.Delay(NextReadDelayMs(delayMs, Random.Shared), ct);

    internal static int NextReadDelayMs(int baseMs, Random rng)
    {
        lock (Gate)
        {
            _pace = Math.Clamp(_pace + (rng.NextDouble() - 0.5) * 0.3, 0.6, 1.7);
            var ms = baseMs * _pace * (0.6 + rng.NextDouble() * 0.8);
            _sinceBreak++;
            if (_sinceBreak >= 12 && rng.NextDouble() < 0.08)
            {
                _sinceBreak = 0;
                ms = baseMs * (4 + rng.NextDouble() * 8);   // a longer "reading" pause (16–48 s at the default)
            }
            return (int)Math.Max(ms, baseMs * 0.5);          // never faster than half the configured delay
        }
    }
}
