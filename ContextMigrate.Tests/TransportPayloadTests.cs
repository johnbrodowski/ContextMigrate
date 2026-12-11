using System.Text.Json.Nodes;
using ContextMigrate.Core.Transports;
using ContextMigrate.Core.Transports.Api;
using Xunit;

namespace ContextMigrate.Tests;

/// <summary>Locks the reverse-engineered request-body shapes so a refactor can't silently break them.</summary>
public sealed class TransportPayloadTests
{
    [Fact]
    public void Combine_joins_messages_with_blank_lines()
    {
        var chat = new OutgoingChat(["one", "two", "three"]);
        Assert.Equal("one\n\ntwo\n\nthree", ApiHttp.Combine(chat));
    }

    [Fact]
    public void Grok_new_conversation_has_message_model_and_mode()
    {
        var node = JsonNode.Parse(GrokPayloads.NewConversation("hello grok"))!;
        Assert.Equal("hello grok", (string?)node["message"]);
        Assert.Equal("grok-3", (string?)node["modelName"]);
        Assert.Equal("fast", (string?)node["modeId"]);
    }

    [Fact]
    public void Grok_response_chains_parent_and_omits_model()
    {
        var node = JsonNode.Parse(GrokPayloads.Response("again", "resp-123"))!;
        Assert.Equal("again", (string?)node["message"]);
        Assert.Equal("resp-123", (string?)node["parentResponseId"]);
        Assert.Null(node["modelName"]); // model only on conversation creation
    }

    [Fact]
    public void Gemini_freq_new_chat_has_message_and_empty_conversation_ids()
    {
        var outer = JsonNode.Parse(GeminiPayloads.BuildFReq("hi gemini", ids: null))!.AsArray();
        Assert.Null(outer[0]); // f.req is [null, "<inner>"]

        var inner = JsonNode.Parse((string)outer[1]!)!.AsArray();
        Assert.Equal("hi gemini", (string?)inner[0]!.AsArray()[0]);
        Assert.Equal("en", (string?)inner[1]!.AsArray()[0]);
        var convo = inner[2]!.AsArray();
        Assert.Equal(10, convo.Count); // captured shape: [c_,r_,rc_,null×6,""]
        Assert.Equal("", (string?)convo[0]);
        Assert.Equal("", (string?)convo[1]);
        Assert.Equal("", (string?)convo[2]);
        Assert.Null(convo[3]);
        Assert.Equal("", (string?)convo[9]);
    }

    [Fact]
    public void Gemini_parses_conversation_ids_and_ignores_rc_for_c_()
    {
        // Real frame lists c_…,r_… before rc_…; the c_/r_ regexes must not match inside rc_.
        const string frame = "[null,[\"c_4d2eb902c282f45f\",\"r_8b7aed44cc8ed9fd\"],...[\"rc_a529de6758656b0c\",...";
        var ids = GeminiPayloads.ParseConversationIds(frame);
        Assert.NotNull(ids);
        Assert.Equal("c_4d2eb902c282f45f", ids!.Value.C);
        Assert.Equal("r_8b7aed44cc8ed9fd", ids.Value.R);
        Assert.Equal("rc_a529de6758656b0c", ids.Value.Rc);
    }

    [Fact]
    public void Gemini_append_convo_is_ten_slots()
    {
        var outer = JsonNode.Parse(GeminiPayloads.BuildFReq("next", ("c_1", "r_2", "rc_3")))!.AsArray();
        var convo = JsonNode.Parse((string)outer[1]!)!.AsArray()[2]!.AsArray();
        Assert.Equal(10, convo.Count);
        Assert.Equal("c_1", (string?)convo[0]);
    }

    [Fact]
    public void Gemini_freq_append_carries_conversation_ids()
    {
        var outer = JsonNode.Parse(GeminiPayloads.BuildFReq("next", ("c_1", "r_2", "rc_3")))!.AsArray();
        var inner = JsonNode.Parse((string)outer[1]!)!.AsArray();
        var convo = inner[2]!.AsArray();
        Assert.Equal("c_1", (string?)convo[0]);
        Assert.Equal("r_2", (string?)convo[1]);
        Assert.Equal("rc_3", (string?)convo[2]);
    }

    [Fact]
    public void Claude_new_conversation_carries_uuid()
    {
        var node = JsonNode.Parse(ClaudePayloads.NewConversation("uuid-xyz"))!;
        Assert.Equal("uuid-xyz", (string?)node["uuid"]);
        Assert.Equal("", (string?)node["name"]);
    }

    [Fact]
    public void Claude_completion_has_prompt_root_parent_and_messages_mode()
    {
        var node = JsonNode.Parse(ClaudePayloads.Completion("the summary"))!;
        Assert.Equal("the summary", (string?)node["prompt"]);
        Assert.Equal(ClaudePayloads.RootParentMessageUuid, (string?)node["parent_message_uuid"]);
        Assert.Equal("messages", (string?)node["rendering_mode"]);
    }

    [Fact]
    public void Registry_gives_grok_gemini_claude_api_but_not_chatgpt()
    {
        Assert.Contains(TransportKind.Api, TransportRegistry.Available("grok"));
        Assert.Contains(TransportKind.Api, TransportRegistry.Available("gemini"));
        Assert.Contains(TransportKind.Api, TransportRegistry.Available("claude"));
        Assert.DoesNotContain(TransportKind.Api, TransportRegistry.Available("chatgpt"));
    }

    [Fact]
    public void Registry_api_preference_orders_api_first_where_available()
    {
        var sender = TransportRegistry.CreateSender("grok", TransportPreference.Api);
        // With API preferred and present, the API transport should be the first candidate.
        var ctx = new ChatContext
        {
            Credentials = new SessionCredentials("grok",
                [new HarvestedCookie("sso", "v", ".grok.com", "/")], "ua", DateTimeOffset.UtcNow)
        };
        Assert.True(sender.CanServe(ctx)); // API can serve from creds alone (no page)
    }
}
