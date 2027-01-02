namespace AIUsageWidget.Core.Models;

public sealed record ServiceUsage(
    ServiceId Id,
    string DisplayName,
    DateTimeOffset FetchedAt,
    UsageWindow? FiveHour,
    UsageWindow? Weekly,
    FetchStatus Status)
{
    public static ServiceUsage Placeholder(ServiceId service, DateTimeOffset? now = null)
    {
        var timestamp = now ?? DateTimeOffset.UtcNow;
        return service switch
        {
            ServiceId.Codex => new ServiceUsage(
                Id: ServiceId.Codex,
                DisplayName: service.GetDisplayName(),
                FetchedAt: timestamp,
                FiveHour: new UsageWindow("5h", 0.42, timestamp + TimeSpan.FromHours(2) + TimeSpan.FromMinutes(15)),
                Weekly: new UsageWindow("7d", 0.28, timestamp + TimeSpan.FromDays(4) + TimeSpan.FromHours(3)),
                Status: FetchStatus.Ok()),
            ServiceId.ClaudeCode => new ServiceUsage(
                Id: ServiceId.ClaudeCode,
                DisplayName: service.GetDisplayName(),
                FetchedAt: timestamp,
                FiveHour: new UsageWindow("5h", 0.78, timestamp + TimeSpan.FromMinutes(48)),
                Weekly: new UsageWindow("7d", 0.62, timestamp + TimeSpan.FromDays(2) + TimeSpan.FromHours(11)),
                Status: FetchStatus.Ok()),
            ServiceId.Antigravity => new ServiceUsage(
                Id: ServiceId.Antigravity,
                DisplayName: service.GetDisplayName(),
                FetchedAt: timestamp,
                FiveHour: new UsageWindow("5h", 0.15, timestamp + TimeSpan.FromHours(4) + TimeSpan.FromMinutes(30)),
                Weekly: new UsageWindow("7d", 0.20, timestamp + TimeSpan.FromDays(5) + TimeSpan.FromHours(18)),
                Status: FetchStatus.Ok()),
            _ => Unavailable(service, "未対応のサービスです", timestamp)
        };
    }

    public static ServiceUsage Unavailable(ServiceId service, string message, DateTimeOffset? now = null)
    {
        var timestamp = now ?? DateTimeOffset.UtcNow;
        return new ServiceUsage(
            Id: service,
            DisplayName: service.GetDisplayName(),
            FetchedAt: timestamp,
            FiveHour: null,
            Weekly: null,
            Status: FetchStatus.Unavailable(message));
    }
}
