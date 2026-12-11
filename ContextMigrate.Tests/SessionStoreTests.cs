using ContextMigrate.Core.Models;
using ContextMigrate.Core.Persistence;
using Xunit;

namespace ContextMigrate.Tests;

public sealed class SessionStoreTests : IDisposable
{
    private readonly string _tempDir =
        Path.Combine(Path.GetTempPath(), "ctxmig-tests-" + Guid.NewGuid().ToString("N"));

    private static Session SampleSession() => new(
        SourcePlatform: "chatgpt",
        Messages: new[]
        {
            new Message(Role.User, "Hello **world**", 0),
            new Message(Role.Assistant, "Here is code:\n```cs\nvar x = 1;\n```", 1),
        },
        CreatedAt: new DateTimeOffset(2026, 6, 14, 10, 30, 0, TimeSpan.Zero));

    [Fact]
    public void Save_then_Load_round_trips_session()
    {
        var store = new SessionStore(_tempDir);
        var original = SampleSession();

        var path = store.Save(original);
        var loaded = store.Load(path);

        Assert.Equal(original.SourcePlatform, loaded.SourcePlatform);
        Assert.Equal(original.CreatedAt, loaded.CreatedAt);
        Assert.Equal(original.Messages, loaded.Messages);
    }

    [Fact]
    public void Save_preserves_markdown_verbatim()
    {
        var store = new SessionStore(_tempDir);
        var original = SampleSession();

        var loaded = store.Load(store.Save(original));

        Assert.Equal("Here is code:\n```cs\nvar x = 1;\n```", loaded.Messages[1].Content);
    }

    [Fact]
    public void Saved_json_uses_string_enum_for_role()
    {
        var store = new SessionStore(_tempDir);

        var path = store.Save(SampleSession());
        var json = File.ReadAllText(path);

        Assert.Contains("\"User\"", json);
        Assert.Contains("\"Assistant\"", json);
        Assert.DoesNotContain("\"role\":0", json);
    }

    [Fact]
    public void List_returns_saved_sessions_newest_first()
    {
        var store = new SessionStore(_tempDir);
        var first = store.Save(SampleSession() with { CreatedAt = DateTimeOffset.UtcNow.AddMinutes(-5) });
        var second = store.Save(SampleSession() with { SourcePlatform = "claude" });

        var list = store.List();

        Assert.Equal(2, list.Count);
        Assert.Equal(Path.GetFileName(second), Path.GetFileName(list[0]));
        Assert.Equal(Path.GetFileName(first), Path.GetFileName(list[1]));
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }
}
