using System.Text.Json;
using System.Text.Json.Nodes;
using ContextMigrate.Core.Export;
using ContextMigrate.Core.Models;
using Xunit;

namespace ContextMigrate.Tests;

public sealed class ChatExportTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ctxmig-export-" + Guid.NewGuid().ToString("N"));

    private static ExportedChat Chat(string provider, string id, DateTimeOffset updated) => new(
        provider, id, "Title " + id, updated.AddHours(-1), updated, DateTimeOffset.UtcNow,
        [new Message(Role.User, "hi\nthere", 0), new Message(Role.Assistant, "hello", 1)], null);

    [Fact]
    public void Writer_creates_per_chat_file_index_and_jsonl()
    {
        var w = new ChatExportWriter(_dir);
        var updated = new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero);
        w.WriteChat(Chat("claude", "a/b", updated));
        w.WriteChat(Chat("grok", "c", updated));
        w.Finish();

        Assert.True(File.Exists(Path.Combine(_dir, "claude", "a_b.json")));
        var lines = File.ReadAllLines(Path.Combine(_dir, "messages.jsonl"));
        Assert.Equal(4, lines.Length);
        var first = JsonNode.Parse(lines.First(l => l.Contains("\"claude:a/b:0\"")))!;
        Assert.Equal("user", first["role"]!.GetValue<string>());
        Assert.Equal("hi\nthere", first["content"]!.GetValue<string>());
        Assert.Equal("Title a/b", first["chatTitle"]!.GetValue<string>());
        Assert.Equal(2, JsonNode.Parse(File.ReadAllText(Path.Combine(_dir, "index.json")))!.AsArray().Count);
    }

    [Fact]
    public void Writer_skips_unchanged_chats_across_runs_and_merges_index()
    {
        var updated = new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero);
        var w1 = new ChatExportWriter(_dir);
        w1.WriteChat(Chat("claude", "a", updated));
        w1.Finish();

        var w2 = new ChatExportWriter(_dir);
        Assert.True(w2.IsUpToDate("claude", new ChatSummary("a", "t", null, updated)));
        Assert.False(w2.IsUpToDate("claude", new ChatSummary("a", "t", null, updated.AddMinutes(1))));
        Assert.False(w2.IsUpToDate("grok", new ChatSummary("a", "t", null, updated)));

        w2.WriteChat(Chat("grok", "z", updated));
        w2.Finish();
        Assert.Equal(2, JsonNode.Parse(File.ReadAllText(Path.Combine(_dir, "index.json")))!.AsArray().Count);
    }

    [Fact]
    public void Writer_adopts_chat_files_left_by_an_interrupted_run()
    {
        var updated = new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero);
        var w1 = new ChatExportWriter(_dir);
        w1.WriteChat(Chat("claude", "a", updated));   // no Finish() → no index.json, like a killed run

        var w2 = new ChatExportWriter(_dir);
        Assert.True(w2.IsUpToDate("claude", new ChatSummary("a", "t", null, updated)));
    }

    [Fact]
    public void Read_pacing_varies_but_never_drops_below_half_the_configured_delay()
    {
        var rng = new Random(42);
        var delays = Enumerable.Range(0, 2000).Select(_ => ExportThrottle.NextReadDelayMs(4000, rng)).ToList();
        Assert.All(delays, d => Assert.InRange(d, 2000, 48000));
        Assert.Contains(delays, d => d < 3000);     // some stretches faster than the base delay
        Assert.Contains(delays, d => d > 6000);     // some slower, incl. the occasional longer break
        Assert.True(delays.Distinct().Count() > 1500);
    }

    private const string ChatGptShardA = """
        [{"id":"gpt-1","title":"First","create_time":1710000000.5,"update_time":1710000100,
          "mapping":{
            "root":{"id":"root","message":null,"parent":null,"children":["sys"]},
            "sys":{"id":"sys","parent":"root","children":["u1"],"message":{"author":{"role":"system"},"content":{"content_type":"text","parts":[""]}}},
            "u1":{"id":"u1","parent":"sys","children":["a1","a1b"],"message":{"author":{"role":"user"},"create_time":1710000010,"content":{"content_type":"text","parts":["question"]}}},
            "a1":{"id":"a1","parent":"u1","children":[],"message":{"author":{"role":"assistant"},"content":{"content_type":"text","parts":["old answer"]}}},
            "a1b":{"id":"a1b","parent":"u1","children":[],"message":{"author":{"role":"assistant"},"create_time":1710000020,"content":{"content_type":"text","parts":["regenerated answer"]}}}}}]
        """;

    private const string ChatGptShardB = """
        [{"conversation_id":"gpt-2","title":"Second","create_time":1710001000,"update_time":1710001100,"current_node":"a",
          "mapping":{"u":{"id":"u","parent":null,"children":["a"],"message":{"author":{"role":"user"},"content":{"parts":["hi"]}}},
                     "a":{"id":"a","parent":"u","children":[],"message":{"author":{"role":"assistant"},"content":{"parts":["hello"]}}}}}]
        """;

    [Fact]
    public async Task Import_chatgpt_zip_reads_all_shards_and_follows_last_child_without_current_node()
    {
        Directory.CreateDirectory(_dir);
        var zipPath = Path.Combine(_dir, "chatgpt-export.zip");
        using (var zip = System.IO.Compression.ZipFile.Open(zipPath, System.IO.Compression.ZipArchiveMode.Create))
        {
            foreach (var (name, body) in new[] { ("conversations-000.json", ChatGptShardA), ("conversations-001.json", ChatGptShardB), ("user.json", "{}") })
                using (var w = new StreamWriter(zip.CreateEntry(name).Open())) w.Write(body);
        }

        var outDir = Path.Combine(_dir, "out");
        var result = await OfficialExportImporter.ImportAsync("chatgpt", zipPath, new ChatExportWriter(outDir), force: false, _ => { });

        Assert.Equal(new ExportResult(2, 2, 0, 0), result);
        var first = JsonNode.Parse(File.ReadAllText(Path.Combine(outDir, "chatgpt", "gpt-1.json")))!;
        Assert.Equal("First", first["title"]!.GetValue<string>());
        Assert.Equal(["question", "regenerated answer"], first["messages"]!.AsArray().Select(m => m!["content"]!.GetValue<string>()));
        Assert.DoesNotContain("\"mapping\"", first["listing"]!.ToJsonString());
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1710000100), DateTimeOffset.Parse(first["updatedAt"]!.GetValue<string>()));
        Assert.True(File.Exists(Path.Combine(outDir, "chatgpt", "gpt-2.json")));
        Assert.Equal(4, File.ReadAllLines(Path.Combine(outDir, "messages.jsonl")).Length);
    }

    [Fact]
    public async Task Import_claude_folder_handles_text_and_content_blocks()
    {
        var src = Path.Combine(_dir, "claude-export");
        Directory.CreateDirectory(src);
        File.WriteAllText(Path.Combine(src, "conversations.json"), """
            [{"uuid":"c-1","name":"Claude chat","created_at":"2026-01-02T03:04:05.123456Z","updated_at":"2026-01-02T04:00:00Z",
              "chat_messages":[
                {"uuid":"m1","sender":"human","text":"hello","created_at":"2026-01-02T03:04:06Z"},
                {"uuid":"m2","sender":"assistant","text":"","content":[{"type":"thinking","thinking":"x"},{"type":"text","text":"hi there"}],"created_at":"2026-01-02T03:04:09Z"}]}]
            """);

        var outDir = Path.Combine(_dir, "out");
        var result = await OfficialExportImporter.ImportAsync("claude", src, new ChatExportWriter(outDir), force: false, _ => { });

        Assert.Equal(new ExportResult(1, 1, 0, 0), result);
        var chat = JsonNode.Parse(File.ReadAllText(Path.Combine(outDir, "claude", "c-1.json")))!;
        Assert.Equal(["hello", "hi there"], chat["messages"]!.AsArray().Select(m => m!["content"]!.GetValue<string>()));
        Assert.Equal(["user", "assistant"], chat["messages"]!.AsArray().Select(m => m!["role"]!.GetValue<string>()));
    }

    [Fact]
    public async Task Import_does_not_overwrite_a_browser_export_that_is_as_new_and_force_does()
    {
        var outDir = Path.Combine(_dir, "out");
        var updated = DateTimeOffset.FromUnixTimeSeconds(1710001100);
        var w1 = new ChatExportWriter(outDir);
        w1.WriteChat(new ExportedChat("chatgpt", "gpt-2", "From browser", null, updated, DateTimeOffset.UtcNow,
            [new Message(Role.User, "browser copy", 0)], null));
        w1.Finish();

        var shard = Path.Combine(_dir, "conversations.json");
        File.WriteAllText(shard, ChatGptShardB);

        var skipped = await OfficialExportImporter.ImportAsync("chatgpt", shard, new ChatExportWriter(outDir), false, _ => { });
        Assert.Equal(new ExportResult(1, 0, 1, 0), skipped);
        Assert.Contains("browser copy", File.ReadAllText(Path.Combine(outDir, "chatgpt", "gpt-2.json")));

        var forced = await OfficialExportImporter.ImportAsync("chatgpt", shard, new ChatExportWriter(outDir), true, _ => { });
        Assert.Equal(1, forced.Exported);
        Assert.Contains("hello", File.ReadAllText(Path.Combine(outDir, "chatgpt", "gpt-2.json")));
    }

    [Fact]
    public async Task Import_reports_a_clear_error_when_no_conversations_file_exists()
    {
        Directory.CreateDirectory(_dir);
        await Assert.ThrowsAsync<FileNotFoundException>(() => OfficialExportImporter.ImportAsync(
            "claude", _dir, new ChatExportWriter(Path.Combine(_dir, "out")), false, _ => { }));
        await Assert.ThrowsAsync<ArgumentException>(() => OfficialExportImporter.ImportAsync(
            "grok", _dir, new ChatExportWriter(Path.Combine(_dir, "out")), false, _ => { }));
    }

    [Fact]
    public void Claude_list_item_maps_fields_and_keeps_raw()
    {
        var item = JsonNode.Parse("""{"uuid":"u1","name":"My chat","created_at":"2026-10-19T19:10:46.215384Z","updated_at":"2026-10-19T21:55:17.740060Z","model":"m"}""");
        var s = ClaudeExporter.ParseItem(item)!;
        Assert.Equal("u1", s.Id);
        Assert.Equal("My chat", s.Title);
        Assert.Equal(new DateTimeOffset(2026, 10, 19, 21, 55, 17, TimeSpan.Zero).Date, s.UpdatedAt!.Value.UtcDateTime.Date);
        Assert.Equal("m", s.Raw!.Value.GetProperty("model").GetString());
    }

    [Fact]
    public void Grok_list_parses_and_sorts_newest_first()
    {
        const string json = """
        {"conversations":[
          {"conversationId":"old","title":"Old","createTime":"2024-05-14T16:39:08.154Z","modifyTime":"2024-05-14T16:39:08.154Z"},
          {"conversationId":"new","title":"New","createTime":"2026-10-23T15:00:05.192Z","modifyTime":"2026-10-23T15:10:11.285Z"}],
         "textSearchMatches":[]}
        """;
        var list = GrokExporter.ParseList(json);
        Assert.Equal(["new", "old"], list.Select(c => c.Id));
        Assert.Equal("New", list[0].Title);
    }

    [Fact]
    public void ChatGpt_mapping_walks_current_branch_and_skips_hidden_and_system()
    {
        const string json = """
        {"current_node":"c","mapping":{
          "r":{"id":"r","parent":null,"message":{"author":{"role":"system"},"content":{"parts":["sys"]}}},
          "a":{"id":"a","parent":"r","message":{"author":{"role":"user"},"create_time":1792771154.5,"content":{"content_type":"text","parts":["q1"]}}},
          "x":{"id":"x","parent":"a","message":{"author":{"role":"assistant"},"content":{"parts":["abandoned branch"]}}},
          "b":{"id":"b","parent":"a","message":{"author":{"role":"assistant"},"metadata":{"is_visually_hidden_from_conversation":true},"content":{"parts":["hidden"]}}},
          "c":{"id":"c","parent":"b","message":{"author":{"role":"assistant"},"content":{"parts":["a1",{"content_type":"audio_transcription","text":"spoken"}]}}}}}
        """;
        var m = ChatGptExporter.ParseMessages(json);
        Assert.Equal(["q1", "a1\nspoken"], m.Select(x => x.Content));
        Assert.Equal([Role.User, Role.Assistant], m.Select(x => x.Role));
        Assert.Equal([0, 1], m.Select(x => x.Index));
        Assert.NotNull(m[0].Timestamp);
    }

    [Fact]
    public void ChatGpt_flat_messages_shape_is_parsed()
    {
        const string json = """
        {"messages":[
          {"author":{"role":"user"},"content":{"parts":[{"content_type":"audio_transcription","text":" hi "}]}},
          {"author":{"role":"assistant"},"content":{"parts":["yo"]}}],
         "page_info":{"has_next_page":false}}
        """;
        Assert.Equal([" hi ", "yo"], ChatGptExporter.ParseMessages(json).Select(x => x.Content));
    }

    [Fact]
    public void Gemini_extracts_payload_from_chunked_response_and_parses_turns_oldest_first()
    {
        const string turns = """
        [[ [["c_1","r_2"],["c_1","r_3","rc_x"],[["second q"],2,null,1,"id"],[[["rc_a",["second a"]],["rc_b",["alt"]]],null,null,"rc_b"],[200,500000000]],
           [["c_1","r_1"],null,[["first q"],2,null,1,"id"],[[["rc_c",["first a"]]],null,null,"rc_c"],[100,0]] ],null,null,[]]
        """;
        var raw = ")]}'\n\n123\n" + JsonSerializer.Serialize(new object[] { new object[] { "wrb.fr", "hNvQHb", turns, null, null, null, "generic" } })
                  + "\n25\n[[\"di\",12],[\"af.httprm\",12]]\n";
        var payload = GeminiExporter.ExtractPayload(raw, "hNvQHb")!.Value;
        Assert.Null(GeminiExporter.ExtractPayload(raw, "MaZiqc"));

        var m = GeminiExporter.ParseMessages(payload);
        Assert.Equal(["first q", "first a", "second q", "alt"], m.Select(x => x.Content));
        Assert.Equal([Role.User, Role.Assistant, Role.User, Role.Assistant], m.Select(x => x.Role));
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(100), m[0].Timestamp);
    }

    [Fact]
    public void Gemini_list_payload_yields_items_and_next_token()
    {
        var payload = JsonDocument.Parse("""[null,"tok",[["c_a","Casual Greeting",null,null,null,[1793128576,371264000]],["c_b","B"]]]""").RootElement;
        var (items, next) = GeminiExporter.ParseList(payload);
        Assert.Equal("tok", next);
        Assert.Equal(["c_a", "c_b"], items.Select(i => i.Id));
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1793128576), items[0].UpdatedAt!.Value.AddTicks(-3712640));
        Assert.Null(items[1].UpdatedAt);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }
}
