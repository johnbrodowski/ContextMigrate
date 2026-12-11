using ContextMigrate.Core.Export;
using ContextMigrate.Core.Models;
using Microsoft.Playwright;
using Xunit;

namespace ContextMigrate.Tests;

public sealed class ExportPolicyTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ctxmig-policy-" + Guid.NewGuid().ToString("N"));

    private sealed class FakeExporter : IChatExporter
    {
        public int Reads;
        public string Provider => "fake";
        public string UrlMatch => "fake.test";
        public string HomeUrl => "https://fake.test";
        public Action<string>? Log { get; set; }
        public Task<bool> IsAuthenticatedAsync(IPage page) => Task.FromResult(true);
        public Task<IReadOnlyList<ChatSummary>> ListAsync(IPage page, bool includeArchived, CancellationToken ct = default,
            Func<ChatSummary, bool>? isCached = null) =>
            Task.FromResult<IReadOnlyList<ChatSummary>>([]);
        public Task<Session> ReadAsync(IPage page, ChatSummary chat, CancellationToken ct = default)
        {
            Reads++;
            return Task.FromResult(new Session("fake", [new Message(Role.User, "q " + chat.Id, 0), new Message(Role.Assistant, "a", 1)], DateTimeOffset.UtcNow));
        }
    }

    private static ChatSummary Summary(string id) =>
        new(id, "Chat " + id, null, new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero));

    private static ExportOptions Fast(int? maxReads = null, bool force = false) =>
        new("unused", Force: force, DelayMs: 0, MaxReads: maxReads);

    [Fact]
    public async Task MaxReads_stops_the_run_and_keeps_finished_chats()
    {
        var writer = new ChatExportWriter(_dir);
        var exporter = new FakeExporter();
        var chats = Enumerable.Range(1, 5).Select(i => Summary("c" + i)).ToList();

        var r = await ChatExportRunner.ExportChatsAsync(null!, exporter, writer, Fast(maxReads: 2), chats, _ => { });

        Assert.Equal(2, exporter.Reads);
        Assert.Equal(2, r.Exported);
        Assert.Equal(2, writer.Entries("fake").Count);

        // Next run (after the cool-down) continues where it stopped: the two finished chats are skipped.
        var r2 = await ChatExportRunner.ExportChatsAsync(null!, exporter, new ChatExportWriter(_dir), Fast(maxReads: 2), chats, _ => { });
        Assert.Equal(2, r2.Skipped);
        Assert.Equal(2, r2.Exported);
        Assert.Equal(4, exporter.Reads);
    }

    [Fact]
    public async Task Chats_already_read_are_written_without_another_request_or_cap_use()
    {
        var writer = new ChatExportWriter(_dir);
        var exporter = new FakeExporter();
        var chats = new[] { Summary("a"), Summary("b"), Summary("c") };
        var have = new Dictionary<string, ExportedChat>
        {
            ["a"] = new("fake", "a", "Chat a", null, chats[0].UpdatedAt, DateTimeOffset.UtcNow, [new Message(Role.User, "cached", 0)], null)
        };

        var r = await ChatExportRunner.ExportChatsAsync(null!, exporter, writer, Fast(maxReads: 1), chats, _ => { }, alreadyRead: have);

        Assert.Equal(1, exporter.Reads);          // only "b" was requested; the cap of 1 was not spent on the cached chat
        Assert.Equal(2, r.Exported);
        Assert.Equal("cached", writer.TryRead("fake", "a")!.Messages[0].Content);
    }

    [Fact]
    public void Writer_lookups_report_what_is_on_disk()
    {
        var writer = new ChatExportWriter(_dir);
        Assert.False(writer.Has("fake", "x"));
        Assert.Null(writer.TryRead("fake", "x"));
        writer.WriteChat(new ExportedChat("fake", "x", "T", null, null, DateTimeOffset.UtcNow, [new Message(Role.User, "hi", 0)], null));
        Assert.True(writer.Has("fake", "x"));
        Assert.Equal("hi", writer.TryRead("fake", "x")!.Messages[0].Content);
        Assert.Single(writer.Entries("fake"));
        Assert.Empty(writer.Entries("grok"));
    }

    [Fact]
    public void Settings_defaults_are_slower_for_chatgpt_and_pause_is_clamped()
    {
        var s = ExportSettings.Load(Path.Combine(_dir, "s.json"));
        Assert.Equal(new ProviderPace(12000, 100, 60), s.PaceFor("chatgpt"));
        Assert.Equal(new ProviderPace(4000, 0, 0), s.PaceFor("claude"));

        s.Pace["claude"] = new ProviderPace(100, -5, -1);   // a hand-edited file can't go faster than the floor
        Assert.Equal(new ProviderPace(ExportSettings.MinPauseMs, 0, 0), s.PaceFor("claude"));
    }

    [Fact]
    public void Cooldown_blocks_until_it_elapses_and_survives_a_reload()
    {
        var path = Path.Combine(_dir, "s.json");
        var s = ExportSettings.Load(path);
        var t0 = new DateTimeOffset(2026, 10, 27, 12, 0, 0, TimeSpan.Zero);
        Assert.Equal(TimeSpan.Zero, s.CooldownRemaining("chatgpt", t0));

        s.MarkRun("chatgpt", t0);
        var reloaded = ExportSettings.Load(path);
        Assert.Equal(TimeSpan.FromMinutes(45), reloaded.CooldownRemaining("chatgpt", t0.AddMinutes(15)));
        Assert.Equal(TimeSpan.Zero, reloaded.CooldownRemaining("chatgpt", t0.AddMinutes(61)));
        Assert.Equal(TimeSpan.Zero, reloaded.CooldownRemaining("claude", t0));   // no cool-down configured
    }

    [Theory]
    [InlineData(0.5, "under a minute")]
    [InlineData(47, "47 min")]
    [InlineData(72, "1 h 12 min")]
    public void Describe_formats_the_wait(double minutes, string expected) =>
        Assert.Equal(expected, ExportSettings.Describe(TimeSpan.FromMinutes(minutes)));

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { /* best effort */ } }
}
