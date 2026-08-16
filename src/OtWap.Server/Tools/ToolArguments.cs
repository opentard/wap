using System.Globalization;

namespace OtWap.Server.Tools;

/// <summary>
/// Parsing helpers for MCP tool arguments.
/// <para>
/// Tool arguments arrive from a language model, so malformed values are routine rather than
/// exceptional. Letting <c>DateTimeOffset.Parse</c> or <c>Convert.FromBase64String</c> throw turns
/// a fixable mistake into the opaque MCP error "An error occurred invoking 'X'.", which tells the
/// model nothing about what to send instead.
/// </para>
/// </summary>
internal static class ToolArguments
{
    public static DateTimeOffset? ParseSince(string? since, string parameterName = "since")
    {
        if (string.IsNullOrWhiteSpace(since))
            return null;

        if (DateTimeOffset.TryParse(
                since, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var parsed))
        {
            return parsed;
        }

        throw new ArgumentException(
            $"'{parameterName}' must be an ISO 8601 timestamp such as 2026-01-31T14:05:00Z. Received: '{since}'.",
            parameterName);
    }

    public static byte[] ParseBase64(string? value, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException($"'{parameterName}' is required.", parameterName);

        try
        {
            return Convert.FromBase64String(value);
        }
        catch (FormatException)
        {
            throw new ArgumentException(
                $"'{parameterName}' must be valid base64-encoded content.", parameterName);
        }
    }
}
