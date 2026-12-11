using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using ContextMigrate.Core.Models;

namespace ContextMigrate.Core.Export;

/// <summary>Result of converting exported chats into one target format.</summary>
public sealed record ConvertResult(string Format, int Count, string OutputDirectory);

/// <summary>
/// Converts already-exported chats from a <see cref="ChatExportWriter"/> folder into formats other apps can load,
/// writing only under <c>&lt;exportFolder&gt;/_converted/&lt;format&gt;/</c> (never into another app's data directory).
/// </summary>
public static class ChatConverters
{
    public const string FolderName = "_converted";

    public static readonly IReadOnlyList<string> Formats = ["lmstudio", "chatgpt", "claudecode"];

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly JsonSerializerOptions IndentedOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly JsonSerializerOptions CompactOptions = new()
    {
        WriteIndented = false,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>
    /// Converts exported chats into <paramref name="format"/> (<c>lmstudio</c>, <c>chatgpt</c>, <c>claudecode</c>, or <c>all</c>).
    /// </summary>
    public static IReadOnlyList<ConvertResult> Convert(
        string format, ChatExportWriter writer, Action<string>? log = null, string? claudeCodeCwd = null)
    {
        var key = format.Trim().ToLowerInvariant();
        if (key == "all")
        {
            var chats = LoadChats(writer);
            return
            [
                WriteLmStudio(chats, writer.Root, log),
                WriteChatGpt(chats, writer.Root, log),
                WriteClaudeCode(chats, writer.Root, log, claudeCodeCwd)
            ];
        }

        return key switch
        {
            "lmstudio" => [WriteLmStudio(LoadChats(writer), writer.Root, log)],
            "chatgpt" => [WriteChatGpt(LoadChats(writer), writer.Root, log)],
            "claudecode" => [WriteClaudeCode(LoadChats(writer), writer.Root, log, claudeCodeCwd)],
            _ => throw new ArgumentException($"Unknown convert format '{format}'. Supported: all, {string.Join(", ", Formats)}.")
        };
    }

    public static ConvertResult ConvertLmStudio(ChatExportWriter writer, Action<string>? log = null) =>
        WriteLmStudio(LoadChats(writer), writer.Root, log);

    public static ConvertResult ConvertChatGpt(ChatExportWriter writer, Action<string>? log = null) =>
        WriteChatGpt(LoadChats(writer), writer.Root, log);

    public static ConvertResult ConvertClaudeCode(ChatExportWriter writer, Action<string>? log = null, string? cwd = null) =>
        WriteClaudeCode(LoadChats(writer), writer.Root, log, cwd);

    private static List<ExportedChat> LoadChats(ChatExportWriter writer)
    {
        var chats = new List<ExportedChat>();
        foreach (var entry in writer.AllEntries())
        {
            var chat = writer.TryRead(entry.Provider, entry.Id);
            if (chat is null || chat.Messages.Count == 0) continue;
            chats.Add(chat);
        }
        chats.Sort((a, b) =>
        {
            var cmp = (b.UpdatedAt ?? b.CreatedAt ?? b.ExportedAt).CompareTo(a.UpdatedAt ?? a.CreatedAt ?? a.ExportedAt);
            if (cmp != 0) return cmp;
            cmp = StringComparer.OrdinalIgnoreCase.Compare(a.Provider, b.Provider);
            return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a.Id, b.Id);
        });
        return chats;
    }

