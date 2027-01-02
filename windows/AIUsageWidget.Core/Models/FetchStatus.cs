using System.Text.Json.Serialization;

namespace AIUsageWidget.Core.Models;

public enum FetchStatusKind
{
    Ok,
    AuthRequired,
    RateLimited,
    Unavailable
}

public sealed record FetchStatus(
    FetchStatusKind Kind,
    string? Message = null,
    int? RetryAfterSeconds = null)
{
    [JsonIgnore]
    public bool IsOk => Kind == FetchStatusKind.Ok;

    [JsonIgnore]
    public string? BadgeText => Kind switch
    {
        FetchStatusKind.Ok => null,
        FetchStatusKind.AuthRequired => "要ログイン",
        FetchStatusKind.RateLimited => "制限中",
        FetchStatusKind.Unavailable => "未取得",
        _ => null
    };

    [JsonIgnore]
    public string? DetailMessage => Kind switch
    {
        FetchStatusKind.Ok => null,
        FetchStatusKind.AuthRequired => Message,
        FetchStatusKind.RateLimited => RetryAfterSeconds is int s
            ? $"レート制限中（約{Math.Max(1, s / 60)}分後に再試行）"
            : "レート制限中（しばらく待って再試行）",
        FetchStatusKind.Unavailable => Message,
        _ => null
    };

    public static FetchStatus Ok() => new(FetchStatusKind.Ok);

    public static FetchStatus AuthRequired(string message) =>
        new(FetchStatusKind.AuthRequired, Message: message);

    public static FetchStatus RateLimited(int? retryAfterSeconds = null) =>
        new(FetchStatusKind.RateLimited, RetryAfterSeconds: retryAfterSeconds);

    public static FetchStatus Unavailable(string message) =>
        new(FetchStatusKind.Unavailable, Message: message);
}
