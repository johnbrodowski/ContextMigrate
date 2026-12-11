using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ContextMigrate.Core.Models;

namespace ContextMigrate.Core.Export;

/// <summary>One thing the model wrote that is worth having as its own file.</summary>
internal sealed record GeneratedArtifact(int MessageIndex, string Kind, string Name, string Content);

/// <summary>
/// Pulls generated text and code out of a chat so it can be saved as files: fenced code blocks in replies, Claude
/// artifacts and created files, ChatGPT canvas documents and code-interpreter code. Everything comes from the chat
/// already read, so no request is made. (Generated images and downloadable files are <see cref="ChatAssets"/>'s job.)
/// </summary>
internal static class GeneratedArtifacts
{
    private static readonly Regex Fence = new(@"^([ \t]*)(`{3,}|~{3,})[ \t]*([^`\r\n]*?)[ \t]*$", RegexOptions.Compiled);

    public static List<GeneratedArtifact> Find(string provider, IReadOnlyList<Message> messages)
    {
        var found = new List<GeneratedArtifact>();
        var documents = new Dictionary<string, GeneratedArtifact>(StringComparer.Ordinal);   // edited in place: keep the last version
        string? canvas = null;   // ChatGPT updates don't name the document: they change the latest one

        foreach (var m in messages)
        {
            if (m.Role != Role.Assistant) continue;
            var raw = Parse(m.Raw?.GetRawText());

            if (provider == "claude" && raw is not null) Claude(raw, m.Index, documents);

            if (provider == "chatgpt" && Str(raw?["recipient"]) is { } to && (to == "python" || to.StartsWith("canmore.", StringComparison.Ordinal)))
            {
                var body = Str(raw!["content"]?["text"]) ?? Str((raw["content"]?["parts"] as JsonArray)?.FirstOrDefault()) ?? m.Content;
                if (to == "python") found.Add(new GeneratedArtifact(m.Index, "generated-code", "interpreter.py", body));
                else Canvas(to, Parse(body), m.Index, documents, ref canvas);
                continue;
            }

            var k = 0;
            foreach (var (language, code) in CodeBlocks(m.Content))
                found.Add(new GeneratedArtifact(m.Index, "generated-code", $"code-{++k}{Extension(language)}", code));
        }

        found.AddRange(documents.Values);
        return found.OrderBy(a => a.MessageIndex).ToList();
    }

    /// <summary>Titles of the documents a Claude message creates, for a turn that has no prose of its own.</summary>
    public static List<string> ClaudeTitles(JsonNode raw)
    {
        var documents = new Dictionary<string, GeneratedArtifact>(StringComparer.Ordinal);
        Claude(raw, 0, documents);
        return documents.Values.Select(d => d.Name).ToList();
    }

    internal static IEnumerable<(string Language, string Code)> CodeBlocks(string text)
    {
        string? fence = null, language = null;
        var indent = 0;
        var body = new StringBuilder();
        foreach (var line in text.Split('\n').Select(l => l.TrimEnd('\r')))
        {
            var f = Fence.Match(line);
            if (fence is null)
            {
                if (!f.Success) continue;
                (indent, fence, language) = (f.Groups[1].Length, f.Groups[2].Value, f.Groups[3].Value.Split(' ')[0]);
                body.Clear();
            }
            // A closing fence is the same character, at least as long, with nothing after it.
            else if (f.Success && f.Groups[3].Length == 0 && f.Groups[2].Value.StartsWith(fence, StringComparison.Ordinal))
            {
                if (!string.IsNullOrWhiteSpace(body.ToString())) yield return (language!, body.ToString());
                fence = null;
            }
            else body.Append(line.AsSpan(Math.Min(indent, line.Length - line.TrimStart(' ', '\t').Length))).Append('\n');
        }
        if (fence is not null && !string.IsNullOrWhiteSpace(body.ToString())) yield return (language!, body.ToString());   // cut-off reply
    }

