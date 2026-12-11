using ContextMigrate.Core.Transports.Api;
using Xunit;
using Xunit.Abstractions;

namespace ContextMigrate.Tests;

public class VqdJsSolverTests
{
    private const string ChromeUserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/149.0.0.0 Safari/537.36";

    private readonly ITestOutputHelper _output;
    public VqdJsSolverTests(ITestOutputHelper output) => _output = output;

    private static string LoadSampleChallenge()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "vqd-challenge-sample.b64");
        return File.ReadAllText(path).Trim();
    }

    [Fact]
    public void Solve_ExecutesProbes_AndProducesExpectedRawHashes()
    {
        var result = VqdJsSolver.Solve(LoadSampleChallenge(), ChromeUserAgent);

        Assert.NotNull(result);
        _output.WriteLine($"server_hashes : {string.Join(", ", result!.ServerHashes)}");
        _output.WriteLine($"client_raw    : {string.Join(", ", result.ClientHashesRaw)}");
        _output.WriteLine($"challenge_id  : {result.ChallengeId}");
        _output.WriteLine($"timestamp     : {result.Timestamp}");
        _output.WriteLine($"debug         : {result.Debug}");

        Assert.Equal(3, result.ServerHashes.Length);
        Assert.Equal(3, result.ClientHashesRaw.Length);

        // client_hashes[0] is the user agent verbatim.
        Assert.Equal(ChromeUserAgent, result.ClientHashesRaw[0]);

        // DOM probe: 13 boolean checks, exactly one false (Object.isSealed(Math)) -> seed 0x19ce + 12 = 6618.
        Assert.Equal("6618", result.ClientHashesRaw[1]);
        // Bot probe: 3 checks, all false for a clean browser -> seed 0x896 + 0 = 2198.
        Assert.Equal("2198", result.ClientHashesRaw[2]);
    }
}
