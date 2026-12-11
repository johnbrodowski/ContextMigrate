using ContextMigrate.Core.Adapters;
using ContextMigrate.Core.Transports.Api;

namespace ContextMigrate.Core.Transports;

/// <summary>
/// Builds the resilient reader/sender for a provider, ordering the available transports by the
/// caller's <see cref="TransportPreference"/>. Parallels <see cref="PlatformRegistry"/>.
/// <para>
/// Stage 1 registers only the DOM transport (wrapping the existing adapter). API transports are added
/// in Stage 3/4; once registered here they automatically participate in failover.
/// </para>
/// </summary>
public static class TransportRegistry
{
    public static ResilientReader CreateReader(string provider, TransportPreference preference = TransportPreference.Auto)
        => new(Order(BuildReaders(provider), preference, apiFirstOnAuto: true));

    public static ResilientSender CreateSender(string provider, TransportPreference preference = TransportPreference.Auto)
        => new(Order(BuildSenders(provider), preference));

    /// <summary>Transport kinds available for a provider. DOM always; API for every provider except
    /// ChatGPT (its sentinel proof-of-work makes a standalone client impractical — DOM only).</summary>
    public static IReadOnlyList<TransportKind> Available(string provider)
    {
        _ = PlatformRegistry.Create(provider); // validates the provider name
        return HasApi(provider) ? [TransportKind.Dom, TransportKind.Api] : [TransportKind.Dom];
    }

    private static bool HasApi(string provider) =>
        provider.Trim().ToLowerInvariant() is "grok" or "gemini" or "claude" or "duckduckgo";

    private static List<IChatReader> BuildReaders(string provider)
    {
        var adapter = PlatformRegistry.Create(provider);
        var readers = new List<IChatReader> { new DomReader(adapter) };
        // API readers parse a source conversation by id. Gemini's read is batchexecute-positional and
        // it is almost always the destination, so it stays DOM-read; ChatGPT is DOM-only by policy.
        IChatReader? api = provider.Trim().ToLowerInvariant() switch
        {
            "grok" => new GrokApiReader(),
            "claude" => new ClaudeApiReader(),
            // In-page readers (auth lives in the page); sends for these two stay DOM-only.
            "deepseek" => new DeepSeekApiReader(),
            "aistudio" => new AiStudioApiReader(),
            _ => null
        };
        if (api is not null) readers.Add(api);
        return readers;
    }

    private static List<IChatSender> BuildSenders(string provider)
    {
        var adapter = PlatformRegistry.Create(provider);
        var key = provider.Trim().ToLowerInvariant();
        // duck.ai has no DOM transport (the adapter's DOM methods throw); its in-page API sender — which
        // solves the VQD challenge inside the live page — is the only send path, so don't register a DOM
        // sender that would be tried first and fail.
        var senders = key == "duckduckgo"
            ? new List<IChatSender>()
            : new List<IChatSender> { new DomSender(adapter) };
        IChatSender? api = key switch
        {
            "grok" => new GrokApiSender(),
            "gemini" => new GeminiApiSender(),
            "claude" => new ClaudeApiSender(),
            "duckduckgo" => new DuckDuckGoApiSender(),
            _ => null
        };
        if (api is not null) senders.Add(api);
        return senders;
    }

    /// <summary>Orders transports so the preferred kind is tried first; the other(s) remain as fallback.
    /// <para>For Auto, sends default to DOM-first (the proven baseline); reads pass
    /// <paramref name="apiFirstOnAuto"/> so they prefer the API (it returns the full conversation with
    /// all provider metadata — tokens, timestamps, model, …) and fall back to DOM scraping only when the
    /// API can't serve (no conversation id / credentials) or fails.</para></summary>
    private static IReadOnlyList<T> Order<T>(List<T> all, TransportPreference preference, bool apiFirstOnAuto = false) where T : IChatTransport
        => preference switch
        {
            TransportPreference.Dom => [.. all.OrderByDescending(t => t.Kind == TransportKind.Dom)],
            TransportPreference.Api => [.. all.OrderByDescending(t => t.Kind == TransportKind.Api)],
            _ => apiFirstOnAuto
                ? [.. all.OrderByDescending(t => t.Kind == TransportKind.Api)]
                : [.. all.OrderBy(t => t.Kind)]
        };
}
