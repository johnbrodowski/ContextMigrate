using System.Net;
using System.Text;
using System.Text.Json;

namespace ContextMigrate
{
    /// <summary>Config the caller may apply before/at trigger time. All fields optional — null = leave as-is.</summary>
    public sealed record ControlConfig(
        string? From, string? To, string? Engine, string? Profile,
        bool? DryRun, bool? CaptureNet, bool? Replay, string? Transport,
        string? Preamble = null, string? TrailingPrompt = null);

    /// <summary>Result of a triggered command. <see cref="Data"/> is serialized into the response envelope.</summary>
    public sealed record CommandOutcome(bool Ok, string Message, object? Data = null);

    /// <summary>
    /// The surface the HTTP server drives. Implemented by <see cref="Form1"/> (see Form1.Http.cs);
    /// every method marshals to the UI thread internally, so the server may call them from any thread.
    /// </summary>
    public interface IAppControl
    {
        object GetSnapshot();
        IReadOnlyList<string> GetRecentLog(int count);
        CommandOutcome ApplyConfig(ControlConfig cfg);
        CommandOutcome Open(ControlConfig? cfg);
        CommandOutcome Migrate();
        CommandOutcome Cancel();
        CommandOutcome CaptureOpen(ControlConfig? cfg);
        CommandOutcome CaptureSave();
        CommandOutcome UpdateBrowsers();
        Task<CommandOutcome> DuckAskAsync(string body);
    }

    /// <summary>
    /// Loopback-only HTTP control surface for the GUI. Maps curl-friendly routes onto the app's
    /// existing operations (the same flows the buttons run). No business logic lives here — it parses
    /// requests, calls <see cref="IAppControl"/>, and serializes a canonical {ok, action, data, error}
    /// envelope. Binds to localhost/127.0.0.1 only, which is exempt from the Windows URL-ACL requirement
    /// (no admin needed). Disable via env CTXMIGRATE_HTTP=off; set port via CTXMIGRATE_HTTP_PORT.
    /// </summary>
    public sealed class HttpControlServer : IDisposable
    {
        private readonly IAppControl _app;
        private readonly HttpListener _listener = new();
        private readonly Action<string>? _log;
        private CancellationTokenSource? _cts;
        private Task? _loop;

        public int Port { get; }
        public bool IsListening => _listener.IsListening;

        private static readonly JsonSerializerOptions JsonOpts = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true
        };

        public HttpControlServer(IAppControl app, int port, Action<string>? log = null)
        {
            _app = app ?? throw new ArgumentNullException(nameof(app));
            Port = port;
            _log = log;
            // Both loopback forms so curl to either localhost or 127.0.0.1 resolves.
            _listener.Prefixes.Add($"http://localhost:{port}/");
            _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        }

