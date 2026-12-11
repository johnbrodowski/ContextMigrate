using System.Text.Json;
using System.Text.Json.Serialization;
using ContextMigrate.Core.Models;

namespace ContextMigrate.Core.Persistence;

/// <summary>
/// Persists canonical <see cref="Session"/> objects as indented JSON in a local
/// temp folder. The temp folder is the canonical artifact: read → save happens
/// before convert → inject, so a migration can be inspected or resumed from disk.
/// </summary>
public sealed class SessionStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    /// <summary>Directory sessions are written to and read from.</summary>
    public string RootDirectory { get; }

    public SessionStore(string? rootDirectory = null)
    {
        RootDirectory = rootDirectory
            ?? Path.Combine(AppContext.BaseDirectory, "sessions");
        Directory.CreateDirectory(RootDirectory);
    }

    /// <summary>Saves a session and returns the full path written.</summary>
    public string Save(Session session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var fileName = $"{session.CreatedAt:yyyyMMdd-HHmmss}-{Sanitize(session.SourcePlatform)}.json";
        var path = Path.Combine(RootDirectory, fileName);
        File.WriteAllText(path, JsonSerializer.Serialize(session, JsonOptions));
        return path;
    }

    /// <summary>Loads a session from a JSON file path.</summary>
    public Session Load(string path)
    {
        var json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<Session>(json, JsonOptions)
            ?? throw new InvalidDataException($"Could not deserialize a session from '{path}'.");
    }

    /// <summary>Lists saved session file paths, newest first.</summary>
    public IReadOnlyList<string> List()
        => Directory.Exists(RootDirectory)
            ? Directory.GetFiles(RootDirectory, "*.json")
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .ToArray()
            : [];

    private static string Sanitize(string value)
    {
        var chars = value.Where(c => !Path.GetInvalidFileNameChars().Contains(c)).ToArray();
        var cleaned = new string(chars).Trim();
        return string.IsNullOrEmpty(cleaned) ? "session" : cleaned;
    }
}
