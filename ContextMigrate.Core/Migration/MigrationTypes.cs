using ContextMigrate.Core.Browser;
using ContextMigrate.Core.Conversion;

namespace ContextMigrate.Core.Migration;

/// <summary>Tunable options for a migration run.</summary>
public sealed record MigrationOptions
{
    /// <summary>Read → save → convert only; skip injection.</summary>
    public bool DryRun { get; init; }

    /// <summary>How source messages are shaped before injection.</summary>
    public InjectionStrategy Strategy { get; init; } = InjectionStrategy.RolePrefixed;

    /// <summary>Extra pause after each message's response settles, to avoid rate flags.</summary>
    public TimeSpan PacingDelay { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Which self-managed browser engine to drive.</summary>
    public BrowserEngine Engine { get; init; } = BrowserEngine.Chromium;

    /// <summary>Per-session/user profile identity; null → <c>default</c>.</summary>
    public string? ProfileName { get; init; }

    /// <summary>Explicit persistent profile directory; null = nested per-engine/profile layout.</summary>
    public string? ProfileDirectory { get; init; }

    /// <summary>How the conversation is delivered to the destination.</summary>
    public MigrationMode Mode { get; init; } = MigrationMode.BlockTransplant;

    /// <summary>Framing message sent first; null → <see cref="MigrationRoutine.DefaultPreamble"/>.
    /// Blank/whitespace skips the preamble. Supports {source}/{destination} placeholders.</summary>
    public string? Preamble { get; init; }

    /// <summary>Prompt left UNSENT in the destination's input box; null →
    /// <see cref="MigrationRoutine.DefaultTrailingPrompt"/>. Blank/whitespace skips it.</summary>
    public string? TrailingPrompt { get; init; }

    /// <summary>If set, taps the destination page's outbound send-RPC traffic during injection and
    /// writes it to <c>network.jsonl</c> in this directory (see
    /// <see cref="Capture.NetworkCapture"/>). Null = off (no behavioral change).</summary>
    public string? NetworkCaptureDirectory { get; init; }
}

/// <summary>How a migration delivers the source conversation to the destination.</summary>
public enum MigrationMode
{
    /// <summary>Send a framing preamble, then the whole conversation as one context block, then
    /// leave a trailing prompt unsent for the user to send. Clean context transplant.</summary>
    BlockTransplant,
    /// <summary>Inject each message as its own turn, waiting for a response after each.</summary>
    PerTurnReplay
}

/// <summary>Progress event raised during a migration.</summary>
public sealed record MigrationProgress(string Status, int Current, int Total);

/// <summary>Outcome of a migration run.</summary>
public sealed record MigrationResult(
    bool Success,
    int MessagesRead,
    int MessagesInjected,
    string SavedPath,
    string Message);
