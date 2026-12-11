using ContextMigrate.Core.Transports;
using Xunit;

namespace ContextMigrate.Tests;

public sealed class SessionCredentialStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "cmcreds-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Save_then_load_round_trips()
    {
        var store = new SessionCredentialStore(_dir);
        var creds = new SessionCredentials(
            "grok",
            [new HarvestedCookie("sso", "abc", ".grok.com", "/"),
             new HarvestedCookie("cf_clearance", "xyz", ".grok.com", "/")],
            "Mozilla/5.0 Test",
            DateTimeOffset.UtcNow,
            new Dictionary<string, string> { ["at"] = "tok" });

        store.Save(creds);
        Assert.True(store.Has("grok"));

        var loaded = store.Load("grok");
        Assert.NotNull(loaded);
        Assert.Equal("grok", loaded!.Provider);
        Assert.Equal(2, loaded.Cookies.Count);
        Assert.Equal("sso", loaded.Cookies[0].Name);
        Assert.Equal("Mozilla/5.0 Test", loaded.UserAgent);
        Assert.Equal("tok", loaded.Tokens!["at"]);
    }

    [Fact]
    public void Load_absent_returns_null()
    {
        var store = new SessionCredentialStore(_dir);
        Assert.Null(store.Load("claude"));
        Assert.False(store.Has("claude"));
    }

    [Fact]
    public void IsUsable_respects_age_and_content()
    {
        var fresh = new SessionCredentials("g", [new HarvestedCookie("a", "b", "d", "/")], "ua", DateTimeOffset.UtcNow);
        Assert.True(fresh.IsUsable(TimeSpan.FromHours(1)));

        var stale = fresh with { HarvestedAt = DateTimeOffset.UtcNow - TimeSpan.FromDays(2) };
        Assert.False(stale.IsUsable(TimeSpan.FromHours(1)));

        var empty = fresh with { Cookies = [] };
        Assert.False(empty.IsUsable(TimeSpan.FromHours(1)));
    }

    private static SessionCredentials Creds(string provider, string cookieVal = "v") =>
        new(provider, [new HarvestedCookie("sid", cookieVal, ".x.com", "/")], "ua", DateTimeOffset.UtcNow);

    [Fact]
    public void Named_sessions_are_isolated_and_listed()
    {
        var store = new SessionCredentialStore(_dir);
        store.Save(Creds("gemini", "free-cookie"), "free");
        store.Save(Creds("gemini", "paid-cookie"), "paid");

        Assert.Equal(["free", "paid"], store.ListSessions("gemini").OrderBy(s => s));
        Assert.Equal("free-cookie", store.Load("gemini", "free")!.Cookies[0].Value);
        Assert.Equal("paid-cookie", store.Load("gemini", "paid")!.Cookies[0].Value);
        Assert.True(store.Has("gemini", "free"));
        Assert.False(store.Has("gemini", "missing"));
    }

    [Fact]
    public void Saving_a_session_makes_it_active()
    {
        var store = new SessionCredentialStore(_dir);
        store.Save(Creds("gemini"), "free");
        Assert.Equal("free", store.GetActiveSession("gemini"));
        store.Save(Creds("gemini"), "paid");
        Assert.Equal("paid", store.GetActiveSession("gemini"));

        store.SetActiveSession("gemini", "free");
        Assert.Equal("free", store.GetActiveSession("gemini"));
    }

    [Fact]
    public void Legacy_default_file_surfaces_as_default_session()
    {
        var store = new SessionCredentialStore(_dir);
        store.Save(Creds("grok")); // no session -> legacy {provider}.creds
        Assert.Contains(SessionCredentialStore.DefaultSession, store.ListSessions("grok"));
        Assert.NotNull(store.Load("grok", SessionCredentialStore.DefaultSession));
    }

    [Fact]
    public void Delete_removes_session_and_repoints_active()
    {
        var store = new SessionCredentialStore(_dir);
        store.Save(Creds("gemini"), "free");
        store.Save(Creds("gemini"), "paid"); // active = paid
        store.Delete("gemini", "paid");
        Assert.DoesNotContain("paid", store.ListSessions("gemini"));
        Assert.Equal("free", store.GetActiveSession("gemini")); // repointed to remaining
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true); } catch { }
    }
}
