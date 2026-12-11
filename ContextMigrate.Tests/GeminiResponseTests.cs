using System.Text.Json;
using ContextMigrate.Core.Transports.Api;
using Xunit;

namespace ContextMigrate.Tests;

/// <summary>
/// Locks the Gemini <c>StreamGenerate</c> reply parser against the response structure captured live on
/// 2026-06-16. Uses a synthetic-but-faithful response (no real conversation ids / no PII) so the fixture
/// is safe to commit: anti-JSON prefix, length-delimited chunks, streamed partial→final candidates, and
/// interleaved metadata-only chunks.
/// </summary>
public class GeminiResponseTests
{
    // Wraps an inner payload (the decoded chat JSON) in the ["wrb.fr",null,"<json-string>"] envelope and a
    // length-prefixed chunk, exactly as StreamGenerate frames it.
    private static string Chunk(string innerJson)
    {
        var line = JsonSerializer.Serialize(new object?[] { new object?[] { "wrb.fr", null, innerJson } });
        return $"{line.Length}\n{line}\n";
    }

    private const string CId = "c_0123456789abcdef";
    private const string RId = "r_0123456789abcdef";
    private const string RcId = "rc_0123456789abcdef";

    private static string Candidate(string text) =>
        $"[null,[\"{CId}\",\"{RId}\"],null,null,[[\"{RcId}\",[\"{text}\"],null,null,null]]]";

    private static string BuildResponse() =>
        ")]}'\n\n" +
        Chunk(Candidate("PON")) +                                   // streamed partial
        Chunk(Candidate("PONG")) +                                  // streamed partial
        Chunk($"[null,[\"{CId}\",\"{RId}\"],{{\"11\":[\"A Title\"]}}]") + // metadata-only chunk (no candidate)
        Chunk(Candidate("PONG.")) +                                 // final, complete reply
        Chunk($"[null,[\"{CId}\",\"{RId}\"],{{\"44\":true}}]");      // trailing metadata

    [Fact]
    public void ExtractReply_ReturnsLastCompleteCandidate()
    {
        Assert.Equal("PONG.", GeminiResponse.ExtractReply(BuildResponse()));
    }

    [Fact]
    public void ExtractReply_NoCandidate_ReturnsNull()
    {
        var onlyMetadata = ")]}'\n\n" + Chunk($"[null,[\"{CId}\",\"{RId}\"],{{\"44\":true}}]");
        Assert.Null(GeminiResponse.ExtractReply(onlyMetadata));
    }

    [Fact]
    public void ParseConversationIds_ExtractsChainIds()
    {
        var ids = GeminiPayloads.ParseConversationIds(BuildResponse());
        Assert.NotNull(ids);
        Assert.Equal(CId, ids!.Value.C);
        Assert.Equal(RId, ids.Value.R);
        Assert.Equal(RcId, ids.Value.Rc);
    }
}
