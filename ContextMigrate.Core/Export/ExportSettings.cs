using System.Text.Json;

namespace ContextMigrate.Core.Export;

/// <summary>How hard the exporter may lean on one provider: pause between chat reads, a cap on reads per
/// export run, and a mandatory cool-down before that provider is exported again (0 = no cap / no cool-down).</summary>
public sealed record ProviderPace(int PauseMs, int MaxChatsPerRun, int CooldownMinutes);

/// <summary>
/// Per-provider pacing plus the bookkeeping that enforces it across runs and app restarts (when each provider
/// was last read from). Stored as JSON next to the app's other per-user data; contains no credentials.
/// </summary>
public sealed class ExportSettings
{
    /// <summary>The floor for the pause between reads — the UI cannot go faster than this.</summary>
    public const int MinPauseMs = 2000;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public string? OutputDirectory { get; set; }
    public Dictionary<string, ProviderPace> Pace { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, DateTimeOffset> LastRun { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [System.Text.Json.Serialization.JsonIgnore]
    public string? FilePath { get; private set; }

    public static string DefaultPath => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ContextMigrate", "export-settings.json");

    /// <summary>Conservative starting points: ChatGPT starts answering HTTP 429 after a couple of hundred reads, so it
    /// gets a slower pace, a per-run cap and a cool-down; the others are unlimited at the standard pace.</summary>
    public static ProviderPace Defaults(string provider) =>
        provider.Equals("chatgpt", StringComparison.OrdinalIgnoreCase) ? new(12000, 100, 60) : new(4000, 0, 0);

    public static ExportSettings Load(string? path = null)
    {
        path ??= DefaultPath;
        ExportSettings? loaded = null;
        try { if (File.Exists(path)) loaded = JsonSerializer.Deserialize<ExportSettings>(File.ReadAllText(path), Json); }
        catch (Exception ex) when (ex is JsonException or IOException) { /* unreadable → defaults */ }
        loaded ??= new ExportSettings();
        loaded.Pace = new Dictionary<string, ProviderPace>(loaded.Pace ?? new(), StringComparer.OrdinalIgnoreCase);
        loaded.LastRun = new Dictionary<string, DateTimeOffset>(loaded.LastRun ?? new(), StringComparer.OrdinalIgnoreCase);
        loaded.FilePath = path;
        return loaded;
    }

    public void Save()
    {
        if (FilePath is null) return;
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
        }
        catch (IOException) { /* settings are a convenience; never fail an export over them */ }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>The effective pace for a provider, with the pause clamped to <see cref="MinPauseMs"/>.</summary>
    public ProviderPace PaceFor(string provider)
    {
        var p = Pace.TryGetValue(provider, out var set) ? set : Defaults(provider);
        return p with
        {
            PauseMs = Math.Max(MinPauseMs, p.PauseMs),
            MaxChatsPerRun = Math.Max(0, p.MaxChatsPerRun),
            CooldownMinutes = Math.Max(0, p.CooldownMinutes)
        };
    }

    /// <summary>How long until this provider may be read from again (zero when it may be now).</summary>
    public TimeSpan CooldownRemaining(string provider, DateTimeOffset now)
    {
        var cool = TimeSpan.FromMinutes(PaceFor(provider).CooldownMinutes);
        if (cool <= TimeSpan.Zero || !LastRun.TryGetValue(provider, out var last)) return TimeSpan.Zero;
        var left = last + cool - now;
        return left > TimeSpan.Zero ? left : TimeSpan.Zero;
    }

    /// <summary>Records that a run which read from this provider just ended (starts its cool-down).</summary>
    public void MarkRun(string provider, DateTimeOffset when)
    {
        LastRun[provider] = when;
        Save();
    }

    /// <summary>Human text for a remaining cool-down, e.g. "47 min" or "1 h 12 min".</summary>
    public static string Describe(TimeSpan span) =>
        span.TotalMinutes < 1 ? "under a minute"
        : span.TotalHours < 1 ? $"{(int)Math.Ceiling(span.TotalMinutes)} min"
        : $"{(int)span.TotalHours} h {span.Minutes:D2} min";
}
