using FastFoodMcp.Infra;
using ModelContextProtocol;

namespace FastFoodMcp.Tools;

internal static class ToolErrors
{
    public static void RequireText(string? value, string parameter)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ExpectedToolException($"'{parameter}' must not be empty.");
    }

    public static ExpectedToolException NotFound(string kind, string value, IEnumerable<string> keys)
    {
        var matches = FuzzyMatcher.FindTopMatches(value, keys, key => key);
        var suggestion = matches.Count > 0
            ? $" Did you mean: {string.Join(", ", matches.Select(match => match.Item))}?"
            : "";
        return new ExpectedToolException($"{kind} '{value}' not found.{suggestion}");
    }
}

/// <summary>A safe, actionable lookup or validation failure, handled by the shared tool filter.</summary>
internal sealed class ExpectedToolException(string message) : McpException(message);
