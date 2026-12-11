using ContextMigrate.Core.Browser;
using Xunit;

namespace ContextMigrate.Tests;

public sealed class BrowserSessionTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "cm-bs-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private string StageExe(string folder, params string[] relativeParts)
    {
        var dir = Path.Combine(_root, folder, Path.Combine(relativeParts[..^1]));
        Directory.CreateDirectory(dir);
        var exe = Path.Combine(_root, folder, Path.Combine(relativeParts));
        File.WriteAllText(exe, "stub");
        return exe;
    }

    [Theory]
    [InlineData(BrowserEngine.Chromium, "chromium-1214", new[] { "chrome-win", "chrome.exe" })]
    [InlineData(BrowserEngine.Firefox, "firefox-1509", new[] { "firefox", "firefox.exe" })]
    [InlineData(BrowserEngine.Webkit, "webkit-2265", new[] { "Playwright.exe" })]
    public void ResolveExecutablePath_finds_staged_binary(BrowserEngine engine, string folder, string[] rel)
    {
        var expected = StageExe(folder, rel);
        var resolved = BrowserSession.ResolveExecutablePath(_root, engine);
        Assert.Equal(expected, resolved);
    }

    [Fact]
    public void ResolveExecutablePath_picks_highest_revision()
    {
        StageExe("chromium-1100", "chrome-win", "chrome.exe");
        var newer = StageExe("chromium-1214", "chrome-win", "chrome.exe");
        Assert.Equal(newer, BrowserSession.ResolveExecutablePath(_root, BrowserEngine.Chromium));
    }

    [Fact]
    public void ResolveExecutablePath_ignores_headless_shell_sibling()
    {
        // "chromium-headless-shell-1214" starts with "chromium-" but must not be chosen.
        StageExe("chromium-headless-shell-1214", "chrome-headless-shell.exe");
        var real = StageExe("chromium-1214", "chrome-win", "chrome.exe");
        Assert.Equal(real, BrowserSession.ResolveExecutablePath(_root, BrowserEngine.Chromium));
    }

    [Fact]
    public void ResolveExecutablePath_throws_when_no_binary_staged()
    {
        Directory.CreateDirectory(_root);
        Assert.Throws<FileNotFoundException>(
            () => BrowserSession.ResolveExecutablePath(_root, BrowserEngine.Chromium));
    }

    [Fact]
    public void ResolveExecutablePath_throws_when_folder_present_but_exe_missing()
    {
        Directory.CreateDirectory(Path.Combine(_root, "firefox-1509", "firefox"));
        Assert.Throws<FileNotFoundException>(
            () => BrowserSession.ResolveExecutablePath(_root, BrowserEngine.Firefox));
    }

    [Fact]
    public void ResolveExecutablePath_throws_when_root_missing()
    {
        Assert.Throws<DirectoryNotFoundException>(
            () => BrowserSession.ResolveExecutablePath(_root, BrowserEngine.Chromium));
    }

    [Theory]
    [InlineData(null, "default")]
    [InlineData("", "default")]
    [InlineData("  ", "default")]
    [InlineData(" alice ", "alice")]
    public void ResolveProfileDirectory_nests_engine_and_profile(string? profile, string expectedLeaf)
    {
        var dir = BrowserSession.ResolveProfileDirectory(_root, BrowserEngine.Firefox, profile);
        var expected = Path.Combine(_root, "pw-profile", "firefox", expectedLeaf);
        Assert.Equal(expected, dir);
    }

    [Fact]
    public void ResolveProfileDirectory_uses_chrome_segment_for_chrome_engine()
    {
        var dir = BrowserSession.ResolveProfileDirectory(_root, BrowserEngine.Chrome, "work");
        Assert.Equal(Path.Combine(_root, "pw-profile", "chrome", "work"), dir);
    }

    [Fact]
    public void ResolveExecutablePath_rejects_chrome_engine()
    {
        // Chrome (CDP) uses installed Google Chrome, not a staged binary.
        Assert.Throws<InvalidOperationException>(
            () => BrowserSession.ResolveExecutablePath(_root, BrowserEngine.Chrome));
    }

    [Fact]
    public void FindFirstExisting_returns_first_present_path()
    {
        Directory.CreateDirectory(_root);
        var missing = Path.Combine(_root, "nope.exe");
        var present = Path.Combine(_root, "here.exe");
        File.WriteAllText(present, "x");

        Assert.Equal(present, BrowserSession.FindFirstExisting([missing, present]));
    }

    [Fact]
    public void ResolveCdpBrowserPath_prefers_installed_chrome_over_staged_chromium()
    {
        StageExe("chromium-1214", "chrome-win", "chrome.exe");
        var installed = StageExe("installed", "chrome.exe");

        Assert.Equal(installed, BrowserSession.ResolveCdpBrowserPath(_root, [installed]));
    }

    [Fact]
    public void ResolveCdpBrowserPath_falls_back_to_staged_chromium()
    {
        var chromium = StageExe("chromium-1214", "chrome-win", "chrome.exe");

        Assert.Equal(chromium, BrowserSession.ResolveCdpBrowserPath(_root, [Path.Combine(_root, "none.exe")]));
    }

    [Fact]
    public void ResolveCdpBrowserPath_says_what_to_do_when_there_is_no_browser()
    {
        var ex = Assert.Throws<FileNotFoundException>(() => BrowserSession.ResolveCdpBrowserPath(_root, []));

        Assert.Contains("Update Browsers", ex.Message);
    }

    [Fact]
    public void FindFirstExisting_returns_null_when_none_present()
    {
        Assert.Null(BrowserSession.FindFirstExisting(
            [Path.Combine(_root, "a.exe"), Path.Combine(_root, "b.exe")]));
    }
}
