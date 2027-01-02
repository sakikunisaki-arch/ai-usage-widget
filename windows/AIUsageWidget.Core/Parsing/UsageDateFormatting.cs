using System.Globalization;
using System.Text.RegularExpressions;

namespace AIUsageWidget.Core.Parsing;

public static class UsageDateFormatting
{
    private static readonly Regex Iso8601Regex = new(
        @"^(\d{4}-\d{2}-\d{2})[Tt ](\d{2}:\d{2}:\d{2})(?:\.(\d+))?([Zz]|[+-]\d{2}:?\d{2})$",
        RegexOptions.Compiled);

    public static DateTimeOffset? ParseIso8601(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        var match = Iso8601Regex.Match(trimmed);
        if (!match.Success)
        {
            return null;
        }

        var datePart = match.Groups[1].Value;
        var timePart = match.Groups[2].Value;
        var frac = match.Groups[3].Value;
        if (frac.Length > 7)
        {
            frac = frac[..7];
        }

        var fracPart = frac.Length > 0 ? "." + frac : string.Empty;
        var tzPart = match.Groups[4].Value;
        if (tzPart.Length == 5 && (tzPart[0] == '+' || tzPart[0] == '-'))
        {
            tzPart = tzPart[..3] + ":" + tzPart[3..];
        }

        var normalized = $"{datePart}T{timePart}{fracPart}{tzPart}";
        return DateTimeOffset.TryParse(
            normalized,
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind,
            out var parsed)
            ? parsed
            : null;
    }

    public static string RemainingString(DateTimeOffset? target, DateTimeOffset? now = null)
    {
        if (target is null)
        {
            return "--";
        }

        var reference = now ?? DateTimeOffset.UtcNow;
        var seconds = (long)(target.Value - reference).TotalSeconds;
        if (seconds <= 0)
        {
            return "まもなく";
        }

        var days = seconds / 86400;
        var hours = (seconds % 86400) / 3600;
        var minutes = (seconds % 3600) / 60;
        if (days > 0)
        {
            return $"{days}d {hours}h";
        }

        if (hours > 0)
        {
            return $"{hours}h {minutes}m";
        }

        return $"{Math.Max(1, minutes)}m";
    }

    public static string ElapsedString(DateTimeOffset since, DateTimeOffset? now = null)
    {
        var reference = now ?? DateTimeOffset.UtcNow;
        var seconds = Math.Max(0L, (long)(reference - since).TotalSeconds);
        if (seconds < 60)
        {
            return "今";
        }

        var minutes = seconds / 60;
        if (minutes < 60)
        {
            return $"{minutes}分前";
        }

        var hours = minutes / 60;
        if (hours < 24)
        {
            return $"{hours}時間前";
        }

        return $"{hours / 24}日前";
    }
}
