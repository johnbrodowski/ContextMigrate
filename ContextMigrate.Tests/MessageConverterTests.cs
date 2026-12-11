using ContextMigrate.Core.Conversion;
using ContextMigrate.Core.Models;
using Xunit;

namespace ContextMigrate.Tests;

public sealed class MessageConverterTests
{
    private static Session Sample() => new(
        SourcePlatform: "chatgpt",
        Messages: new[]
        {
            new Message(Role.Assistant, "second", 1),
            new Message(Role.User, "first", 0),
        },
        CreatedAt: DateTimeOffset.UtcNow);

    [Fact]
    public void Convert_orders_by_index_and_reassigns_sequentially()
    {
        var result = MessageConverter.Convert(Sample(), "claude", InjectionStrategy.PassThrough);

        Assert.Equal(new[] { "first", "second" }, result.Select(m => m.Content));
        Assert.Equal(new[] { 0, 1 }, result.Select(m => m.Index));
    }

    [Fact]
    public void Convert_role_prefixed_labels_each_message()
    {
        var result = MessageConverter.Convert(Sample(), "claude", InjectionStrategy.RolePrefixed);

        Assert.Equal("User: first", result[0].Content);
        Assert.Equal("Assistant: second", result[1].Content);
    }

    [Fact]
    public void Convert_passthrough_preserves_markdown_verbatim()
    {
        var session = new Session("chatgpt",
            new[] { new Message(Role.Assistant, "```cs\nvar x = 1;\n```", 0) },
            DateTimeOffset.UtcNow);

        var result = MessageConverter.Convert(session, "claude", InjectionStrategy.PassThrough);

        Assert.Equal("```cs\nvar x = 1;\n```", result[0].Content);
    }

    [Fact]
    public void Convert_keeps_role_on_each_message()
    {
        var result = MessageConverter.Convert(Sample(), "claude", InjectionStrategy.PassThrough);

        Assert.Equal(Role.User, result[0].Role);
        Assert.Equal(Role.Assistant, result[1].Role);
    }

    [Fact]
    public void ToContextBlock_renders_ordered_role_labelled_block()
    {
        var block = MessageConverter.ToContextBlock(Sample());

        Assert.Equal("User: first\r\n\r\nAssistant: second".ReplaceLineEndings(),
            block.ReplaceLineEndings());
    }
}