        /// <summary>Reads the configured port (env override) or returns the default. Returns null if disabled.</summary>
        public static int? ResolvePort(int defaultPort = 8765)
        {
            var toggle = Environment.GetEnvironmentVariable("CTXMIGRATE_HTTP");
            if (string.Equals(toggle, "off", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(toggle, "false", StringComparison.OrdinalIgnoreCase) ||
                toggle == "0")
                return null;

            var raw = Environment.GetEnvironmentVariable("CTXMIGRATE_HTTP_PORT");
            return int.TryParse(raw, out var p) && p is > 0 and < 65536 ? p : defaultPort;
        }

        public void Start()
        {
            _listener.Start();
            _cts = new CancellationTokenSource();
            _loop = Task.Run(() => AcceptLoopAsync(_cts.Token));
            _log?.Invoke($"HTTP control server listening on http://localhost:{Port}/ (curl-controllable).");
        }

        private async Task AcceptLoopAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested && _listener.IsListening)
            {
                HttpListenerContext ctx;
                try { ctx = await _listener.GetContextAsync(); }
                catch (Exception) { break; } // listener stopped/disposed — exit quietly
                _ = HandleAsync(ctx); // fire-and-forget; each request is independent
            }
        }

        private async Task HandleAsync(HttpListenerContext ctx)
        {
            var req = ctx.Request;
            var path = (req.Url?.AbsolutePath ?? "/").TrimEnd('/');
            if (path.Length == 0) path = "/";
            var method = req.HttpMethod.ToUpperInvariant();

            try
            {
                // Block web pages from driving this server: browsers always add an Origin header to cross-site
                // POSTs, and DNS-rebinding requests carry a non-loopback Host. curl sends neither.
                var host = (req.UserHostName ?? "").Split(':')[0];
                if (!string.IsNullOrEmpty(req.Headers["Origin"])
                    || !(host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host == "127.0.0.1"))
                {
                    await WriteJsonAsync(ctx.Response, 403, Envelope(path, false, null, "Forbidden: browser or non-loopback request."));
                    return;
                }

                string body = "";
                if (req.HasEntityBody)
                {
                    using var reader = new StreamReader(req.InputStream, req.ContentEncoding ?? Encoding.UTF8);
                    body = await reader.ReadToEndAsync();
                }

                // Async route: send a turn to duck.ai's in-page API and return its reply (send + receive).
                if (method == "POST" && path == "/duck/ask")
                {
                    var o = await _app.DuckAskAsync(body);
                    await WriteJsonAsync(ctx.Response, o.Ok ? 200 : 400,
                        Envelope("POST /duck/ask", o.Ok, new { message = o.Message, result = o.Data }, o.Ok ? null : o.Message));
                    return;
                }

                var (status, envelope) = Route(method, path, req.QueryString, body);
                await WriteJsonAsync(ctx.Response, status, envelope);
            }
            catch (Exception ex)
            {
                try { await WriteJsonAsync(ctx.Response, 500, Envelope(path, false, null, ex.Message)); }
                catch { /* response already gone */ }
            }
        }

        private (int Status, object Envelope) Route(
            string method, string path, System.Collections.Specialized.NameValueCollection query, string body)
        {
            var action = $"{method} {path}";

            switch (method, path)
            {
                case ("GET", "/"):
                case ("GET", "/ping"):
                    return Ok(action, new { app = "ContextMigrate", state = StateOf(), endpoints = EndpointList });

                case ("GET", "/platforms"):
                    return Ok(action, new
                    {
                        platforms = Core.Adapters.PlatformRegistry.Names.ToArray(),
                        engines = Enum.GetNames<Core.Browser.BrowserEngine>()
                    });

                case ("GET", "/status"):
                    return Ok(action, _app.GetSnapshot());

                case ("GET", "/log"):
                {
                    var n = int.TryParse(query["n"], out var v) ? Math.Clamp(v, 1, 1000) : 50;
                    return Ok(action, new { lines = _app.GetRecentLog(n) });
                }

                case ("POST", "/config"):  return FromOutcome(action, _app.ApplyConfig(ParseConfig(body) ?? new ControlConfig(null, null, null, null, null, null, null, null)));
                case ("POST", "/open"):    return FromOutcome(action, _app.Open(ParseConfig(body)));
                case ("POST", "/migrate"): return FromOutcome(action, _app.Migrate());
                case ("POST", "/cancel"):  return FromOutcome(action, _app.Cancel());
                case ("POST", "/capture/open"): return FromOutcome(action, _app.CaptureOpen(ParseConfig(body)));
                case ("POST", "/capture/save"): return FromOutcome(action, _app.CaptureSave());
                case ("POST", "/browsers/update"): return FromOutcome(action, _app.UpdateBrowsers());

                default:
                    return (404, Envelope(action, false, null, $"Unknown route: {action}"));
            }
        }

        private string StateOf()
        {
            try { return _app.GetSnapshot() is { } s ? s.GetType().GetProperty("State")?.GetValue(s)?.ToString() ?? "unknown" : "unknown"; }
            catch { return "unknown"; }
        }

        private static ControlConfig? ParseConfig(string body)
        {
            if (string.IsNullOrWhiteSpace(body)) return null;
            try
            {
                using var doc = JsonDocument.Parse(body);
                var r = doc.RootElement;
                string? Str(string k) => r.TryGetProperty(k, out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
                bool? Bool(string k) => r.TryGetProperty(k, out var e) && (e.ValueKind == JsonValueKind.True || e.ValueKind == JsonValueKind.False) ? e.GetBoolean() : null;
                return new ControlConfig(
                    Str("from"), Str("to"), Str("engine"), Str("profile"),
                    Bool("dryRun"), Bool("captureNet"), Bool("replay"), Str("transport"),
                    Str("preamble"), Str("trailingPrompt"));
            }
            catch { return null; }
        }

        private static (int, object) Ok(string action, object? data) => (200, Envelope(action, true, data, null));

        private static (int, object) FromOutcome(string action, CommandOutcome o)
            => (o.Ok ? 200 : 400, Envelope(action, o.Ok, new { message = o.Message, result = o.Data }, o.Ok ? null : o.Message));

        private static object Envelope(string action, bool ok, object? data, string? error)
            => new { ok, action, data, error };

        private static async Task WriteJsonAsync(HttpListenerResponse res, int status, object payload)
        {
            var json = JsonSerializer.Serialize(payload, JsonOpts);
            var bytes = Encoding.UTF8.GetBytes(json);
            res.StatusCode = status;
            res.ContentType = "application/json; charset=utf-8";
            res.ContentLength64 = bytes.Length;
            await res.OutputStream.WriteAsync(bytes);
            res.OutputStream.Close();
        }

        private static readonly string[] EndpointList =
        {
            "GET  /ping", "GET  /platforms", "GET  /status", "GET  /log?n=50",
            "POST /config {from,to,engine,profile,dryRun,captureNet,replay,transport,preamble,trailingPrompt}",
            "POST /open", "POST /migrate", "POST /cancel",
            "POST /capture/open", "POST /capture/save", "POST /browsers/update",
            "POST /duck/ask {message} | {messages:[{role,content}],model?} — needs an open duck.ai window"
        };

        public void Stop()
        {
            try { _cts?.Cancel(); } catch { }
            try { if (_listener.IsListening) _listener.Stop(); } catch { }
        }

        public void Dispose()
        {
            Stop();
            try { _listener.Close(); } catch { }
            _cts?.Dispose();
        }
    }
}
