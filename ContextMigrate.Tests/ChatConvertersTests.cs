using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ContextMigrate.Core.Export;
using ContextMigrate.Core.Models;
using Xunit;

namespace ContextMigrate.Tests;

public sealed class ChatConvertersTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ctxmig-convert-" + Guid.NewGuid().ToString("N"));

    private static ExportedChat SampleChat(
        string provider,
        string id,
        string title,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt,
        IReadOnlyList<Message> messages,
        string? listingModel = null)
    {
        JsonElement? listing = listingModel is not null
            ? JsonDocument.Parse($$"""{"model":"{{listingModel}}"}""").RootElement.Clone()
            : null;
        return new ExportedChat(provider, id, title, createdAt, updatedAt, DateTimeOffset.UtcNow, messages, listing);
    }

    [Fact]
    public void LmStudio_writes_exact_shape_dedupes_timestamps_and_skips_empty_chats()
    {
        var w = new ChatExportWriter(_dir);
        var t0 = new DateTimeOffset(2026, 3, 10, 12, 0, 0, TimeSpan.Zero);
        var rawWithModel = JsonDocument.Parse("""{"metadata":{"model_slug":"gpt-4o"}}""").RootElement.Clone();

        w.WriteChat(SampleChat("chatgpt", "c1", "First chat", t0, t0.AddMinutes(5),
        [
            new Message(Role.User, "First **markdown** `a < b && c > d`", 0, t0.AddSeconds(10)),
            new Message(Role.User, "Second consecutive user msg", 1, t0.AddSeconds(20)),
            new Message(Role.Assistant, "Reply with\n```csharp\nvar x = 1;\n```", 2, t0.AddSeconds(30), Raw: rawWithModel)
        ]));
        // Exact same createdAt as c1 to test filename uniqueness
        w.WriteChat(SampleChat("claude", "c2", "Second chat", t0, t0.AddMinutes(1),
        [
            new Message(Role.User, "Hello", 0, t0),
            new Message(Role.Assistant, "Hi", 1, t0.AddSeconds(5))
        ]));
        // Empty chat must be skipped
        w.WriteChat(SampleChat("grok", "empty", "Empty", t0, t0, []));
        w.Finish();

        var logs = new List<string>();
        var res = ChatConverters.ConvertLmStudio(w, logs.Add);

        Assert.Equal("lmstudio", res.Format);
        Assert.Equal(2, res.Count);
        Assert.Equal(Path.Combine(_dir, "_converted", "lmstudio"), res.OutputDirectory);
        Assert.Single(logs);

        var files = Directory.GetFiles(res.OutputDirectory, "*.conversation.json").OrderBy(f => f).ToArray();
        Assert.Equal(2, files.Length);
        Assert.NotEqual(Path.GetFileName(files[0]), Path.GetFileName(files[1]));

        var docs = files.Select(f => JsonNode.Parse(File.ReadAllText(f))!.AsObject()).ToList();
        var first = docs.Single(d => d["name"]!.GetValue<string>() == "First chat");
        Assert.False(first["pinned"]!.GetValue<bool>());
        Assert.Equal("", first["preset"]!.GetValue<string>());
        Assert.Equal(0, first["tokenCount"]!.GetValue<int>());
        Assert.Equal("", first["systemPrompt"]!.GetValue<string>());
        Assert.True(first["usePerChatPredictionConfig"]!.GetValue<bool>());
        Assert.Empty(first["perChatPredictionConfig"]!["fields"]!.AsArray());
        Assert.Equal("", first["clientInput"]!.GetValue<string>());
        Assert.Empty(first["clientInputFiles"]!.AsArray());
        Assert.Equal(0, first["userFilesSizeBytes"]!.GetValue<int>());
        Assert.Empty(first["notes"]!.AsArray());
        Assert.Empty(first["plugins"]!.AsArray());
        Assert.Empty(first["pluginConfigs"]!.AsObject());
        Assert.Empty(first["disabledPluginTools"]!.AsArray());
        Assert.Empty(first["looseFiles"]!.AsArray());
        Assert.Equal(t0.AddSeconds(20).ToUnixTimeMilliseconds(), first["userLastMessagedAt"]!.GetValue<long>());
        Assert.Equal(t0.AddSeconds(30).ToUnixTimeMilliseconds(), first["assistantLastMessagedAt"]!.GetValue<long>());

        var msgs = first["messages"]!.AsArray();
        Assert.Equal(3, msgs.Count);
        // User singleStep
        var u0 = msgs[0]!["versions"]![0]!;
        Assert.Equal("singleStep", u0["type"]!.GetValue<string>());
        Assert.Equal("user", u0["role"]!.GetValue<string>());
        Assert.Equal("First **markdown** `a < b && c > d`", u0["content"]![0]!["text"]!.GetValue<string>());
        Assert.Equal(0, msgs[0]!["currentlySelected"]!.GetValue<int>());
        // Assistant multiStep with model senderName and stepIdentifier
        var a2 = msgs[2]!["versions"]![0]!;
        Assert.Equal("multiStep", a2["type"]!.GetValue<string>());
        Assert.Equal("assistant", a2["role"]!.GetValue<string>());
        Assert.Equal("gpt-4o", a2["senderInfo"]!["senderName"]!.GetValue<string>());
        var step = a2["steps"]![0]!;
        Assert.Equal("contentBlock", step["type"]!.GetValue<string>());
        Assert.Matches(@"^\d{13}-0\.\d{6}$", step["stepIdentifier"]!.GetValue<string>());
        Assert.Equal("Reply with\n```csharp\nvar x = 1;\n```", step["content"]![0]!["text"]!.GetValue<string>());
        Assert.True(step["defaultShouldIncludeInContext"]!.GetValue<bool>());
        Assert.True(step["shouldIncludeInContext"]!.GetValue<bool>());

        // Fallback to provider when model is unknown
        var second = docs.Single(d => d["name"]!.GetValue<string>() == "Second chat");
        Assert.Equal("claude", second["messages"]![1]!["versions"]![0]!["senderInfo"]!["senderName"]!.GetValue<string>());
    }

    [Fact]
    public async Task ChatGpt_writes_librechat_and_openwebui_compatible_json_and_roundtrips_through_importer()
    {
        var w = new ChatExportWriter(_dir);
        var t0 = new DateTimeOffset(2026, 4, 15, 10, 30, 0, 500, TimeSpan.Zero);
        var t1 = t0.AddMinutes(2);

        w.WriteChat(SampleChat("claude", "chat-alpha", "Architecture Notes", t0, t1,
        [
            new Message(Role.User, "How does `mapping` work?", 0, t0.AddSeconds(1)),
            new Message(Role.Assistant, "It is a tree:\n- root has `message: null`\n- linear chain follows.", 1, t0.AddSeconds(5)),
            new Message(Role.User, "Thanks!", 2, t1)
        ], listingModel: "claude-sonnet-4"));
        w.WriteChat(SampleChat("gemini", "chat-beta", "No Model Chat", t0.AddHours(1), t0.AddHours(1),
        [
            new Message(Role.User, "Ping", 0),
            new Message(Role.Assistant, "Pong", 1)
        ]));
        w.WriteChat(SampleChat("grok", "empty", "Skip Me", t0, t0, []));
        w.Finish();

        var logs = new List<string>();
        var res = ChatConverters.ConvertChatGpt(w, logs.Add);

        Assert.Equal("chatgpt", res.Format);
        Assert.Equal(2, res.Count);
        Assert.Single(logs);

        var file = Path.Combine(res.OutputDirectory, "conversations.json");
        Assert.True(File.Exists(file));

        var arr = JsonNode.Parse(File.ReadAllText(file))!.AsArray();
        Assert.Equal(2, arr.Count);

        var alpha = arr.Single(c => c!["title"]!.GetValue<string>() == "Architecture Notes")!.AsObject();
        Assert.Equal(t0.ToUnixTimeMilliseconds() / 1000.0, alpha["create_time"]!.GetValue<double>());
        Assert.Equal(t1.ToUnixTimeMilliseconds() / 1000.0, alpha["update_time"]!.GetValue<double>());
        Assert.Equal(alpha["id"]!.GetValue<string>(), alpha["conversation_id"]!.GetValue<string>());

        var mapping = alpha["mapping"]!.AsObject();
        var entries = mapping.ToList();
        Assert.Equal(4, entries.Count); // root + 3 messages

        // Root node MUST be first for Open WebUI's `for (const id in mapping)` iteration
        var rootNode = entries[0].Value!.AsObject();
        Assert.Equal(entries[0].Key, rootNode["id"]!.GetValue<string>());
        Assert.True(rootNode.ContainsKey("message"));
        Assert.Null(rootNode["message"]);
        Assert.True(rootNode.ContainsKey("parent"));
        Assert.Null(rootNode["parent"]);
        Assert.Equal([entries[1].Key], rootNode["children"]!.AsArray().Select(x => x!.GetValue<string>()));

        // Linear chain + exact message fields
        for (var i = 1; i < entries.Count; i++)
        {
            var node = entries[i].Value!.AsObject();
            Assert.Equal(entries[i].Key, node["id"]!.GetValue<string>());
            Assert.Equal(entries[i - 1].Key, node["parent"]!.GetValue<string>());
            var expectedKids = i + 1 < entries.Count ? new[] { entries[i + 1].Key } : Array.Empty<string>();
            Assert.Equal(expectedKids, node["children"]!.AsArray().Select(x => x!.GetValue<string>()));

            var msg = node["message"]!.AsObject();
            Assert.Equal(entries[i].Key, msg["id"]!.GetValue<string>());
            Assert.True(msg["author"]!.AsObject().ContainsKey("name"));
            Assert.Null(msg["author"]!["name"]);
            Assert.True(msg.ContainsKey("update_time"));
            Assert.Null(msg["update_time"]);
            Assert.Equal("text", msg["content"]!["content_type"]!.GetValue<string>());
            Assert.Equal("finished_successfully", msg["status"]!.GetValue<string>());
            Assert.True(msg["end_turn"]!.GetValue<bool>());
            Assert.Equal(1.0, msg["weight"]!.GetValue<double>());
            Assert.Equal("all", msg["recipient"]!.GetValue<string>());
            Assert.Equal("claude-sonnet-4", msg["metadata"]!["model_slug"]!.GetValue<string>());
        }
        Assert.Equal(entries[^1].Key, alpha["current_node"]!.GetValue<string>());

        // When model is unknown, metadata must not include model_slug
        var beta = arr.Single(c => c!["title"]!.GetValue<string>() == "No Model Chat")!.AsObject();
        var betaFirstMsg = beta["mapping"]!.AsObject().Skip(1).First().Value!["message"]!.AsObject();
        Assert.False(betaFirstMsg["metadata"]!.AsObject().ContainsKey("model_slug"));

        // Round-trip through ContextMigrate's own OfficialExportImporter
        var roundTripDir = Path.Combine(_dir, "roundtrip");
        var importResult = await OfficialExportImporter.ImportAsync("chatgpt", file, new ChatExportWriter(roundTripDir), force: false, _ => { });
        Assert.Equal(new ExportResult(2, 2, 0, 0), importResult);

        var rtWriter = new ChatExportWriter(roundTripDir);
        var rtAlpha = rtWriter.TryRead("chatgpt", alpha["conversation_id"]!.GetValue<string>());
        Assert.NotNull(rtAlpha);
        Assert.Equal("Architecture Notes", rtAlpha!.Title);
        Assert.Equal(t0, rtAlpha.CreatedAt);
        Assert.Equal(t1, rtAlpha.UpdatedAt);
        Assert.Equal([Role.User, Role.Assistant, Role.User], rtAlpha.Messages.Select(m => m.Role));
        Assert.Equal(
            ["How does `mapping` work?", "It is a tree:\n- root has `message: null`\n- linear chain follows.", "Thanks!"],
            rtAlpha.Messages.Select(m => m.Content));
    }

    [Fact]
    public void ClaudeCode_writes_deterministic_jsonl_compatible_with_codex_and_claude_resume()
    {
        var w = new ChatExportWriter(_dir);
        var t0 = new DateTimeOffset(2026, 5, 1, 8, 0, 0, TimeSpan.Zero);
        w.WriteChat(SampleChat("deepseek", "ds-42", "Debug memory leak", t0, t0.AddMinutes(3),
        [
            new Message(Role.User, "Why is RAM climbing?", 0, t0),
            new Message(Role.Assistant, "Check your event handlers.", 1, t0.AddSeconds(15))
        ], listingModel: "deepseek-reasoner"));
        w.WriteChat(SampleChat("grok", "g-99", "", t0, t0,
        [
            new Message(Role.User, "No title chat", 0),
            new Message(Role.Assistant, "Answer", 1)
        ]));
        w.WriteChat(SampleChat("claude", "empty", "Ignored", t0, t0, []));
        w.Finish();

        var fakeCwd = Path.Combine(_dir, "fake-home");
        Directory.CreateDirectory(fakeCwd);

        var logs = new List<string>();
        var res1 = ChatConverters.ConvertClaudeCode(w, logs.Add, cwd: fakeCwd);
        Assert.Equal("claudecode", res1.Format);
        Assert.Equal(2, res1.Count);
        Assert.Single(logs);

        var files1 = Directory.GetFiles(res1.OutputDirectory, "*.jsonl").OrderBy(f => f).ToArray();
        Assert.Equal(2, files1.Length);

        // No UTF-8 BOM
        var rawBytes = File.ReadAllBytes(files1[0]);
        Assert.False(rawBytes.Length >= 3 && rawBytes[0] == 0xEF && rawBytes[1] == 0xBB && rawBytes[2] == 0xBF);

        var expectedSid = ChatConverters.DeterministicUuid("claudecode:session:deepseek:ds-42");
        var dsFile = Path.Combine(res1.OutputDirectory, expectedSid + ".jsonl");
        Assert.True(File.Exists(dsFile));

        var lines = File.ReadAllLines(dsFile);
        Assert.Equal(3, lines.Length);

        var titleRec = JsonNode.Parse(lines[0])!.AsObject();
        Assert.Equal("custom-title", titleRec["type"]!.GetValue<string>());
        Assert.Equal("Debug memory leak", titleRec["customTitle"]!.GetValue<string>());
        Assert.Equal(expectedSid, titleRec["sessionId"]!.GetValue<string>());

        var uRec = JsonNode.Parse(lines[1])!.AsObject();
        Assert.True(uRec.ContainsKey("parentUuid"));
        Assert.Null(uRec["parentUuid"]);
        Assert.False(uRec["isSidechain"]!.GetValue<bool>());
        Assert.Equal("user", uRec["type"]!.GetValue<string>());
        Assert.Equal("user", uRec["message"]!["role"]!.GetValue<string>());
        Assert.Equal("Why is RAM climbing?", uRec["message"]!["content"]!.GetValue<string>());
        Assert.Equal("external", uRec["userType"]!.GetValue<string>());
        Assert.Equal(fakeCwd, uRec["cwd"]!.GetValue<string>());
        Assert.Equal(expectedSid, uRec["sessionId"]!.GetValue<string>());
        Assert.Equal("2.1.0", uRec["version"]!.GetValue<string>());
        Assert.Equal("", uRec["gitBranch"]!.GetValue<string>());
        Assert.EndsWith("Z", uRec["timestamp"]!.GetValue<string>());
        Assert.True(DateTimeOffset.TryParse(uRec["timestamp"]!.GetValue<string>(), out _));

        var aRec = JsonNode.Parse(lines[2])!.AsObject();
        Assert.Equal(uRec["uuid"]!.GetValue<string>(), aRec["parentUuid"]!.GetValue<string>());
        Assert.Equal("assistant", aRec["type"]!.GetValue<string>());
        var aMsg = aRec["message"]!.AsObject();
        Assert.StartsWith("msg_", aMsg["id"]!.GetValue<string>());
        Assert.Equal("message", aMsg["type"]!.GetValue<string>());
        Assert.Equal("assistant", aMsg["role"]!.GetValue<string>());
        Assert.Equal("deepseek-reasoner", aMsg["model"]!.GetValue<string>());
        Assert.Equal("text", aMsg["content"]![0]!["type"]!.GetValue<string>());
        Assert.Equal("Check your event handlers.", aMsg["content"]![0]!["text"]!.GetValue<string>());
        Assert.Equal("end_turn", aMsg["stop_reason"]!.GetValue<string>());
        Assert.True(aMsg.ContainsKey("stop_sequence"));
        Assert.Null(aMsg["stop_sequence"]);
        Assert.Equal(0, aMsg["usage"]!["input_tokens"]!.GetValue<int>());
        Assert.Equal(0, aMsg["usage"]!["output_tokens"]!.GetValue<int>());

        // Blank title omits custom-title line and unknown model falls back to "unknown"
        var gSid = ChatConverters.DeterministicUuid("claudecode:session:grok:g-99");
        var gLines = File.ReadAllLines(Path.Combine(res1.OutputDirectory, gSid + ".jsonl"));
        Assert.Equal(2, gLines.Length);
        var gAsst = JsonNode.Parse(gLines[1])!.AsObject();
        Assert.Equal("unknown", gAsst["message"]!["model"]!.GetValue<string>());
        Assert.EndsWith("Z", gAsst["timestamp"]!.GetValue<string>());

        // Re-running overwrites deterministically with byte-identical output and no duplicates
        var snapshot = File.ReadAllBytes(dsFile);
        var res2 = ChatConverters.ConvertClaudeCode(w, cwd: fakeCwd);
        Assert.Equal(2, res2.Count);
        Assert.Equal(2, Directory.GetFiles(res2.OutputDirectory, "*.jsonl").Length);
        Assert.Equal(snapshot, File.ReadAllBytes(dsFile));
    }

    [Fact]
    public void ClaudeCode_file_times_follow_chat_order_so_codex_picks_the_newest()
    {
        var w = new ChatExportWriter(_dir);
        var t0 = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        w.WriteChat(SampleChat("claude", "old", "Old", t0, t0, [new Message(Role.User, "a", 0)]));
        w.WriteChat(SampleChat("claude", "new", "New", t0, t0.AddDays(5), [new Message(Role.User, "b", 0)]));
        w.Finish();

        var dir = ChatConverters.Convert("claudecode", w)[0].OutputDirectory;

        var newestFirst = new DirectoryInfo(dir).GetFiles("*.jsonl").OrderByDescending(f => f.LastWriteTimeUtc).ToList();
        Assert.Contains("\"New\"", File.ReadAllText(newestFirst[0].FullName));
        Assert.Contains("\"Old\"", File.ReadAllText(newestFirst[1].FullName));
    }

    [Fact]
    public void Convert_all_runs_all_three_formats_and_does_not_pollute_export_index()
    {
        var w = new ChatExportWriter(_dir);
        var t0 = new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);
        w.WriteChat(SampleChat("claude", "x1", "Hello", t0, t0,
        [
            new Message(Role.User, "hi", 0, t0),
            new Message(Role.Assistant, "hey", 1, t0.AddSeconds(1))
        ]));
        w.Finish();

        var logs = new List<string>();
        var fakeCwd = Path.Combine(_dir, "home");
        Directory.CreateDirectory(fakeCwd);
        var results = ChatConverters.Convert("all", w, logs.Add, claudeCodeCwd: fakeCwd);

        Assert.Equal(["lmstudio", "chatgpt", "claudecode"], results.Select(r => r.Format));
        Assert.All(results, r => Assert.Equal(1, r.Count));
        Assert.Equal(3, logs.Count);

        // Re-opening ChatExportWriter must ignore _converted/
        var reopened = new ChatExportWriter(_dir);
        Assert.Single(reopened.AllEntries());

        Assert.Throws<ArgumentException>(() => ChatConverters.Convert("nope", w));
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }
}
