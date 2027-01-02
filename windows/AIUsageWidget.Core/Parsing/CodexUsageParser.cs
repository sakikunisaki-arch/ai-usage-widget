using System.Text.Json;
using AIUsageWidget.Core.Models;

namespace AIUsageWidget.Core.Parsing;

public static class CodexUsageParser
{
    private static readonly string[] WindowKeys = ["primary_window", "secondary_window"];

    public static ServiceUsage ParseResponse(string json, DateTimeOffset? now = null)
    {
        var timestamp = now ?? DateTimeOffset.UtcNow;
        if (string.IsNullOrWhiteSpace(json))
        {
            return ServiceUsage.Unavailable(ServiceId.Codex, "レスポンスの解析に失敗しました", timestamp);
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                !doc.RootElement.TryGetProperty("rate_limit", out var rateLimit) ||
                rateLimit.ValueKind != JsonValueKind.Object)
            {
                return ServiceUsage.Unavailable(ServiceId.Codex, "レスポンスの解析に失敗しました", timestamp);
            }

            UsageWindow? fiveHour = null;
            UsageWindow? weekly = null;

            foreach (var key in WindowKeys)
            {
                if (!rateLimit.TryGetProperty(key, out var raw) ||
                    raw.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                if (!TryGetDouble(raw, "used_percent", out var usedPercent))
                {
                    continue;
                }

                DateTimeOffset? resetsAt = null;
                if (TryGetDouble(raw, "reset_at", out var resetAtEpoch))
                {
                    resetsAt = TryFromUnixSeconds(resetAtEpoch);
                }
                else if (TryGetDouble(raw, "reset_after_seconds", out var resetAfterSeconds))
                {
                    resetsAt = TryAddSeconds(timestamp, resetAfterSeconds);
                }

                var windowSeconds = TryGetInt32(raw, "limit_window_seconds", out var parsedSeconds)
                    ? parsedSeconds
                    : 18000;

                if (windowSeconds <= 86400)
                {
                    if (fiveHour is null)
                    {
                        var label = windowSeconds == 18000
                            ? "5h"
                            : $"{Math.Max(1, windowSeconds / 3600)}h";
                        fiveHour = new UsageWindow(label, usedPercent / 100.0, resetsAt);
                    }
                }
                else
                {
                    if (weekly is null)
                    {
                        weekly = new UsageWindow("7d", usedPercent / 100.0, resetsAt);
                    }
                }
            }

            return new ServiceUsage(
                Id: ServiceId.Codex,
                DisplayName: ServiceId.Codex.GetDisplayName(),
                FetchedAt: timestamp,
                FiveHour: fiveHour,
                Weekly: weekly,
                Status: FetchStatus.Ok());
        }
        catch (JsonException)
        {
            return ServiceUsage.Unavailable(ServiceId.Codex, "レスポンスの解析に失敗しました", timestamp);
        }
    }

    public static (string AccessToken, string? AccountId)? ParseAuthJson(string json)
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

            if (!doc.RootElement.TryGetProperty("tokens", out var tokens) ||
                tokens.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            if (!tokens.TryGetProperty("access_token", out var accessTokenProp) ||
                accessTokenProp.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            var accessToken = accessTokenProp.GetString();
            if (string.IsNullOrEmpty(accessToken))
            {
                return null;
            }

            string? accountId = null;
            if (tokens.TryGetProperty("account_id", out var accountIdProp) &&
                accountIdProp.ValueKind == JsonValueKind.String)
            {
                var rawAccountId = accountIdProp.GetString();
                if (!string.IsNullOrEmpty(rawAccountId))
                {
                    accountId = rawAccountId;
                }
            }

            return (accessToken, accountId);
        }
        catch (JsonException)
        {
            return null;
        }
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

    private static bool TryGetInt32(JsonElement element, string propertyName, out int value)
    {
        if (element.TryGetProperty(propertyName, out var prop) &&
            prop.ValueKind == JsonValueKind.Number)
        {
            if (prop.TryGetInt32(out value))
            {
                return true;
            }

            if (prop.TryGetDouble(out var doubleVal) &&
                double.IsFinite(doubleVal) &&
                doubleVal >= int.MinValue &&
                doubleVal <= int.MaxValue)
            {
                value = (int)doubleVal;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static DateTimeOffset? TryFromUnixSeconds(double seconds)
    {
        try
        {
            return DateTimeOffset.UnixEpoch.AddSeconds(seconds);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private static DateTimeOffset? TryAddSeconds(DateTimeOffset baseTime, double seconds)
    {
        try
        {
            return baseTime.AddSeconds(seconds);
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }
}
