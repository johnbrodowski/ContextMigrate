using System.Text.Json;
using System.Text.Json.Nodes;
using ContextMigrate.Core.Export;
using ContextMigrate.Core.Models;
using Xunit;

namespace ContextMigrate.Tests;

public class CopilotPerplexityTests
{
    [Fact]
    public void Copilot_reads_the_chat_list_from_the_page()
    {
        var data = """{"loaderData":{"root":{"__queryState":{"queries":[{"state":{"data":[]}},{"state":{"data":{"conversationPageHistoryList":{"syncState":"","chats":[{"conversationId":"a","chatName":"Old","updateTimeUtc":1000000000000},{"conversationId":"b","chatName":"New","updateTimeUtc":2000000000000},{"conversationId":"c","isMessageless":true}]}}}}]}}}}""";
        var html = $"<script>window.__staticRouterHydrationData = JSON.parse({JsonSerializer.Serialize(data)});</script>";

        var chats = CopilotExporter.ParseList(CopilotExporter.ParseHistory(html)!);

        Assert.Equal(["b", "a"], chats.Select(c => c.Id));
        Assert.Null(CopilotExporter.ParseHistory("<html>signed out</html>"));
    }

    [Fact]
    public void Copilot_keeps_only_the_two_speakers_in_time_order_without_location()
    {
        var ndjson = """
            {"__shell":{}}
            {"messages":[{"author":"user","text":"q","messageId":"1","createdAt":"2026-01-01T00:00:00Z","locationInfo":{"city":"x"}},{"author":"api_tool","messageType":"Context"},{"author":"bot","text":"a","messageId":"2","createdAt":"2026-01-01T00:00:01Z"}]}
            {"isLastPage":true}
            """;

        var (messages, complete) = CopilotExporter.ParseConversation(ndjson);

        Assert.True(complete);
        Assert.Equal([(Role.User, "q"), (Role.Assistant, "a")], messages.Select(m => (m.Role, m.Content)));
        Assert.False(messages[0].Raw!.Value.TryGetProperty("locationInfo", out _));
    }

    [Fact]
    public void Perplexity_turns_an_entry_into_question_and_answer_without_the_write_token()
    {
        var entry = JsonNode.Parse("""{"query_str":"q","read_write_token":"secret","blocks":[{"intended_usage":"ask_text_0_markdown","markdown_block":{"answer":"part"}},{"intended_usage":"ask_text","markdown_block":{"answer":"whole"}}]}""")!;

        var messages = PerplexityExporter.ParseEntries([entry]);

        Assert.Equal([(Role.User, "q"), (Role.Assistant, "whole")], messages.Select(m => (m.Role, m.Content)));
        Assert.False(messages[1].Raw!.Value.TryGetProperty("read_write_token", out _));
    }

    [Fact]
    public void Both_are_registered_for_export()
    {
        Assert.NotNull(ChatExporters.Find("copilot"));
        Assert.NotNull(ChatExporters.Find("perplexity"));
    }
}