    private static ConvertResult WriteLmStudio(IReadOnlyList<ExportedChat> chats, string exportRoot, Action<string>? log)
    {
        var outDir = Path.Combine(exportRoot, FolderName, "lmstudio");
        Directory.CreateDirectory(outDir);

        var usedTimes = new HashSet<long>();
        foreach (var chat in chats)
        {
            var baseTime = ResolveBaseTime(chat);
            var updatedTime = ResolveUpdatedTime(chat, baseTime);
            var createdMs = baseTime.ToUnixTimeMilliseconds();
            while (!usedTimes.Add(createdMs)) createdMs++;

            var updatedMs = updatedTime.ToUnixTimeMilliseconds();
            var userLastMs = LastRoleTimestampMs(chat, Role.User, baseTime) ?? updatedMs;
            var assistantLastMs = LastRoleTimestampMs(chat, Role.Assistant, baseTime) ?? updatedMs;

            var messages = new JsonArray();
            for (var i = 0; i < chat.Messages.Count; i++)
            {
                var msg = chat.Messages[i];
                if (msg.Role == Role.User)
                {
                    messages.Add(new JsonObject
                    {
                        ["versions"] = new JsonArray
                        {
                            new JsonObject
                            {
                                ["type"] = "singleStep",
                                ["role"] = "user",
                                ["content"] = new JsonArray
                                {
                                    new JsonObject
                                    {
                                        ["type"] = "text",
                                        ["text"] = msg.Content
                                    }
                                }
                            }
                        },
                        ["currentlySelected"] = 0
                    });
                }
                else
                {
                    var msgMs = ResolveMessageTime(msg, baseTime, i).ToUnixTimeMilliseconds();
                    var frac = DeterministicFraction($"lmstudio:step:{chat.Provider}:{chat.Id}:{i}");
                    var stepId = $"{msgMs.ToString(CultureInfo.InvariantCulture)}-{frac.ToString("0.000000", CultureInfo.InvariantCulture)}";
                    var senderName = TryGetModel(chat, msg) ?? chat.Provider;

                    messages.Add(new JsonObject
                    {
                        ["versions"] = new JsonArray
                        {
                            new JsonObject
                            {
                                ["type"] = "multiStep",
                                ["role"] = "assistant",
                                ["senderInfo"] = new JsonObject
                                {
                                    ["senderName"] = senderName
                                },
                                ["steps"] = new JsonArray
                                {
                                    new JsonObject
                                    {
                                        ["type"] = "contentBlock",
                                        ["stepIdentifier"] = stepId,
                                        ["content"] = new JsonArray
                                        {
                                            new JsonObject
                                            {
                                                ["type"] = "text",
                                                ["text"] = msg.Content
                                            }
                                        },
                                        ["defaultShouldIncludeInContext"] = true,
                                        ["shouldIncludeInContext"] = true
                                    }
                                }
                            }
                        },
                        ["currentlySelected"] = 0
                    });
                }
            }

            var doc = new JsonObject
            {
                ["name"] = string.IsNullOrWhiteSpace(chat.Title) ? "Untitled" : chat.Title,
                ["pinned"] = false,
                ["createdAt"] = createdMs,
                ["preset"] = "",
                ["tokenCount"] = 0,
                ["userLastMessagedAt"] = userLastMs,
                ["assistantLastMessagedAt"] = assistantLastMs,
                ["systemPrompt"] = "",
                ["messages"] = messages,
                ["usePerChatPredictionConfig"] = true,
                ["perChatPredictionConfig"] = new JsonObject { ["fields"] = new JsonArray() },
                ["clientInput"] = "",
                ["clientInputFiles"] = new JsonArray(),
                ["userFilesSizeBytes"] = 0,
                ["notes"] = new JsonArray(),
                ["plugins"] = new JsonArray(),
                ["pluginConfigs"] = new JsonObject(),
                ["disabledPluginTools"] = new JsonArray(),
                ["looseFiles"] = new JsonArray()
            };

            var file = Path.Combine(outDir, $"{createdMs.ToString(CultureInfo.InvariantCulture)}.conversation.json");
            File.WriteAllText(file, doc.ToJsonString(IndentedOptions), Utf8NoBom);
        }

        log?.Invoke($"[convert:lmstudio] wrote {chats.Count} chat(s) to {outDir}");
        return new ConvertResult("lmstudio", chats.Count, outDir);
    }

