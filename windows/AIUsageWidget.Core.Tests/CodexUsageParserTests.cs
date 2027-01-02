using AIUsageWidget.Core.Models;
using AIUsageWidget.Core.Parsing;
using Xunit;

namespace AIUsageWidget.Core.Tests;

public sealed class CodexUsageParserTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 4, 12, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ParseResponse_PrimaryAndSecondaryWindows_WithResetAt_ReturnsBothWindows()
    {
        var primaryReset = FixedNow.AddHours(3).ToUnixTimeSeconds();
        var secondaryReset = FixedNow.AddDays(5).ToUnixTimeSeconds();
        var json = $$"""
        {
          "rate_limit": {
            "primary_window": {
              "used_percent": 42.5,
              "limit_window_seconds": 18000,
              "reset_at": {{primaryReset}}
            },
            "secondary_window": {
              "used_percent": 68.0,
              "limit_window_seconds": 604800,
              "reset_at": {{secondaryReset}}
            }
          }
        }
        """;

        var usage = CodexUsageParser.ParseResponse(json, FixedNow);

        Assert.Equal(ServiceId.Codex, usage.Id);
        Assert.Equal("Codex", usage.DisplayName);
        Assert.Equal(FixedNow, usage.FetchedAt);
        Assert.True(usage.Status.IsOk);

        Assert.NotNull(usage.FiveHour);
        Assert.Equal("5h", usage.FiveHour.Label);
        Assert.Equal(0.425, usage.FiveHour.Utilization, precision: 6);
        Assert.Equal(43, usage.FiveHour.PercentInt);
        Assert.Equal(FixedNow.AddHours(3), usage.FiveHour.ResetsAt);

        Assert.NotNull(usage.Weekly);
        Assert.Equal("7d", usage.Weekly.Label);
        Assert.Equal(0.68, usage.Weekly.Utilization, precision: 6);
        Assert.Equal(FixedNow.AddDays(5), usage.Weekly.ResetsAt);
    }

    [Fact]
    public void ParseResponse_CustomWindowHours_AndResetAfterSeconds_UsesComputedLabelAndRelativeReset()
    {
        const string json = """
        {
          "rate_limit": {
            "primary_window": {
              "used_percent": 30,
              "limit_window_seconds": 10800,
              "reset_after_seconds": 5400
            },
            "secondary_window": {
              "used_percent": 15,
              "limit_window_seconds": 604800,
              "reset_after_seconds": 172800
            }
          }
        }
        """;

        var usage = CodexUsageParser.ParseResponse(json, FixedNow);

        Assert.True(usage.Status.IsOk);
        Assert.NotNull(usage.FiveHour);
        Assert.Equal("3h", usage.FiveHour.Label);
        Assert.Equal(0.30, usage.FiveHour.Utilization, precision: 6);
        Assert.Equal(FixedNow.AddSeconds(5400), usage.FiveHour.ResetsAt);

        Assert.NotNull(usage.Weekly);
        Assert.Equal("7d", usage.Weekly.Label);
        Assert.Equal(0.15, usage.Weekly.Utilization, precision: 6);
        Assert.Equal(FixedNow.AddSeconds(172800), usage.Weekly.ResetsAt);
    }

    [Fact]
    public void ParseResponse_ResetAtTakesPrecedenceOverResetAfterSeconds()
    {
        var resetAt = FixedNow.AddHours(2).ToUnixTimeSeconds();
        var json = $$"""
        {
          "rate_limit": {
            "primary_window": {
              "used_percent": 50,
              "limit_window_seconds": 18000,
              "reset_at": {{resetAt}},
              "reset_after_seconds": 99999
            }
          }
        }
        """;

        var usage = CodexUsageParser.ParseResponse(json, FixedNow);

        Assert.NotNull(usage.FiveHour);
        Assert.Equal(FixedNow.AddHours(2), usage.FiveHour.ResetsAt);
    }

    [Fact]
    public void ParseResponse_SmallWindowSeconds_ClampsLabelTo1h_AndMissingWindowDefaultsTo5h()
    {
        const string smallWindowJson = """
        {
          "rate_limit": {
            "primary_window": {
              "used_percent": 20,
              "limit_window_seconds": 1800
            }
          }
        }
        """;

        var smallUsage = CodexUsageParser.ParseResponse(smallWindowJson, FixedNow);
        Assert.NotNull(smallUsage.FiveHour);
        Assert.Equal("1h", smallUsage.FiveHour.Label);
        Assert.Null(smallUsage.FiveHour.ResetsAt);

        const string defaultWindowJson = """
        {
          "rate_limit": {
            "primary_window": {
              "used_percent": 55
            }
          }
        }
        """;

        var defaultUsage = CodexUsageParser.ParseResponse(defaultWindowJson, FixedNow);
        Assert.NotNull(defaultUsage.FiveHour);
        Assert.Equal("5h", defaultUsage.FiveHour.Label);
        Assert.Equal(0.55, defaultUsage.FiveHour.Utilization, precision: 6);
    }

    [Fact]
    public void ParseResponse_SkipsWindowWithoutUsedPercent()
    {
        const string json = """
        {
          "rate_limit": {
            "primary_window": {
              "limit_window_seconds": 18000
            },
            "secondary_window": {
              "used_percent": 80,
              "limit_window_seconds": 604800
            }
          }
        }
        """;

        var usage = CodexUsageParser.ParseResponse(json, FixedNow);

        Assert.True(usage.Status.IsOk);
        Assert.Null(usage.FiveHour);
        Assert.NotNull(usage.Weekly);
        Assert.Equal(0.80, usage.Weekly.Utilization, precision: 6);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-json")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"rate_limit": null}""")]
    public void ParseResponse_InvalidOrMissingRateLimit_ReturnsUnavailable(string json)
    {
        var usage = CodexUsageParser.ParseResponse(json, FixedNow);

        Assert.Equal(ServiceId.Codex, usage.Id);
        Assert.Equal(FetchStatusKind.Unavailable, usage.Status.Kind);
        Assert.Equal("レスポンスの解析に失敗しました", usage.Status.DetailMessage);
        Assert.Null(usage.FiveHour);
        Assert.Null(usage.Weekly);
    }

    [Fact]
    public void ParseAuthJson_ValidWithAccountId_ReturnsCredentials()
    {
        const string json = """
        {
          "tokens": {
            "access_token": "tok_abc123",
            "account_id": "acct_999"
          }
        }
        """;

        var creds = CodexUsageParser.ParseAuthJson(json);

        Assert.NotNull(creds);
        Assert.Equal("tok_abc123", creds.Value.AccessToken);
        Assert.Equal("acct_999", creds.Value.AccountId);
    }

    [Fact]
    public void ParseAuthJson_ValidWithoutAccountId_ReturnsNullAccountId()
    {
        const string json = """
        {
          "tokens": {
            "access_token": "tok_only"
          }
        }
        """;

        var creds = CodexUsageParser.ParseAuthJson(json);

        Assert.NotNull(creds);
        Assert.Equal("tok_only", creds.Value.AccessToken);
        Assert.Null(creds.Value.AccountId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("invalid")]
    [InlineData("{}")]
    [InlineData("""{"tokens": {}}""")]
    [InlineData("""{"tokens": {"access_token": ""}}""")]
    [InlineData("""{"tokens": {"access_token": 123}}""")]
    public void ParseAuthJson_InvalidOrMissingAccessToken_ReturnsNull(string json)
    {
        Assert.Null(CodexUsageParser.ParseAuthJson(json));
    }
}
