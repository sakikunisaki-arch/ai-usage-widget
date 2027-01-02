using System.Text.Json;
using AIUsageWidget.Core.Models;

namespace AIUsageWidget.Core.Parsing;

public static class ClaudeUsageParser
{
    public static ServiceUsage ParseResponse(string json, DateTimeOffset? now = null)
    {
        var timestamp = now ?? DateTimeOffset.UtcNow;
        if (string.IsNullOrWhiteSpace(json))
        {
            return ServiceUsage.Unavailable(ServiceId.ClaudeCode, "レスポンスの解析に失敗しました", timestamp);
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return ServiceUsage.Unavailable(ServiceId.ClaudeCode, "レスポンスの解析に失敗しました", timestamp);
            }

            var fiveHour = ParseWindow(doc.RootElement, "five_hour", "5h");
            var weekly = ParseWindow(doc.RootElement, "seven_day", "7d");

            return new ServiceUsage(
                Id: ServiceId.ClaudeCode,
                DisplayName: ServiceId.ClaudeCode.GetDisplayName(),
                FetchedAt: timestamp,
                FiveHour: fiveHour,
                Weekly: weekly,
                Status: FetchStatus.Ok());
        }
        catch (JsonException)
        {
            return ServiceUsage.Unavailable(ServiceId.ClaudeCode, "レスポンスの解析に失敗しました", timestamp);
        }
    }

    public static string? ExtractOAuthToken(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            if (doc.RootElement.TryGetProperty("claudeAiOauth", out var oauth) &&
                oauth.ValueKind == JsonValueKind.Object)
            {
                if (TryGetNonEmptyString(oauth, "accessToken", out var nestedCamel))
                {
                    return nestedCamel;
                }

                if (TryGetNonEmptyString(oauth, "access_token", out var nestedSnake))
                {
                    return nestedSnake;
                }
            }

            if (TryGetNonEmptyString(doc.RootElement, "accessToken", out var rootCamel))
            {
                return rootCamel;
            }

            if (TryGetNonEmptyString(doc.RootElement, "access_token", out var rootSnake))
            {
                return rootSnake;
            }

            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static UsageWindow? ParseWindow(JsonElement root, string propertyName, string label)
    {
        if (!root.TryGetProperty(propertyName, out var window) ||
            window.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (!window.TryGetProperty("utilization", out var utilProp) ||
            utilProp.ValueKind != JsonValueKind.Number ||
            !utilProp.TryGetDouble(out var util) ||
            !double.IsFinite(util))
        {
            return null;
        }

        string? resetsAtRaw = null;
        if (window.TryGetProperty("resets_at", out var resetsAtProp) &&
            resetsAtProp.ValueKind == JsonValueKind.String)
        {
            resetsAtRaw = resetsAtProp.GetString();
        }

        return new UsageWindow(
            Label: label,
            Utilization: util / 100.0,
            ResetsAt: UsageDateFormatting.ParseIso8601(resetsAtRaw));
    }

    private static bool TryGetNonEmptyString(JsonElement element, string propertyName, out string value)
    {
        if (element.TryGetProperty(propertyName, out var prop) &&
            prop.ValueKind == JsonValueKind.String)
        {
            var str = prop.GetString();
            if (!string.IsNullOrEmpty(str))
            {
                value = str;
                return true;
            }
        }

        value = string.Empty;
        return false;
    }
}
