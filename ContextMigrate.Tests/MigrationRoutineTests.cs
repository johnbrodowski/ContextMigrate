using ContextMigrate.Core.Migration;
using Xunit;

namespace ContextMigrate.Tests;

public sealed class MigrationRoutineTests
{
    [Fact]
    public void Format_substitutes_source_and_destination()
    {
        var result = MigrationRoutine.Format(
            "From {source} to {destination}.", "grok", "gemini");

        Assert.Equal("From grok to gemini.", result);
    }

    [Fact]
    public void Format_replaces_all_occurrences_case_insensitively()
    {
        var result = MigrationRoutine.Format("{Source}/{SOURCE}", "grok", "gemini");
        Assert.Equal("grok/grok", result);
    }

    [Fact]
    public void Default_preamble_carries_placeholders()
    {
        Assert.Contains("{source}", MigrationRoutine.DefaultPreamble);
        Assert.Contains("{destination}", MigrationRoutine.DefaultPreamble);
    }
}
