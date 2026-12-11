using System.Text;
using System.Text.Json;
using Microsoft.Playwright;

namespace ContextMigrate.Core.Capture;

/// <summary>
/// Taps a live page's outbound requests and appends the send-RPC traffic (method, URL, headers,
/// and raw POST body) to a <c>network.jsonl</c> file — one JSON object per line.
/// <para>
/// This answers the empirical question the UI can't: when the destination's own front-end submits a
/// turn, does its request body carry <b>only the new user turn</b>, or the <b>whole conversation
/// array</b> (and are assistant-role entries representable in it)? ContextMigrate only ever types
/// into the input box; this records what the page then sends on the wire so the request shape can be
/// inspected directly rather than assumed.
/// </para>
/// Attach before injecting, dispose after. Off unless a caller opts in
/// (<see cref="ContextMigrate.Core.Migration.MigrationOptions.NetworkCaptureDirectory"/>).
/// </summary>
public sealed class NetworkCapture : IDisposable
{
    /// <summary>URL substrings identifying provider send/generate RPCs. Gemini uses
    /// <c>batchexecute</c> / <c>StreamGenerate</c>; the others cover OpenAI/Anthropic/DDG-style
    /// chat endpoints so the same tap works against any destination.</summary>
    private static readonly string[] DefaultUrlMarkers =
    {
        "batchexecute", "StreamGenerate", "GenerateContent", "assistant.lamda",
        "/conversation", "/chat/completions", "/backend-api", "/messages", "/duckchat",
    };

    /// <summary>JSONL must be BOM-free so each line parses as plain UTF-8 JSON.</summary>
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly IPage _page;
    private readonly string _filePath;
    private readonly string[] _markers;
    private readonly object _writeLock = new();
    private readonly EventHandler<IRequest> _handler;
    private int _recorded;

    /// <summary>Number of requests written so far.</summary>
    public int Recorded => Volatile.Read(ref _recorded);

    /// <summary>Full path of the JSONL file being written.</summary>
    public string FilePath => _filePath;

    public NetworkCapture(IPage page, string outputDirectory, IEnumerable<string>? urlMarkers = null)
    {
        _page = page ?? throw new ArgumentNullException(nameof(page));
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDirectory);
        Directory.CreateDirectory(outputDirectory);

        _filePath = Path.Combine(outputDirectory, "network.jsonl");
        _markers = (urlMarkers ?? DefaultUrlMarkers).ToArray();

        _handler = OnRequest;
        _page.Request += _handler;
    }

    private void OnRequest(object? sender, IRequest request)
    {
        if (!Matches(request.Url))
            return;

        // PostData is null for GETs and can throw if the body isn't UTF-8; never let the tap break
        // the page it's observing.
        string? body = null;
        try { body = request.PostData; } catch { /* binary/unavailable body */ }

        var record = new
        {
            at = DateTimeOffset.Now,
            method = request.Method,
            url = request.Url,
            resourceType = request.ResourceType,
            headers = SafeHeaders(request),
            postData = body,
        };

        var line = JsonSerializer.Serialize(record);
        lock (_writeLock)
            File.AppendAllText(_filePath, line + Environment.NewLine, Utf8NoBom);

        Interlocked.Increment(ref _recorded);
    }

    private bool Matches(string url) =>
        _markers.Any(m => url.Contains(m, StringComparison.OrdinalIgnoreCase));

    private static IReadOnlyDictionary<string, string> SafeHeaders(IRequest request)
    {
        try { return request.Headers; }
        catch { return new Dictionary<string, string>(); }
    }

    public void Dispose()
    {
        // Detaching from an already-closed page must never throw out of teardown.
        try { _page.Request -= _handler; }
        catch { /* page/context already gone */ }
    }
}
