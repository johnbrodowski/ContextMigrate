using ContextMigrate.Core.Adapters;
using ContextMigrate.Core.Transports.Api;
using Xunit;

namespace ContextMigrate.Tests;

public sealed class PlatformRegistryTests
{
    [Theory]
    [InlineData("chatgpt")]
    [InlineData("claude")]
    [InlineData("gemini")]
    [InlineData("grok")]
    public void Create_resolves_each_registered_platform(string name)
    {
        var adapter = PlatformRegistry.Create(name);
        Assert.Equal(name, adapter.Name);
    }

    [Fact]
    public void Create_is_case_insensitive_and_trims()
    {
        var adapter = PlatformRegistry.Create("  ChatGPT ");
        Assert.Equal("chatgpt", adapter.Name);
    }

    [Fact]
    public void Create_throws_for_unknown_platform()
    {
        Assert.Throws<ArgumentException>(() => PlatformRegistry.Create("bard"));
    }

    [Fact]
    public void Names_match_creatable_adapters()
    {
        foreach (var name in PlatformRegistry.Names)
            Assert.Equal(name, PlatformRegistry.Create(name).Name);
    }

    [Fact]
    public void Every_adapter_exposes_complete_selectors()
    {
        foreach (var name in PlatformRegistry.Names)
        {
            var s = PlatformRegistry.Create(name).Selectors;
            Assert.False(string.IsNullOrWhiteSpace(s.UrlMatch));
            Assert.False(string.IsNullOrWhiteSpace(s.HomeUrl));
            Assert.False(string.IsNullOrWhiteSpace(s.InputField));
            Assert.False(string.IsNullOrWhiteSpace(s.SendButton));
        }
    }

    [Theory]
    [InlineData("https://chatgpt.com/c/67b12345-1234-5678-9abc-def012345678", "67b12345-1234-5678-9abc-def012345678")]
    [InlineData("https://chatgpt.com/c/67b12345-1234-5678-9abc-def012345678?model=gpt-4o", "67b12345-1234-5678-9abc-def012345678")]
    [InlineData("https://chatgpt.com/g/g-abc123-my-gpt/c/67b12345-1234-5678-9abc-def012345678", "67b12345-1234-5678-9abc-def012345678")]
    [InlineData("https://chatgpt.com/g/g-p-67abc123-project/c/67b12345-1234-5678-9abc-def012345678#top", "67b12345-1234-5678-9abc-def012345678")]
    [InlineData("https://chatgpt.com/", null)]
    [InlineData("https://chatgpt.com/g/g-abc123-my-gpt", null)]
    [InlineData("https://chatgpt.com/c/not-a-uuid", null)]
    [InlineData("", null)]
    public void ChatGpt_extracts_conversation_id_from_url(string url, string? expected)
    {
        var adapter = PlatformRegistry.Create("chatgpt");
        Assert.Equal(expected, adapter.ExtractConversationId(url));
    }

    [Theory]
    [InlineData("https://gemini.google.com/app/4d2eb902c282f45f", "c_4d2eb902c282f45f")]
    [InlineData("https://gemini.google.com/u/1/app/4d2eb902c282f45f?hl=en", "c_4d2eb902c282f45f")]
    [InlineData("https://gemini.google.com/app/c_4d2eb902c282f45f", "c_4d2eb902c282f45f")]
    [InlineData("https://gemini.google.com/app", null)]
    [InlineData("https://gemini.google.com/app/", null)]
    [InlineData("https://gemini.google.com/app/settings", null)]
    [InlineData("https://gemini.google.com/app/4d2eb902c282f45fxyz", null)]
    [InlineData("", null)]
    public void Gemini_extracts_conversation_id_from_url(string url, string? expected)
    {
        var adapter = PlatformRegistry.Create("gemini");
        Assert.Equal(expected, adapter.ExtractConversationId(url));
    }

    [Theory]
    [InlineData("chatgpt")]
    [InlineData("claude")]
    [InlineData("deepseek")]
    [InlineData("aistudio")]
    public void LivePageChat_accepts_providers_with_adapter_and_exporter(string provider)
    {
        using var chat = new LivePageChat(provider, "default");
        Assert.Equal(provider, chat.Provider);
    }

    [Fact]
    public void LivePageChat_rejects_provider_without_exporter()
    {
        Assert.Throws<ArgumentException>(() => new LivePageChat("duckduckgo", "default"));
    }
}
