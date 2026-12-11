using System.Text.Json.Nodes;
using ContextMigrate.Core.Adapters;
using ContextMigrate.Core.Export;
using ContextMigrate.Core.Models;
using ContextMigrate.Core.Transports;
using ContextMigrate.Core.Transports.Api;
using Xunit;

namespace ContextMigrate.Tests;

/// <summary>Parsers for the DeepSeek and AI Studio exporters, on fixtures shaped like HARs/*.har responses.</summary>
public sealed class DeepSeekAiStudioTests
{
    [Fact]
    public void DeepSeek_unwrap_rejects_nonzero_codes()
    {
        Assert.Throws<TransportException>(() => DeepSeekApi.Unwrap("""{"code":40003,"msg":"Authorization Failed","data":null}"""));
        Assert.Throws<TransportException>(() => DeepSeekApi.Unwrap("""{"code":0,"msg":"","data":{"biz_code":1,"biz_msg":"bad","biz_data":null}}"""));
        Assert.NotNull(DeepSeekApi.Unwrap("""{"code":0,"msg":"","data":{"biz_code":0,"biz_msg":"","biz_data":{}}}"""));
    }

    [Fact]
    public void DeepSeek_list_page_parses_sessions_and_has_more()
    {
        var biz = DeepSeekApi.Unwrap("""
            {"code":0,"msg":"","data":{"biz_code":0,"biz_msg":"","biz_data":{"chat_sessions":[
              {"id":"a7f09cd5-cb7f-4468-8199-08f2c35fded9","title":"First","title_type":"SYSTEM","model_type":"default","pinned":false,"updated_at":1772678319.424},
              {"id":"d9255206-9aec-4450-83b3-ca03d38d6447","title":"Second","pinned":false,"updated_at":1771118681.208}],"has_more":true}}}
            """);
        var (sessions, hasMore) = DeepSeekApi.ParsePage(biz);
        Assert.True(hasMore);
        Assert.Equal(2, sessions.Count);
        var item = DeepSeekExporter.ParseItem(sessions[0])!;
        Assert.Equal("a7f09cd5-cb7f-4468-8199-08f2c35fded9", item.Id);
        Assert.Equal("First", item.Title);
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1772678319424), item.UpdatedAt);
    }

    [Fact]
    public void DeepSeek_history_follows_current_branch_and_keeps_only_prose()
    {
        // Message 2 was regenerated as 3; the current branch is 1 → 3 → 4 → 5.
        var biz = JsonNode.Parse("""
            {"chat_session":{"id":"s","current_message_id":5},
             "chat_messages":[
              {"message_id":1,"parent_id":null,"role":"USER","inserted_at":1771096409.57,"fragments":[
                {"id":1,"type":"FILE","files":[{"file_name":"duck_log.txt"}]},{"id":2,"type":"REQUEST","content":"This is where i'm at."}]},
              {"message_id":2,"parent_id":1,"role":"ASSISTANT","fragments":[{"type":"RESPONSE","content":"old answer"}]},
              {"message_id":3,"parent_id":1,"role":"ASSISTANT","fragments":[
                {"type":"THINK","content":"pondering"},{"type":"RESPONSE","content":"new answer"}]},
              {"message_id":4,"parent_id":3,"role":"USER","fragments":[{"type":"REQUEST","content":"thanks"}]},
              {"message_id":5,"parent_id":4,"role":"ASSISTANT","fragments":[{"type":"RESPONSE","content":"welcome"}]}]}
            """)!;
        var msgs = DeepSeekApi.ParseHistory(biz);
        Assert.Equal(["user", "assistant", "user", "assistant"], msgs.Select(m => m.Role == Role.User ? "user" : "assistant"));
        Assert.Equal("[attached file: duck_log.txt]\n\nThis is where i'm at.", msgs[0].Content);
        Assert.Equal("new answer", msgs[1].Content);
        Assert.DoesNotContain(msgs, m => m.Content.Contains("pondering") || m.Content.Contains("old answer"));
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1771096409570), msgs[0].Timestamp);
        Assert.NotNull(msgs[1].Raw);
    }

    [Fact]
    public void AiStudio_list_parses_items_and_next_token()
    {
        const string page1 = """
            [[["prompts/12kkuP0NG-m8_0uC2WuMcYhtyDo5YD1y4",null,null,null,["PowerShell Script",null,["Owner",1,"u"],null,[["1794945905",750000000],["Owner",1,"u"]],[1,1,1],null,null,null,null,[],[["promptType","CHUNKED_PROMPT"]]],null,null,null,null,null,null,null,null,[]]],"~!!~nextToken"]
            """;
        var (items, next) = AiStudioApi.ParseList(page1);
        Assert.Equal("~!!~nextToken", next);
        var (id, title, updated, _) = Assert.Single(items);
        Assert.Equal("12kkuP0NG-m8_0uC2WuMcYhtyDo5YD1y4", id);
        Assert.Equal("PowerShell Script", title);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1794945905), updated);

        var (_, last) = AiStudioApi.ParseList("""[[["prompts/x",null,null,null,["T"]]]]""");
        Assert.Null(last);
    }

    [Fact]
    public void AiStudio_prompt_drops_thoughts_and_merges_a_split_reply()
    {
        static string Chunk(string text, string role, bool thought = false)
        {
            var c = new JsonArray();
            for (var i = 0; i < 37; i++) c.Add(null);
            c[0] = text; c[8] = role; c[18] = 10;
            if (thought) c[19] = 1;
            c[32] = new JsonArray("1794944741", 280000000);
            return c.ToJsonString();
        }
        var chunks = string.Join(",", Chunk("Write a script", "user"), Chunk("Here it is", "model"),
            Chunk("It still fails", "user"), Chunk("**Thinking** about it", "model", thought: true), Chunk("Try this instead", "model"));
        var json = $$"""[["prompts/abc",null,null,[1,null,"models/gemini-x"],["Title"],null,null,null,null,null,null,null,[],[[{{chunks}}],[]]]]""";

        var msgs = AiStudioApi.ParsePrompt(json);
        Assert.Equal(4, msgs.Count);
        Assert.Equal(Role.User, msgs[0].Role);
        Assert.Equal("Here it is", msgs[1].Content);
        Assert.Equal("Try this instead", msgs[3].Content);          // thought chunk dropped, same turn
        Assert.Equal(2, msgs[3].Raw!.Value.GetArrayLength());        // …but both chunks kept in Raw
        Assert.Equal("models/gemini-x", msgs[1].Metadata!["model"]);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1794944741), msgs[0].Timestamp);
    }

    [Theory]
    [InlineData("deepseek", "https://chat.deepseek.com/a/chat/s/1cc4d0a4-e1d3-4463-9dd8-8d0d73e2fa56", "1cc4d0a4-e1d3-4463-9dd8-8d0d73e2fa56")]
    [InlineData("deepseek", "https://chat.deepseek.com/", null)]
    [InlineData("aistudio", "https://aistudio.google.com/prompts/12kkuP0NG-m8_0uC2WuMcYhtyDo5YD1y4", "12kkuP0NG-m8_0uC2WuMcYhtyDo5YD1y4")]
    [InlineData("aistudio", "https://aistudio.google.com/u/1/prompts/12kkuP0NG-m8_0uC2WuMcYhtyDo5YD1y4?x=1", "12kkuP0NG-m8_0uC2WuMcYhtyDo5YD1y4")]
    [InlineData("aistudio", "https://aistudio.google.com/prompts/new_chat", null)]
    public void Conversation_id_is_extracted_from_the_url(string platform, string url, string? expected)
        => Assert.Equal(expected, PlatformRegistry.Create(platform).ExtractConversationId(url));

    [Fact]
    public void New_providers_are_registered()
    {
        Assert.Contains("deepseek", PlatformRegistry.Names);
        Assert.Contains("aistudio", PlatformRegistry.Names);
        Assert.NotNull(ChatExporters.Find("deepseek"));
        Assert.NotNull(ChatExporters.Find("aistudio"));
    }
}
