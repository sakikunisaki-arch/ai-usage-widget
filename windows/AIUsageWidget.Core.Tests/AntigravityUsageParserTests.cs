using AIUsageWidget.Core.Models;
using AIUsageWidget.Core.Parsing;
using Xunit;

namespace AIUsageWidget.Core.Tests;

public sealed class AntigravityUsageParserTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 4, 12, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ParseCliOutput_OfficialSchema_SelectsGeminiGroup_ComputesUtilization_AndIgnoresEpochSentinel()
    {
        const string json = """
        {
          "command": {
            "name": "/usage",
            "data": {
              "groups": [
                {
                  "name": "Claude",
                  "buckets": [
                    {
                      "id": "claude-5h",
                      "window": "5h",
                      "remaining_fraction": 0.1,
                      "reset_time": "2026-04-12T16:00:00Z"
                    }
                  ]
                },
                {
                  "name": "Gemini 2.5 Pro",
                  "buckets": [
                    {
                      "id": "gemini-5h-bucket",
                      "window": "5h",
                      "remaining_fraction": 0.75,
                      "reset_time": "2026-04-12T17:00:00Z"
                    },
                    {
                      "id": "gemini-weekly-bucket",
                      "window": "weekly",
                      "remaining_fraction": 1.0,
                      "reset_time": "1970-01-01T00:00:00Z"
                    }
                  ]
                }
              ]
            }
          }
        }
        """;

        var usage = AntigravityUsageParser.ParseCliOutput(json, FixedNow);

        Assert.Equal(ServiceId.Antigravity, usage.Id);
        Assert.Equal("Antigravity", usage.DisplayName);
        Assert.True(usage.Status.IsOk);

        Assert.NotNull(usage.FiveHour);
        Assert.Equal("5h", usage.FiveHour.Label);
        Assert.Equal(0.25, usage.FiveHour.Utilization, precision: 6);
        Assert.Equal(new DateTimeOffset(2026, 4, 12, 17, 0, 0, TimeSpan.Zero), usage.FiveHour.ResetsAt);

        Assert.NotNull(usage.Weekly);
        Assert.Equal("7d", usage.Weekly.Label);
        Assert.Equal(0.0, usage.Weekly.Utilization, precision: 6);
        Assert.Null(usage.Weekly.ResetsAt);
    }

    [Fact]
    public void ParseCliOutput_OfficialSchema_FallsBackToFirstGroup_AndMatchesByBucketId()
    {
        const string json = """
        {
          "command": {
            "data": {
              "groups": [
                {
                  "name": "Default Quota",
                  "buckets": [
                    {
                      "id": "quota_5h_primary",
                      "remaining_fraction": 0.4,
                      "reset_time": "2026-04-12T14:30:00Z"
                    },
                    {
                      "id": "quota_weekly_primary",
                      "remaining_fraction": 0.2,
                      "reset_time": "2026-04-18T00:00:00Z"
                    }
                  ]
                }
              ]
            }
          }
        }
        """;

        var usage = AntigravityUsageParser.ParseCliOutput(json, FixedNow);

        Assert.True(usage.Status.IsOk);
        Assert.NotNull(usage.FiveHour);
        Assert.Equal(0.6, usage.FiveHour.Utilization, precision: 6);
        Assert.NotNull(usage.Weekly);
        Assert.Equal(0.8, usage.Weekly.Utilization, precision: 6);
    }

    [Fact]
    public void ParseCliOutput_DirectKeys_ParsesRatioPercentageAndResetVariants()
    {
        const string json = """
        {
          "five_hour": {
            "utilization": 0.35,
            "resets_at": "2026-04-12T16:00:00Z"
          },
          "seven_day": {
            "utilization": 45,
            "resetTime": "2026-04-19T00:00:00Z"
          }
        }
        """;

        var usage = AntigravityUsageParser.ParseCliOutput(json, FixedNow);

        Assert.True(usage.Status.IsOk);
        Assert.NotNull(usage.FiveHour);
        Assert.Equal(0.35, usage.FiveHour.Utilization, precision: 6);
        Assert.Equal(new DateTimeOffset(2026, 4, 12, 16, 0, 0, TimeSpan.Zero), usage.FiveHour.ResetsAt);

        Assert.NotNull(usage.Weekly);
        Assert.Equal(0.45, usage.Weekly.Utilization, precision: 6);
        Assert.Equal(new DateTimeOffset(2026, 4, 19, 0, 0, 0, TimeSpan.Zero), usage.Weekly.ResetsAt);
    }

    [Fact]
    public void ParseCliOutput_DirectKeys_ShortAliasesAndRemainingValues_ParseCorrectly()
    {
        var resetEpoch = FixedNow.AddHours(4).ToUnixTimeSeconds();
        var json = $$"""
        {
          "5h": {
            "remaining_percent": 60,
            "reset_at": {{resetEpoch}}
          },
          "7d": {
            "remainingFraction": 0.25
          }
        }
        """;

        var usage = AntigravityUsageParser.ParseCliOutput(json, FixedNow);

        Assert.True(usage.Status.IsOk);
        Assert.NotNull(usage.FiveHour);
        Assert.Equal(0.40, usage.FiveHour.Utilization, precision: 6);
        Assert.Equal(FixedNow.AddHours(4), usage.FiveHour.ResetsAt);

        Assert.NotNull(usage.Weekly);
        Assert.Equal(0.75, usage.Weekly.Utilization, precision: 6);
    }

    [Fact]
    public void ParseCliOutput_NestedUsageAndResultText_ParseCorrectly()
    {
        const string nestedUsageJson = """
        {
          "usage": {
            "fiveHour": { "usedPercent": 12.5 },
            "weekly": { "used_percent": 50 }
          }
        }
        """;

        var nestedUsage = AntigravityUsageParser.ParseCliOutput(nestedUsageJson, FixedNow);
        Assert.True(nestedUsage.Status.IsOk);
        Assert.NotNull(nestedUsage.FiveHour);
        Assert.Equal(0.125, nestedUsage.FiveHour.Utilization, precision: 6);
        Assert.NotNull(nestedUsage.Weekly);
        Assert.Equal(0.50, nestedUsage.Weekly.Utilization, precision: 6);

        const string nestedResultJson = """
        {
          "result": "5h usage: 22.5%\r\nWeekly quota: 64%"
        }
        """;

        var nestedResult = AntigravityUsageParser.ParseCliOutput(nestedResultJson, FixedNow);
        Assert.True(nestedResult.Status.IsOk);
        Assert.NotNull(nestedResult.FiveHour);
        Assert.Equal(0.225, nestedResult.FiveHour.Utilization, precision: 6);
        Assert.NotNull(nestedResult.Weekly);
        Assert.Equal(0.64, nestedResult.Weekly.Utilization, precision: 6);
    }

    [Fact]
    public void ParseCliOutput_PlainTextFallback_ExtractsWindows()
    {
        const string text = "Quota Summary\r\n5-hour window: 18%\r\n7d rolling: 41.5%";

        var usage = AntigravityUsageParser.ParseCliOutput(text, FixedNow);

        Assert.True(usage.Status.IsOk);
        Assert.NotNull(usage.FiveHour);
        Assert.Equal("5h", usage.FiveHour.Label);
        Assert.Equal(0.18, usage.FiveHour.Utilization, precision: 6);

        Assert.NotNull(usage.Weekly);
        Assert.Equal("7d", usage.Weekly.Label);
        Assert.Equal(0.415, usage.Weekly.Utilization, precision: 6);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \r\n\t  ")]
    public void ParseCliOutput_EmptyOutput_ReturnsUnavailable(string rawOutput)
    {
        var usage = AntigravityUsageParser.ParseCliOutput(rawOutput, FixedNow);

        Assert.Equal(ServiceId.Antigravity, usage.Id);
        Assert.Equal(FetchStatusKind.Unavailable, usage.Status.Kind);
        Assert.Equal("agy から空の出力が返りました", usage.Status.DetailMessage);
    }

    [Fact]
    public void ParseCliOutput_UnrecognizedOutput_ReturnsUnavailable()
    {
        var usage = AntigravityUsageParser.ParseCliOutput("""{"status":"ok","message":"no quota data"}""", FixedNow);

        Assert.Equal(FetchStatusKind.Unavailable, usage.Status.Kind);
        Assert.Equal("agy /usage の出力形式を認識できませんでした", usage.Status.DetailMessage);
    }
}