    private static ConvertResult WriteChatGpt(IReadOnlyList<ExportedChat> chats, string exportRoot, Action<string>? log)
    {
        var outDir = Path.Combine(exportRoot, FolderName, "chatgpt");
        Directory.CreateDirectory(outDir);

        var conversations = new JsonArray();
        foreach (var chat in chats)
        {
            var baseTime = ResolveBaseTime(chat);
            var updatedTime = ResolveUpdatedTime(chat, baseTime);
            var convId = DeterministicUuid($"chatgpt:conv:{chat.Provider}:{chat.Id}");
            var rootId = DeterministicUuid($"chatgpt:root:{chat.Provider}:{chat.Id}");

            var msgIds = new string[chat.Messages.Count];
            for (var i = 0; i < chat.Messages.Count; i++)
                msgIds[i] = DeterministicUuid($"chatgpt:msg:{chat.Provider}:{chat.Id}:{i}");

            // Insertion order matters for Open WebUI's `for (const id in mapping)` loop:
            // root (message: null) first, then messages 0..N-1 in chronological order using UUID keys.
            var mapping = new JsonObject
            {
                [rootId] = new JsonObject
                {
                    ["id"] = rootId,
                    ["message"] = null,
                    ["parent"] = null,
                    ["children"] = new JsonArray(msgIds[0])
                }
            };

            for (var i = 0; i < chat.Messages.Count; i++)
            {
                var msg = chat.Messages[i];
                var id = msgIds[i];
                var parentId = i == 0 ? rootId : msgIds[i - 1];
                var children = new JsonArray();
                if (i + 1 < chat.Messages.Count) children.Add(msgIds[i + 1]);

                var metadata = new JsonObject();
                if (TryGetModel(chat, msg) is { } model) metadata["model_slug"] = model;

                var messageObj = new JsonObject
                {
                    ["id"] = id,
                    ["author"] = new JsonObject
                    {
                        ["role"] = msg.Role == Role.User ? "user" : "assistant",
                        ["name"] = null,
                        ["metadata"] = new JsonObject()
                    },
                    ["create_time"] = ToUnixSeconds(ResolveMessageTime(msg, baseTime, i)),
                    ["update_time"] = null,
                    ["content"] = new JsonObject
                    {
                        ["content_type"] = "text",
                        ["parts"] = new JsonArray(msg.Content)
                    },
                    ["status"] = "finished_successfully",
                    ["end_turn"] = true,
                    ["weight"] = 1.0,
                    ["metadata"] = metadata,
                    ["recipient"] = "all"
                };

                mapping[id] = new JsonObject
                {
                    ["id"] = id,
                    ["message"] = messageObj,
                    ["parent"] = parentId,
                    ["children"] = children
                };
            }

            conversations.Add(new JsonObject
            {
                ["title"] = chat.Title,
                ["create_time"] = ToUnixSeconds(baseTime),
                ["update_time"] = ToUnixSeconds(updatedTime),
                ["mapping"] = mapping,
                ["current_node"] = msgIds[^1],
                ["conversation_id"] = convId,
                ["id"] = convId
            });
        }

        var path = Path.Combine(outDir, "conversations.json");
        File.WriteAllText(path, conversations.ToJsonString(IndentedOptions), Utf8NoBom);
        log?.Invoke($"[convert:chatgpt] wrote {chats.Count} chat(s) to {outDir}");
        return new ConvertResult("chatgpt", chats.Count, outDir);
    }

    private static ConvertResult WriteClaudeCode(
        IReadOnlyList<ExportedChat> chats, string exportRoot, Action<string>? log, string? cwd)
    {
        var outDir = Path.Combine(exportRoot, FolderName, "claudecode");
        Directory.CreateDirectory(outDir);

        var resolvedCwd = string.IsNullOrWhiteSpace(cwd)
            ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            : cwd;

        // Codex imports only the most recently modified sessions, so file times must run in chat order (chats are newest first).
        var now = DateTime.UtcNow;
        var rank = 0;
        foreach (var chat in chats)
        {
            var baseTime = ResolveBaseTime(chat);
            var sid = DeterministicUuid($"claudecode:session:{chat.Provider}:{chat.Id}");
            var file = Path.Combine(outDir, $"{sid}.jsonl");

            using var sw = new StreamWriter(file, append: false, Utf8NoBom) { NewLine = "\n" };
            if (!string.IsNullOrWhiteSpace(chat.Title))
            {
                var titleLine = new JsonObject
                {
                    ["type"] = "custom-title",
                    ["customTitle"] = chat.Title,
                    ["sessionId"] = sid
                };
                sw.WriteLine(titleLine.ToJsonString(CompactOptions));
            }

            string? prevUuid = null;
            for (var i = 0; i < chat.Messages.Count; i++)
            {
                var msg = chat.Messages[i];
                var uuid = DeterministicUuid($"claudecode:msg:{chat.Provider}:{chat.Id}:{i}");
                var ts = ResolveMessageTime(msg, baseTime, i)
                    .ToUniversalTime()
                    .ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

                JsonObject messageObj;
                string type;
                if (msg.Role == Role.User)
                {
                    type = "user";
                    messageObj = new JsonObject
                    {
                        ["role"] = "user",
                        ["content"] = msg.Content
                    };
                }
                else
                {
                    type = "assistant";
                    var msgId = "msg_" + DeterministicHex($"claudecode:msgid:{chat.Provider}:{chat.Id}:{i}", 24);
                    messageObj = new JsonObject
                    {
                        ["id"] = msgId,
                        ["type"] = "message",
                        ["role"] = "assistant",
                        ["model"] = TryGetModel(chat, msg) ?? "unknown",
                        ["content"] = new JsonArray
                        {
                            new JsonObject
                            {
                                ["type"] = "text",
                                ["text"] = msg.Content
                            }
                        },
                        ["stop_reason"] = "end_turn",
                        ["stop_sequence"] = null,
                        ["usage"] = new JsonObject
                        {
                            ["input_tokens"] = 0,
                            ["output_tokens"] = 0
                        }
                    };
                }

                var entry = new JsonObject
                {
                    ["parentUuid"] = prevUuid,
                    ["isSidechain"] = false,
                    ["type"] = type,
                    ["message"] = messageObj,
                    ["uuid"] = uuid,
                    ["timestamp"] = ts,
                    ["userType"] = "external",
                    ["cwd"] = resolvedCwd,
                    ["sessionId"] = sid,
                    ["version"] = "2.1.0",
                    ["gitBranch"] = ""
                };

                sw.WriteLine(entry.ToJsonString(CompactOptions));
                prevUuid = uuid;
            }
            sw.Dispose();
            File.SetLastWriteTimeUtc(file, now.AddSeconds(-rank++));
        }

        log?.Invoke($"[convert:claudecode] wrote {chats.Count} chat(s) to {outDir}");
        return new ConvertResult("claudecode", chats.Count, outDir);
    }

