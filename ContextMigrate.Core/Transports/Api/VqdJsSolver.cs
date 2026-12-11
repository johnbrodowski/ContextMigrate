using System.Text;
using Jint;
using Jint.Native;

namespace ContextMigrate.Core.Transports.Api;

/// <summary>
/// Result of executing a DuckDuckGo VQD challenge in a JavaScript engine.
/// Holds the raw values the challenge produced, before the page-wrapper
/// SHA-256 hashing and token assembly that <see cref="DuckDuckGoApiClient"/> applies.
/// </summary>
public sealed class VqdJsResult
{
    public required string[] ServerHashes { get; init; }
    /// <summary>Raw client-hash inputs: [userAgent, domProbeResult, botProbeResult]. NOT yet SHA-256'd.</summary>
    public required string[] ClientHashesRaw { get; init; }
    public required string ChallengeId { get; init; }
    public required string Timestamp { get; init; }
    public required string Debug { get; init; }
}

/// <summary>
/// Solves a DuckDuckGo VQD challenge by <i>executing</i> the obfuscated JavaScript
/// in the Jint engine inside a faithful headless-browser shim, rather than
/// reverse-engineering it with regular expressions.
/// <para>
/// The challenge is a base64-encoded <c>(async function(){ ... })()</c> that, in a
/// real browser, resolves to <c>{server_hashes, client_hashes, signals, meta}</c>.
/// <c>client_hashes</c> are produced as RAW values <c>[navigator.userAgent,
/// domProbeResult, botProbeResult]</c>; the SHA-256 + base64 step and the
/// <c>meta.origin/stack/duration</c> fields are added by the page wrapper, which
/// <see cref="DuckDuckGoApiClient"/> replicates.
/// </para>
/// <para>
/// The probe code differs from challenge to challenge (DOM measurements one time,
/// prototype-chain / native-code checks the next), so executing it is far more robust
/// than pattern-matching. The browser environment below is tuned so a clean,
/// non-automated browser's checks evaluate exactly as Chrome would.
/// </para>
/// </summary>
public static class VqdJsSolver
{
    // A minimal but faithful browser environment. Every property the probes read is
    // shimmed to return the value a clean, non-automated Chrome would yield.
    private const string BrowserPrelude = @"
(function(){
  // window/self/top are the global object itself, so `(function(){return this}())===window` holds.
  globalThis.window = globalThis;
  globalThis.self = globalThis;
  globalThis.top = globalThis;
  // Object.prototype.toString.call(window) === '[object Window]'
  globalThis[Symbol.toStringTag] = 'Window';

  globalThis.navigator = { userAgent: __UA__, webdriver: false };

  // DOM prototype chain: Element <- HTMLElement <- HTMLDivElement / HTMLIFrameElement
  class Element {}
  class HTMLElement extends Element {}
  class HTMLDivElement extends HTMLElement {}
  class HTMLIFrameElement extends HTMLElement {}
  globalThis.Element = Element;
  globalThis.HTMLElement = HTMLElement;
  globalThis.HTMLDivElement = HTMLDivElement;
  globalThis.HTMLIFrameElement = HTMLIFrameElement;

  // querySelectorAll returns a NodeList (not an Array)
  class NodeList { constructor(items){ this._items = items || []; this.length = this._items.length; } }
  globalThis.NodeList = NodeList;

  var bodyChildren = [];
  function makeEl(tag){
    var proto = tag === 'div' ? HTMLDivElement.prototype
              : tag === 'iframe' ? HTMLIFrameElement.prototype
              : HTMLElement.prototype;
    var el = Object.create(proto);
    el.tagName = String(tag).toUpperCase();
    el.style = { cssText: '', display: 'inline-block' };
    el.textContent = '';
    el.srcdoc = '';
    el.offsetWidth = 20; el.offsetHeight = 20; el.scrollHeight = 20;
    el.getBoundingClientRect = function(){ return { width: 20, height: 20, top: 0, left: 0, right: 20, bottom: 20 }; };
    el.contentWindow = {}; // no .self.get -> iframe bot-probe yields false, as in a clean browser
    el.children = [];
    return el;
  }

  globalThis.document = {
    body: {
      children: bodyChildren,
      appendChild: function(el){ bodyChildren.push(el); return el; },
      removeChild: function(el){ var i = bodyChildren.indexOf(el); if (i >= 0) bodyChildren.splice(i, 1); return el; }
    },
    createElement: function(tag){ return makeEl(tag); },
    querySelectorAll: function(sel){ return new NodeList([]); }
  };

  globalThis.getComputedStyle = function(el){
    return { getPropertyValue: function(p){ return (el && el.style && el.style[p]) || (p === 'display' ? 'inline-block' : ''); } };
  };
})();
";

    /// <summary>
    /// Executes the base64-encoded challenge and returns the raw values it produced,
    /// or null if execution failed.
    /// </summary>
    public static VqdJsResult? Solve(string challengeBase64, string userAgent)
    {
        string challengeJs;
        try
        {
            challengeJs = Encoding.UTF8.GetString(Convert.FromBase64String(challengeBase64));
        }
        catch
        {
            return null;
        }

        var engine = new Engine(options => options
            .TimeoutInterval(TimeSpan.FromSeconds(5))
            .LimitRecursion(256)
            .Strict(false));

        engine.SetValue("__UA__", userAgent);
        engine.Execute(BrowserPrelude);

        var settled = engine.Evaluate(challengeJs).UnwrapIfPromise();
        if (settled is not Jint.Native.Object.ObjectInstance obj)
            return null;

        string[] ReadStringArray(string prop)
        {
            if (obj.Get(prop) is not Jint.Native.Object.ObjectInstance arr)
                return Array.Empty<string>();
            int len = (int)arr.Get("length").AsNumber();
            var list = new List<string>(len);
            for (int i = 0; i < len; i++)
                list.Add(arr.Get(i.ToString()).ToString());
            return list.ToArray();
        }

        var meta = obj.Get("meta") as Jint.Native.Object.ObjectInstance;

        return new VqdJsResult
        {
            ServerHashes = ReadStringArray("server_hashes"),
            ClientHashesRaw = ReadStringArray("client_hashes"),
            ChallengeId = meta?.Get("challenge_id").ToString() ?? "",
            Timestamp = meta?.Get("timestamp").ToString() ?? "",
            Debug = meta?.Get("debug").ToString() ?? ""
        };
    }
}
