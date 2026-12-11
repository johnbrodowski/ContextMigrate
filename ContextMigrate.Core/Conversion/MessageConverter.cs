using System.Text;
using ContextMigrate.Core.Models;

namespace ContextMigrate.Core.Conversion;

/// <summary>How source messages are shaped into the text injected at the destination.</summary>
public enum InjectionStrategy
{
    /// <summary>Inject each message's content verbatim.</summary>
    PassThrough,
    /// <summary>Prefix each message with its role (e.g. "User:" / "Assistant:") so the
    /// destination sees the prior conversation as labelled context.</summary>
    RolePrefixed
}

/// <summary>
/// Transforms a canonical <see cref="Session"/> into the ordered list of messages to
/// inject at the destination. Markdown is preserved verbatim; only ordering, indexing,
/// and optional role-prefixing are applied.
/// </summary>
public static class MessageConverter
{
    public static IReadOnlyList<Message> Convert(
        Session session,
        string destinationPlatform,
        InjectionStrategy strategy = InjectionStrategy.RolePrefixed)
    {
        ArgumentNullException.ThrowIfNull(session);
        _ = destinationPlatform; // reserved for future per-platform shaping

        var result = new List<Message>(session.Messages.Count);
        var index = 0;

        foreach (var message in session.Messages.OrderBy(m => m.Index))
        {
            var content = strategy == InjectionStrategy.RolePrefixed
                ? $"{Label(message.Role)}: {message.Content}"
                : message.Content;

            result.Add(message with { Content = content, Index = index++ });
        }

        return result;
    }

    /// <summary>
    /// Renders the whole session as a single role-labelled text block, for the block-transplant
    /// migration model (the entire prior conversation injected as one context message).
    /// </summary>
    public static string ToContextBlock(Session session, InjectionStrategy strategy = InjectionStrategy.RolePrefixed)
    {
        ArgumentNullException.ThrowIfNull(session);

        var sb = new StringBuilder();
        foreach (var message in session.Messages.OrderBy(m => m.Index))
        {
            if (strategy == InjectionStrategy.RolePrefixed)
                sb.Append(Label(message.Role)).Append(": ");
            sb.AppendLine(message.Content);
            sb.AppendLine();
        }
        return sb.ToString().TrimEnd();
    }

    private static string Label(Role role) => role == Role.User ? "User" : "Assistant";
}
