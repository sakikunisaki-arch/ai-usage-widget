using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using AIUsageWidget.Core.Models;

namespace AIUsageWidget.Core.Parsing;

public static class AntigravityUsageParser
{
    private static readonly string[] FiveHourTextPatterns = [@"5\s*h", @"5[- ]hour", @"five[_ ]hour"];
    private static readonly string[] WeeklyTextPatterns = [@"7\s*d", @"week", @"weekly", @"seven[_ ]day"];

    public static ServiceUsage ParseCliOutput(string rawOutput, DateTimeOffset? now = null)
    {
        var timestamp = now ?? DateTimeOffset.UtcNow;
        var trimmed = rawOutput?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(trimmed))
        {
            return ServiceUsage.Unavailable(ServiceId.Antigravity, "agy から空の出力が返りました", timestamp);
        }

        try
        {
            using var doc = JsonDocument.Parse(trimmed);
            var parsed = ParseJsonElement(doc.RootElement, timestamp);
            if (parsed is not null)
            {
                return parsed;
            }
        }
        catch (JsonException)
        {
            // Fall through to text extraction fallback.
        }

        var fiveHour = ExtractWindowFromText(trimmed, FiveHourTextPatterns, "5h");
        var weekly = ExtractWindowFromText(trimmed, WeeklyTextPatterns, "7d");
        if (fiveHour is not null || weekly is not null)
        {
            return new ServiceUsage(
                Id: ServiceId.Antigravity,
                DisplayName: ServiceId.Antigravity.GetDisplayName(),
                FetchedAt: timestamp,
                FiveHour: fiveHour,
                Weekly: weekly,
                Status: FetchStatus.Ok());
        }

