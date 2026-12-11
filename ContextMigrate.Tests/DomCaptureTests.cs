using ContextMigrate.Core.Capture;
using Xunit;

namespace ContextMigrate.Tests;

public sealed class DomCaptureTests
{
    [Fact]
    public void Truncate_collapses_newlines_to_single_line()
    {
        Assert.Equal("a b c", DomCapture.Truncate("a\r\nb\nc", 100));
    }

    [Fact]
    public void Truncate_caps_length_and_appends_ellipsis()
    {
        var result = DomCapture.Truncate(new string('x', 50), 10);
        Assert.Equal(new string('x', 10) + "…", result);
    }

    [Fact]
    public void Truncate_leaves_short_text_unchanged()
    {
        Assert.Equal("hello", DomCapture.Truncate("  hello  ", 10));
    }
}
