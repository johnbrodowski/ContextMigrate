using ContextMigrate.Core.Browser;
using ContextMigrate.Core.Transports.Api;
using Microsoft.Playwright;
using Xunit;
using Xunit.Abstractions;

namespace ContextMigrate.Tests;

/// <summary>
/// Live end-to-end check (needs a real browser + network): drives the production
/// <see cref="DuckInPage.SendAsync"/> against a real duck.ai page and confirms the in-page VQD solve gets
/// the chat turn accepted (HTTP 200, not 418). Not a CI test.
/// </summary>
public sealed class DuckInPagePrototype
{
    private readonly ITestOutputHelper _out;
    public DuckInPagePrototype(ITestOutputHelper o) => _out = o;

    [Fact(Skip = "Live test: opens a real browser and sends a message to duck.ai. Remove Skip to run it manually.")]
    public async Task ProductionSend_InPage_IsAccepted()
    {
        await using var session = await BrowserSession.LaunchAsync(BrowserEngine.Chromium, "duck-proto", headless: false);
        var page = await session.GetOrOpenPageAsync("duck", "https://duckduckgo.com/?q=DuckDuckGo+AI+Chat&ia=chat&duckai=1");

        int chatStatus = -1;
        page.Response += (_, resp) =>
        {
            if (resp.Url.Contains("/duckchat/v1/chat")) chatStatus = resp.Status;
        };

        // Throws TransportException on non-2xx (incl. the 418 challenge rejection).
        await DuckInPage.SendAsync(page, "tinfoil/gpt-oss-120b", "Say hello in exactly five words.", "duckduckgo");

        _out.WriteLine($"/chat status = {chatStatus}");
        Assert.Equal(200, chatStatus);
    }
}