        return ServiceUsage.Unavailable(ServiceId.Antigravity, "agy /usage の出力形式を認識できませんでした", timestamp);
    }

    private static ServiceUsage? ParseJsonElement(JsonElement element, DateTimeOffset now)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        // 1. Official agy JSON schema: command.data.groups[].buckets[]
        if (element.TryGetProperty("command", out var command) &&
            command.ValueKind == JsonValueKind.Object &&
            command.TryGetProperty("data", out var data) &&
            data.ValueKind == JsonValueKind.Object &&
            data.TryGetProperty("groups", out var groups) &&
            groups.ValueKind == JsonValueKind.Array &&
            groups.GetArrayLength() > 0)
        {
            JsonElement? targetGroup = null;
            JsonElement? firstObjectGroup = null;

            foreach (var group in groups.EnumerateArray())
            {
                if (group.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                firstObjectGroup ??= group;
                if (group.TryGetProperty("name", out var nameProp) &&
                    nameProp.ValueKind == JsonValueKind.String &&
                    (nameProp.GetString() ?? string.Empty).Contains("gemini", StringComparison.OrdinalIgnoreCase))
                {
                    targetGroup = group;
                    break;
                }
            }

            targetGroup ??= firstObjectGroup;
            if (targetGroup is { } chosenGroup &&
                chosenGroup.TryGetProperty("buckets", out var buckets) &&
                buckets.ValueKind == JsonValueKind.Array)
            {
                UsageWindow? fiveHour = null;
                UsageWindow? weekly = null;

                foreach (var bucket in buckets.EnumerateArray())
                {
                    if (bucket.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    if (!TryGetDouble(bucket, "remaining_fraction", out var remaining))
                    {
                        continue;
                    }

                    var windowKey = GetStringOrEmpty(bucket, "window").ToLowerInvariant();
                    var idKey = GetStringOrEmpty(bucket, "id").ToLowerInvariant();
                    var utilization = Math.Clamp(1.0 - remaining, 0.0, 1.0);

                    var rawReset = UsageDateFormatting.ParseIso8601(GetStringOrNull(bucket, "reset_time"));
                    // Ignore Unix epoch sentinel (1970-01-01T00:00:00Z) when unused.
                    DateTimeOffset? resetsAt = rawReset is { } dt && (dt - DateTimeOffset.UnixEpoch).TotalSeconds > 86400
                        ? dt
                        : null;

                    if (windowKey == "5h" || idKey.Contains("5h", StringComparison.Ordinal))
                    {
                        fiveHour = new UsageWindow("5h", utilization, resetsAt);
                    }
                    else if (windowKey == "weekly" || idKey.Contains("weekly", StringComparison.Ordinal))
                    {
                        weekly = new UsageWindow("7d", utilization, resetsAt);
                    }
                }

                if (fiveHour is not null || weekly is not null)
                {
                    return new ServiceUsage(
                        Id: ServiceId.Antigravity,
                        DisplayName: ServiceId.Antigravity.GetDisplayName(),
                        FetchedAt: now,
                        FiveHour: fiveHour,
                        Weekly: weekly,
                        Status: FetchStatus.Ok());
                }
            }
        }

        // 2. Direct keys (five_hour / fiveHour / 5h and weekly / seven_day / sevenDay / 7d)
        var directFiveHour = ParseWindowElement(
            GetFirstObjectProperty(element, "five_hour", "fiveHour", "5h"),
            "5h");
        var directWeekly = ParseWindowElement(
            GetFirstObjectProperty(element, "weekly", "seven_day", "sevenDay", "7d"),
            "7d");

        if (directFiveHour is not null || directWeekly is not null)
        {
            return new ServiceUsage(
                Id: ServiceId.Antigravity,
                DisplayName: ServiceId.Antigravity.GetDisplayName(),
                FetchedAt: now,
                FiveHour: directFiveHour,
                Weekly: directWeekly,
                Status: FetchStatus.Ok());
        }

        // 3. Nested wrapper such as {"usage": {...}} or {"result": "..."}
        if (element.TryGetProperty("usage", out var nestedUsage))
        {
            return ParseJsonElement(nestedUsage, now);
        }

        var nestedText = GetStringOrNull(element, "result")
            ?? GetStringOrNull(element, "output")
            ?? GetStringOrNull(element, "text");

        if (nestedText is not null)
        {
            var nestedFiveHour = ExtractWindowFromText(nestedText, FiveHourTextPatterns, "5h");
            var nestedWeekly = ExtractWindowFromText(nestedText, WeeklyTextPatterns, "7d");
            if (nestedFiveHour is not null || nestedWeekly is not null)
            {
                return new ServiceUsage(
                    Id: ServiceId.Antigravity,
                    DisplayName: ServiceId.Antigravity.GetDisplayName(),
                    FetchedAt: now,
                    FiveHour: nestedFiveHour,
                    Weekly: nestedWeekly,
                    Status: FetchStatus.Ok());
            }
        }

        return null;
    }

    private static UsageWindow? ParseWindowElement(JsonElement? element, string label)
    {
        if (element is not { } dict || dict.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        double? rawUtil = null;
        if (TryGetDouble(dict, "utilization", out var utilVal))
        {
            rawUtil = utilVal > 1.0 ? utilVal / 100.0 : utilVal;
        }
        else if (TryGetDouble(dict, "used_percent", out var usedSnake))
        {
            rawUtil = usedSnake / 100.0;
        }
        else if (TryGetDouble(dict, "usedPercent", out var usedCamel))
        {
            rawUtil = usedCamel / 100.0;
        }
        else if (TryGetDouble(dict, "remaining_percent", out var remainingPct))
        {
            rawUtil = Math.Max(0.0, 1.0 - remainingPct / 100.0);
        }
        else if (TryGetDouble(dict, "remainingFraction", out var remainingFracCamel))
        {
            rawUtil = Math.Max(0.0, 1.0 - remainingFracCamel);
        }
        else if (TryGetDouble(dict, "remaining_fraction", out var remainingFracSnake))
        {
            rawUtil = Math.Max(0.0, 1.0 - remainingFracSnake);
        }

        if (rawUtil is null)
        {
            return null;
        }

        DateTimeOffset? resetsAt = null;
        var iso = GetStringOrNull(dict, "resets_at")
            ?? GetStringOrNull(dict, "resetsAt")
            ?? GetStringOrNull(dict, "resetTime");

        if (iso is not null)
        {
            resetsAt = UsageDateFormatting.ParseIso8601(iso);
        }
        else if (TryGetDouble(dict, "reset_at", out var resetEpoch))
        {
            try
            {
                resetsAt = DateTimeOffset.UnixEpoch.AddSeconds(resetEpoch);
            }
            catch (ArgumentOutOfRangeException)
            {
                resetsAt = null;
            }
        }

        return new UsageWindow(label, rawUtil.Value, resetsAt);
    }

    private static UsageWindow? ExtractWindowFromText(string text, IEnumerable<string> patterns, string label)
    {
        foreach (var pattern in patterns)
        {
            var regexString = $@"(?:{pattern})[^\r\n%]*?(\d{{1,3}}(?:\.\d+)?)\s*%";
            var match = Regex.Match(text, regexString, RegexOptions.IgnoreCase);
            if (match.Success &&
                double.TryParse(
                    match.Groups[1].Value,
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out var percent))
            {
                return new UsageWindow(label, percent / 100.0, null);
            }
        }

        return null;
    }

    private static JsonElement? GetFirstObjectProperty(JsonElement parent, params string[] names)
    {
        foreach (var name in names)
        {
            if (parent.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Object)
            {
                return prop;
            }
        }

        return null;
    }

    private static bool TryGetDouble(JsonElement element, string propertyName, out double value)
    {
        if (element.TryGetProperty(propertyName, out var prop) &&
            prop.ValueKind == JsonValueKind.Number &&
            prop.TryGetDouble(out value) &&
            double.IsFinite(value))
        {
            return true;
        }

        value = default;
        return false;
    }

    private static string? GetStringOrNull(JsonElement element, string propertyName)
    {
        if (element.TryGetProperty(propertyName, out var prop) &&
            prop.ValueKind == JsonValueKind.String)
        {
            return prop.GetString();
        }

        return null;
    }

    private static string GetStringOrEmpty(JsonElement element, string propertyName) =>
        GetStringOrNull(element, propertyName) ?? string.Empty;
}