    private static DateTimeOffset ResolveBaseTime(ExportedChat chat) =>
        chat.CreatedAt
        ?? chat.Messages.FirstOrDefault(m => m.Timestamp.HasValue)?.Timestamp
        ?? chat.UpdatedAt
        ?? chat.ExportedAt;

    private static DateTimeOffset ResolveUpdatedTime(ExportedChat chat, DateTimeOffset baseTime) =>
        chat.UpdatedAt
        ?? chat.Messages.LastOrDefault(m => m.Timestamp.HasValue)?.Timestamp
        ?? baseTime;

    private static DateTimeOffset ResolveMessageTime(Message msg, DateTimeOffset baseTime, int index) =>
        msg.Timestamp ?? baseTime.AddSeconds(index);

    private static long? LastRoleTimestampMs(ExportedChat chat, Role role, DateTimeOffset baseTime)
    {
        for (var i = chat.Messages.Count - 1; i >= 0; i--)
        {
            if (chat.Messages[i].Role == role)
                return ResolveMessageTime(chat.Messages[i], baseTime, i).ToUnixTimeMilliseconds();
        }
        return null;
    }

    private static double ToUnixSeconds(DateTimeOffset dt) => dt.ToUnixTimeMilliseconds() / 1000.0;

    private static string? TryGetModel(ExportedChat chat, Message? msg)
    {
        if (msg?.Metadata is { } meta)
        {
            if (meta.TryGetValue("model_slug", out var ms) && !string.IsNullOrWhiteSpace(ms)) return ms;
            if (meta.TryGetValue("model", out var m) && !string.IsNullOrWhiteSpace(m)) return m;
        }
        if (msg?.Raw is { ValueKind: JsonValueKind.Object } raw)
        {
            if (TryNestedString(raw, "metadata", "model_slug") is { } r1) return r1;
            if (TryNestedString(raw, "metadata", "default_model_slug") is { } r2) return r2;
            if (TryString(raw, "model") is { } r3) return r3;
            if (TryString(raw, "model_slug") is { } r4) return r4;
            if (TryString(raw, "modelName") is { } r5) return r5;
        }
        if (chat.Listing is { ValueKind: JsonValueKind.Object } listing)
        {
            if (TryString(listing, "default_model_slug") is { } l1) return l1;
            if (TryString(listing, "model") is { } l2) return l2;
        }
        return null;
    }

    private static string? TryString(JsonElement obj, string prop) =>
        obj.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String
        && !string.IsNullOrWhiteSpace(v.GetString()) ? v.GetString() : null;

    private static string? TryNestedString(JsonElement obj, string parent, string child) =>
        obj.TryGetProperty(parent, out var p) && p.ValueKind == JsonValueKind.Object ? TryString(p, child) : null;

    /// <summary>Deterministic RFC 4122 UUID (version 5 bit-layout from SHA-256) so re-runs overwrite in place.</summary>
    internal static string DeterministicUuid(string key)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(Encoding.UTF8.GetBytes(key), hash);
        Span<byte> bytes = stackalloc byte[16];
        hash[..16].CopyTo(bytes);
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x50); // version 5
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80); // RFC 4122 variant
        return new Guid(bytes, bigEndian: true).ToString("D");
    }

    private static string DeterministicHex(string key, int length)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        return System.Convert.ToHexStringLower(hash)[..length];
    }

    private static double DeterministicFraction(string key)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(Encoding.UTF8.GetBytes(key), hash);
        var val = BitConverter.ToUInt32(hash) % 1_000_000;
        return val / 1_000_000.0;
    }
}
