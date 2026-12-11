using System.Text.Json;
using System.Text.Json.Nodes;
using ContextMigrate.Core.Export;
using ContextMigrate.Core.Models;
using Microsoft.Playwright;
using Xunit;

namespace ContextMigrate.Tests;

public sealed class IncrementalListAndAssetsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ctxmig-list-" + Guid.NewGuid().ToString("N"));

    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static ChatSummary Chat(int n, int minutes) => new("c" + n, "Chat " + n, T0.AddMinutes(n), T0.AddMinutes(minutes));

    /// <summary>A sidebar of chats newest first, served 3 per page, stopping like the real exporters do.</summary>
    private sealed class PagedExporter : IChatExporter
    {
        public List<ChatSummary> Sidebar = [];
        public int Pages;
        public string Provider => "paged";
        public string UrlMatch => "paged.test";
        public string HomeUrl => "https://paged.test";
        public Action<string>? Log { get; set; }
        public Task<bool> IsAuthenticatedAsync(IPage page) => Task.FromResult(true);
        public Task<Session> ReadAsync(IPage page, ChatSummary chat, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<ChatSummary>> ListAsync(IPage page, bool includeArchived, CancellationToken ct = default,
            Func<ChatSummary, bool>? isCached = null)
        {
            var ordered = Sidebar.OrderByDescending(c => c.UpdatedAt).ToList();
            var got = new List<ChatSummary>();
            for (var offset = 0; offset < ordered.Count; offset += 3)
            {
                Pages++;
                var pageItems = ordered.Skip(offset).Take(3).ToList();
                got.AddRange(pageItems);
                if (ListPaging.ReachedCached(pageItems, isCached)) break;
            }
            return Task.FromResult<IReadOnlyList<ChatSummary>>(got);
        }
    }

    [Fact]
    public async Task Second_listing_only_pages_until_it_reaches_saved_chats()
    {
        var exp = new PagedExporter { Sidebar = Enumerable.Range(1, 30).Select(i => Chat(i, i)).ToList() };

        var first = await ChatListCache.ListAsync(null!, exp, _dir, false, false, _ => { });
        Assert.Equal(30, first.Count);
        Assert.Equal(10, exp.Pages);

        // Two new chats and one older chat with a new message: all three rise to the top.
        exp.Sidebar.Add(Chat(31, 100));
        exp.Sidebar.Add(Chat(32, 101));
        exp.Sidebar[4] = Chat(5, 99);
        exp.Pages = 0;

        var second = await ChatListCache.ListAsync(null!, exp, _dir, false, false, _ => { });
        Assert.Equal(2, exp.Pages);                        // not 11
        Assert.Equal(32, second.Count);
        Assert.Equal(["c32", "c31", "c5"], second.Take(3).Select(c => c.Id));
        Assert.Equal(T0.AddMinutes(99), second.Single(c => c.Id == "c5").UpdatedAt);

        exp.Pages = 0;
        var full = await ChatListCache.ListAsync(null!, exp, _dir, false, full: true, _ => { });
        Assert.Equal(11, exp.Pages);
        Assert.Equal(32, full.Count);
    }

    [Fact]
    public void ReachedCached_needs_a_descending_cached_tail()
    {
        var page = new[] { Chat(9, 500), Chat(3, 30), Chat(2, 20), Chat(1, 10) };   // a pinned chat on top is fine
        Assert.True(ListPaging.ReachedCached(page, c => c.Id != "c9"));
        Assert.False(ListPaging.ReachedCached(page, c => c.Id != "c1"));                // last one is new
        Assert.False(ListPaging.ReachedCached(page, null));
        Assert.False(ListPaging.ReachedCached([Chat(1, 10), Chat(2, 20), Chat(3, 30)], _ => true));   // unordered page
    }

    [Fact]
    public void Writer_does_not_adopt_saved_lists_or_asset_files_as_chats()
    {
        new ChatListCache(_dir, "chatgpt").Save([Chat(1, 1)], false);
        Directory.CreateDirectory(Path.Combine(_dir, "chatgpt", "c1_files"));
        File.WriteAllText(Path.Combine(_dir, "chatgpt", "c1_files", "000-abc-data.json"), "{\"provider\":\"x\",\"id\":\"y\"}");

        var writer = new ChatExportWriter(_dir);
        Assert.Empty(writer.Entries("chatgpt"));
        Assert.Empty(writer.Entries("x"));
    }

    [Fact]
    public void Chats_written_without_an_asset_manifest_need_assets()
    {
        var writer = new ChatExportWriter(_dir);
        writer.WriteChat(new ExportedChat("p", "old", "t", null, T0, T0, [new Message(Role.User, "hi", 0)], null));
        writer.WriteChat(new ExportedChat("p", "new", "t", null, T0, T0, [new Message(Role.User, "hi", 0)], null, []));
        writer.Finish();

        var reopened = new ChatExportWriter(_dir);
        Assert.True(reopened.NeedsAssets("p", "old"));
        Assert.False(reopened.NeedsAssets("p", "new"));
    }

    private static Message Msg(int i, Role role, string rawJson, string text = "x") =>
        new(role, text, i, Raw: JsonSerializer.Deserialize<JsonElement>(rawJson));

    [Fact]
    public void ChatGpt_image_generation_message_is_kept_and_its_image_found()
    {
        var json = """
        {"current_node":"b","mapping":{
          "a":{"id":"a","parent":null,"message":{"id":"a","author":{"role":"user"},"content":{"content_type":"text","parts":["draw a cat"]}}},
          "b":{"id":"b","parent":"a","message":{"id":"b","author":{"role":"tool"},"content":{"content_type":"multimodal_text",
               "parts":[{"content_type":"image_asset_pointer","asset_pointer":"sediment://file_abc123"}]}}}}}
        """;
        var messages = ChatGptExporter.ParseMessages(json);
        Assert.Equal(2, messages.Count);
        Assert.Equal(Role.Assistant, messages[1].Role);
        Assert.Equal("[generated image]", messages[1].Content);

        var refs = ChatAssets.Find("chatgpt", messages);
        var r = Assert.Single(refs);
        Assert.Equal("sediment://file_abc123", r.Source);
        Assert.Equal("generated-image", r.Kind);
    }

    [Fact]
    public void ChatGpt_attachments_and_sandbox_links_are_found()
    {
        var m = Msg(0, Role.Assistant, """{"id":"msg1","author":{"role":"assistant"},"metadata":{"attachments":[{"id":"file-XYZ","name":"data.csv","mime_type":"text/csv"}]}}""",
            "Here it is: [download](sandbox:/mnt/data/report.xlsx)");
        var refs = ChatAssets.Find("chatgpt", [m]);
        Assert.Contains(refs, r => r.Source == "file-service://file-XYZ" && r.Name == "data.csv");
        Assert.Contains(refs, r => r.Source == "sandbox:/mnt/data/report.xlsx" && r.Extra == "msg1");
    }

    [Fact]
    public void Grok_generated_images_and_uploaded_assets_are_found()
    {
        var m = Msg(1, Role.Assistant, """
            {"responseId":"r","sender":"ASSISTANT","message":"",
             "generatedImageUrls":["users/00000000-0000-4000-8000-000000000001/generated/img1/image.jpg"],
             "fileAttachments":["00000000-0000-4000-8000-000000000002"]}
            """);
        var refs = ChatAssets.Find("grok", [m]);
        Assert.Contains(refs, r => r.Kind == "generated-image"
            && r.Source == "https://assets.grok.com/users/00000000-0000-4000-8000-000000000001/generated/img1/image.jpg");
        Assert.Contains(refs, r => r.Source == "grok-asset:00000000-0000-4000-8000-000000000002");
        Assert.NotNull(ChatAssets.Placeholder("grok", JsonNode.Parse(m.Raw!.Value.GetRawText()), Role.Assistant));
    }

    [Fact]
    public void Claude_files_and_created_outputs_are_found()
    {
        var m = Msg(0, Role.Assistant, """
            {"uuid":"u","files_v2":[{"file_kind":"image","file_uuid":"f1","file_name":"cat.png",
               "preview_asset":{"url":"/api/org1/files/f1/preview"}}],
             "content":[{"type":"text","text":"Saved to /mnt/user-data/outputs/report.docx."}]}
            """);
        var refs = ChatAssets.Find("claude", [m]);
        Assert.Contains(refs, r => r.Source == "/api/org1/files/f1/preview" && r.Name == "cat.png" && r.Kind == "image");
        Assert.Contains(refs, r => r.Source == "claude-output:/mnt/user-data/outputs/report.docx" && r.Name == "report.docx");
    }

    [Fact]
    public void Gemini_images_found_and_avatars_ignored()
    {
        var m = Msg(0, Role.Assistant, """
            [["x",["https://lh3.googleusercontent.com/gg/AAbbCC=s1024"]],"https://lh3.googleusercontent.com/a/ACg8oc-avatar",
             "https://contribution.usercontent.google.com/download?c=Cgx&filename=a.png"]
            """);
        var refs = ChatAssets.Find("gemini", [m]).Select(r => r.Source).ToList();
        Assert.Contains("https://lh3.googleusercontent.com/gg/AAbbCC=s1024", refs);
        Assert.Contains("https://contribution.usercontent.google.com/download?c=Cgx&filename=a.png", refs);
        Assert.DoesNotContain(refs, s => s.Contains("/a/ACg8oc"));
    }

    [Fact]
    public void DeepSeek_files_and_AiStudio_inline_media_are_found()
    {
        var ds = Msg(0, Role.User, """{"fragments":[{"type":"FILE","files":[{"id":"file-1","file_name":"log.txt"}]}]}""");
        Assert.Contains(ChatAssets.Find("deepseek", [ds]), r => r.Source == "deepseek-file:file-1" && r.Name == "log.txt");

        var b64 = Convert.ToBase64String(Enumerable.Range(0, 400).Select(i => (byte)i).ToArray());
        var ai = Msg(0, Role.User, $$"""[[null,["image/png","{{b64}}"]],"text"]""");
        var r = Assert.Single(ChatAssets.Find("aistudio", [ai]));
        Assert.Equal("image/png", r.MimeType);
        Assert.Equal(b64, r.Extra);
    }

    [Fact]
    public async Task Generated_code_is_written_to_the_artifacts_folder()
    {
        var reply = new Message(Role.Assistant, "Here:\n\n```csharp\nvar x = 1;\n```\n\n1. step\n   ```bat\n   @echo off\n   ```", 1);
        var chat = new ExportedChat("paged", "c1", "t", null, null, T0, [new Message(Role.User, "```js\nmine\n```", 0), reply], null);

        var saved = await ChatAssets.AttachAsync(null!, new PagedExporter(), chat, _dir, null);   // no download, so no page

        Assert.Equal(2, saved.Assets!.Count);
        Assert.All(saved.Assets, a => Assert.StartsWith("paged/artifacts/c1/001-", a.File));
        Assert.Equal("var x = 1;\n", File.ReadAllText(Path.Combine(_dir, saved.Assets[0].File!)));
        Assert.EndsWith(".bat", saved.Assets[1].File);
        Assert.Equal("@echo off\n", File.ReadAllText(Path.Combine(_dir, saved.Assets[1].File!)));
    }

    [Fact]
    public void Claude_artifacts_and_ChatGPT_canvas_keep_their_last_version()
    {
        var claude = GeneratedArtifacts.Find("claude",
        [
            Msg(0, Role.Assistant, """{"content":[{"type":"tool_use","name":"artifacts","input":{"command":"create","id":"a","type":"text/markdown","title":"Plan","content":"one two"}}]}"""),
            Msg(1, Role.Assistant, """{"content":[{"type":"tool_use","name":"artifacts","input":{"command":"update","id":"a","old_str":"two","new_str":"three"}}]}"""),
        ]);
        var doc = Assert.Single(claude);
        Assert.Equal(("Plan.md", "one three", 1), (doc.Name, doc.Content, doc.MessageIndex));

        var canvas = GeneratedArtifacts.Find("chatgpt",
        [
            Msg(0, Role.Assistant, """{"recipient":"canmore.create_textdoc","content":{"content_type":"code","text":"{\"name\":\"app\",\"type\":\"code/python\",\"content\":\"print(1)\"}"}}"""),
            Msg(1, Role.Assistant, """{"recipient":"canmore.update_textdoc","content":{"content_type":"code","text":"{\"updates\":[{\"pattern\":\".*\",\"replacement\":\"print(2)\"}]}"}}"""),
        ]);
        var file = Assert.Single(canvas);
        Assert.Equal(("app.py", "print(2)"), (file.Name, file.Content));
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { /* best effort */ } }
}
