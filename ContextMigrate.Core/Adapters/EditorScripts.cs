using Microsoft.Playwright;

namespace ContextMigrate.Core.Adapters;

/// <summary>
/// Shared JS for driving rich contenteditable editors (ChatGPT #prompt-textarea,
/// Claude .ProseMirror, Gemini .ql-editor). These ignore a plain value/fill, so we
/// set innerHTML as one &lt;p&gt; per line and fire a synthetic input event — the
/// pattern proven in the ChatGPTExtension project.
/// </summary>
internal static class EditorScripts
{
    private const string SetContentEditableJs = """
        (args) => {
            const el = document.querySelector(args.selector);
            if (!el) { throw new Error('input field not found: ' + args.selector); }
            el.focus();
            const esc = (s) => s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
            const html = args.text.split('\n')
                .map(line => '<p>' + (line.length ? esc(line) : '<br>') + '</p>')
                .join('');
            // Some platforms (e.g. Gemini) enforce Trusted Types, which rejects a raw
            // innerHTML assignment. Use a policy when present, falling back gracefully.
            const assign = (value) => {
                try {
                    if (window.trustedTypes && window.trustedTypes.createPolicy) {
                        if (!window.__ctxMigPolicy) {
                            try { window.__ctxMigPolicy = window.trustedTypes.createPolicy('default', { createHTML: (s) => s }); }
                            catch (e) { window.__ctxMigPolicy = window.trustedTypes.createPolicy('ctxmig', { createHTML: (s) => s }); }
                        }
                        el.innerHTML = window.__ctxMigPolicy.createHTML(value);
                    } else {
                        el.innerHTML = value;
                    }
                } catch (e) {
                    el.innerHTML = value;
                }
            };
            assign(html);
            el.dispatchEvent(new Event('input', { bubbles: true, cancelable: true }));
        }
        """;

    /// <summary>Sets a contenteditable element's content and fires an input event.</summary>
    public static Task FillContentEditableAsync(IPage page, string selector, string text)
        => page.EvaluateAsync(SetContentEditableJs, new { selector, text });

    /// <summary>Waits for a reply to finish streaming when the platform has no reliable "generating" indicator:
    /// waits for the number of <paramref name="replySelector"/> matches to grow past its count at
    /// <paramref name="countBefore"/> (or 15 s), then until the last match's text has not changed for
    /// <paramref name="quietMs"/>, capped at <paramref name="maxMs"/>.</summary>
    public static async Task WaitForStableReplyAsync(IPage page, string replySelector, int countBefore,
        CancellationToken ct, int quietMs = 4000, int maxMs = 180_000)
    {
        const string probe = "(sel) => { const n = document.querySelectorAll(sel); return n.length + '\\u0001' + (n.length ? n[n.length - 1].innerText : ''); }";
        var start = Environment.TickCount64;
        string last = "";
        var lastChange = Environment.TickCount64;
        while (Environment.TickCount64 - start < maxMs)
        {
            ct.ThrowIfCancellationRequested();
            var now = await page.EvaluateAsync<string>(probe, replySelector);
            var count = int.TryParse(now.Split('\u0001')[0], out var c) ? c : 0;
            if (now != last) { last = now; lastChange = Environment.TickCount64; }
            var started = count > countBefore || Environment.TickCount64 - start > 15_000;
            if (started && Environment.TickCount64 - lastChange >= quietMs) return;
            await Task.Delay(500, ct);
        }
    }

    /// <summary>Current number of matches for <paramref name="selector"/> (pass to <see cref="WaitForStableReplyAsync"/>).</summary>
    public static Task<int> CountAsync(IPage page, string selector)
        => page.EvaluateAsync<int>("(sel) => document.querySelectorAll(sel).length", selector);
}