    // Artifacts tool: create/rewrite carry the whole text, update swaps old_str for new_str.
    // File tools: create_file carries file_text, str_replace edits it.
    private static void Claude(JsonNode raw, int index, Dictionary<string, GeneratedArtifact> documents)
    {
        foreach (var block in raw["content"] as JsonArray ?? [])
        {
            if (Str(block?["type"]) != "tool_use" || block!["input"] is not JsonObject input) continue;
            var tool = Str(block["name"]);
            var key = tool == "artifacts" ? "artifact:" + Str(input["id"]) : "file:" + Str(input["path"]);

            if (tool == "artifacts" && Str(input["content"]) is { } content)
            {
                var title = Str(input["title"]) ?? documents.GetValueOrDefault(key)?.Name ?? Str(input["id"]) ?? "artifact";
                var extension = Str(input["type"]) switch
                {
                    "text/markdown" => ".md", "text/html" => ".html", "image/svg+xml" => ".svg",
                    "application/vnd.ant.react" => ".jsx", "application/vnd.ant.mermaid" => ".mmd",
                    _ => Extension(Str(input["language"]))
                };
                if (!Path.HasExtension(title) || title.Contains(' ')) title += extension;
                documents[key] = new GeneratedArtifact(index, "generated-file", title, content);
            }
            else if (tool == "create_file" && Str(input["file_text"]) is { } fileText && Str(input["path"]) is { } path)
                documents[key] = new GeneratedArtifact(index, "generated-file", path.Split('/')[^1], fileText);
            else if (tool is "artifacts" or "str_replace" && documents.TryGetValue(key, out var doc)
                     && Str(input["old_str"]) is { Length: > 0 } old
                     && doc.Content.IndexOf(old, StringComparison.Ordinal) is var at and >= 0)
                documents[key] = doc with { MessageIndex = index, Content = doc.Content[..at] + Str(input["new_str"]) + doc.Content[(at + old.Length)..] };
        }
    }

    // canmore.create_textdoc: {name, type, content}. canmore.update_textdoc: {updates:[{pattern, multiple, replacement}]}.
    private static void Canvas(string tool, JsonNode? call, int index, Dictionary<string, GeneratedArtifact> documents, ref string? latest)
    {
        if (tool.StartsWith("canmore.create_textdoc", StringComparison.Ordinal) && Str(call?["content"]) is { } content)
        {
            var type = Str(call!["type"]) ?? "document";
            var name = Str(call["name"]) ?? "canvas";
            latest = $"canvas:{index}:{name}";
            documents[latest] = new GeneratedArtifact(index, "generated-file",
                name + (type.StartsWith("code/", StringComparison.Ordinal) ? Extension(type[5..]) : ".md"), content);
        }
        else if (tool.StartsWith("canmore.update_textdoc", StringComparison.Ordinal) && latest is not null)
            foreach (var update in call?["updates"] as JsonArray ?? [])
            {
                if (Str(update?["pattern"]) is not { } pattern || Str(update!["replacement"]) is not { } replacement) continue;
                var doc = documents[latest];
                try
                {
                    var regex = new Regex(pattern, RegexOptions.Singleline, TimeSpan.FromSeconds(2));
                    var all = update["multiple"] is JsonValue v && v.TryGetValue<bool>(out var b) && b;
                    documents[latest] = doc with { MessageIndex = index, Content = regex.Replace(doc.Content, _ => replacement, all ? -1 : 1) };
                }
                catch (Exception ex) when (ex is ArgumentException or RegexMatchTimeoutException) { /* keep the previous version */ }
            }
    }

    private static string Extension(string? language) => (language ?? "").ToLowerInvariant() switch
    {
        "csharp" or "cs" or "c#" => ".cs", "javascript" or "js" => ".js", "typescript" or "ts" => ".ts", "jsx" or "react" => ".jsx",
        "tsx" => ".tsx", "python" or "py" => ".py", "html" => ".html", "css" => ".css", "json" => ".json", "xml" => ".xml",
        "yaml" or "yml" => ".yml", "markdown" or "md" => ".md", "bash" or "sh" or "shell" => ".sh", "powershell" or "ps1" => ".ps1",
        "bat" or "batch" or "cmd" => ".bat", "sql" => ".sql", "java" => ".java", "c" => ".c", "cpp" or "c++" => ".cpp",
        "go" => ".go", "rust" or "rs" => ".rs", "php" => ".php", "ruby" or "rb" => ".rb", "kotlin" => ".kt", "swift" => ".swift",
        "svg" => ".svg", "mermaid" => ".mmd", "csv" => ".csv", "toml" => ".toml", "ini" => ".ini", "dockerfile" => ".dockerfile",
        _ => ".txt"
    };

    private static JsonNode? Parse(string? json)
    {
        if (json is null) return null;
        try { return JsonNode.Parse(json); } catch (JsonException) { return null; }
    }

    private static string? Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
}
