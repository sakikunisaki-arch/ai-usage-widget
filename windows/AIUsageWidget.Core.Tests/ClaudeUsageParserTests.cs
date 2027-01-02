using AIUsageWidget.Core.Models;
using AIUsageWidget.Core.Parsing;
using Xunit;

namespace AIUsageWidget.Core.Tests;

public sealed class ClaudeUsageParserTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 4, 12, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ParseResponse_FiveHourAndSevenDay_WithFractionalSeconds_ReturnsBothWindows()
    {
        const string json = """
        {
          "five_hour": {
            "utilization": 78.5,
            "resets_at": "2026-04-12T15:30:00.123456+00:00"
          },
          "seven_day": {
            "utilization": 62.0,
            "resets_at": "2026-04-16T00:00:00Z"
          }
        }
        """;

        var usage = ClaudeUsageParser.ParseResponse(json, FixedNow);

        Assert.Equal(ServiceId.ClaudeCode, usage.Id);
        Assert.Equal("Claude Code", usage.DisplayName);
        Assert.Equal(FixedNow, usage.FetchedAt);
        Assert.True(usage.Status.IsOk);

        Assert.NotNull(usage.FiveHour);
        Assert.Equal("5h", usage.FiveHour.Label);
        Assert.Equal(0.785, usage.FiveHour.Utilization, precision: 6);
        Assert.Equal(79, usage.FiveHour.PercentInt);
        Assert.NotNull(usage.FiveHour.ResetsAt);
        Assert.Equal(new DateTimeOffset(2026, 4, 12, 15, 30, 0, TimeSpan.Zero).AddTicks(1234560), usage.FiveHour.ResetsAt);

        Assert.NotNull(usage.Weekly);
        Assert.Equal("7d", usage.Weekly.Label);
        Assert.Equal(0.62, usage.Weekly.Utilization, precision: 6);
        Assert.Equal(new DateTimeOffset(2026, 4, 16, 0, 0, 0, TimeSpan.Zero), usage.Weekly.ResetsAt);
    }

    [Fact]
    public void ParseResponse_MissingWindows_ReturnsOkWithNulls()
    {
        const string onlyWeeklyJson = """
        {
          "five_hour": null,
          "seven_day": {
            "utilization": 33,
            "resets_at": null
          }
        }
        """;

        var usage = ClaudeUsageParser.ParseResponse(onlyWeeklyJson, FixedNow);

        Assert.True(usage.Status.IsOk);
        Assert.Null(usage.FiveHour);
        Assert.NotNull(usage.Weekly);
        Assert.Equal(0.33, usage.Weekly.Utilization, precision: 6);
        Assert.Null(usage.Weekly.ResetsAt);

        var emptyUsage = ClaudeUsageParser.ParseResponse("{}", FixedNow);
        Assert.True(emptyUsage.Status.IsOk);
        Assert.Null(emptyUsage.FiveHour);
        Assert.Null(emptyUsage.Weekly);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-json")]
    [InlineData("[]")]
    public void ParseResponse_InvalidJson_ReturnsUnavailable(string json)
    {
        var usage = ClaudeUsageParser.ParseResponse(json, FixedNow);

        Assert.Equal(ServiceId.ClaudeCode, usage.Id);
        Assert.Equal(FetchStatusKind.Unavailable, usage.Status.Kind);
        Assert.Equal("レスポンスの解析に失敗しました", usage.Status.DetailMessage);
    }

    [Fact]
    public void ExtractOAuthToken_NestedClaudeAiOauthAccessToken_TakesPrecedence()
    {
        const string json = """
        {
          "claudeAiOauth": {
            "accessToken": "nested-camel-token",
            "access_token": "nested-snake-token"
          },
          "accessToken": "root-camel-token",
          "access_token": "root-snake-token"
        }
        """;

        Assert.Equal("nested-camel-token", ClaudeUsageParser.ExtractOAuthToken(json));
    }

    [Fact]
    public void ExtractOAuthToken_NestedSnakeCase_AndRootKeys_FallbackInOrder()
    {
        const string nestedSnake = """{"claudeAiOauth": {"access_token": "nested-snake"}}""";
        const string rootCamel = """{"accessToken": "root-camel", "access_token": "root-snake"}""";
        const string rootSnake = """{"access_token": "root-snake"}""";

        Assert.Equal("nested-snake", ClaudeUsageParser.ExtractOAuthToken(nestedSnake));
        Assert.Equal("root-camel", ClaudeUsageParser.ExtractOAuthToken(rootCamel));
        Assert.Equal("root-snake", ClaudeUsageParser.ExtractOAuthToken(rootSnake));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-json")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"claudeAiOauth": {"accessToken": ""}}""")]
    public void ExtractOAuthToken_InvalidOrMissing_ReturnsNull(string json)
    {
        Assert.Null(ClaudeUsageParser.ExtractOAuthToken(json));
    }
}
