using System.Text.Json.Serialization;

namespace AIUsageWidget.Core.Models;

public sealed record UsageSnapshot(
    DateTimeOffset UpdatedAt,
    IReadOnlyList<ServiceUsage> Services,
    IReadOnlyList<ServiceId>? EnabledServices = null)
{
    [JsonIgnore]
    public IReadOnlyList<ServiceUsage> VisibleServices
    {
        get
        {
            if (EnabledServices is null)
            {
                return Services;
            }

            var enabledSet = new HashSet<ServiceId>(EnabledServices);
            var byId = new Dictionary<ServiceId, ServiceUsage>(Services.Count);
            foreach (var service in Services)
            {
                byId[service.Id] = service;
            }

            var visible = new List<ServiceUsage>(ServiceIdExtensions.All.Length);
            foreach (var id in ServiceIdExtensions.All)
            {
                if (enabledSet.Contains(id) && byId.TryGetValue(id, out var usage))
                {
                    visible.Add(usage);
                }
            }

            return visible;
        }
    }

    public UsageSnapshot WithEnabledServices(IEnumerable<ServiceId> enabled)
    {
        ArgumentNullException.ThrowIfNull(enabled);
        var enabledSet = new HashSet<ServiceId>(enabled);
        var orderedEnabled = ServiceIdExtensions.All
            .Where(id => enabledSet.Contains(id))
            .ToArray();

        return new UsageSnapshot(UpdatedAt, Services, orderedEnabled);
    }

    public static UsageSnapshot Placeholder(
        DateTimeOffset? now = null,
        IReadOnlyList<ServiceId>? enabledServices = null)
    {
        var timestamp = now ?? DateTimeOffset.UtcNow;
        var services = ServiceIdExtensions.All
            .Select(id => ServiceUsage.Placeholder(id, timestamp))
            .ToArray();

        return new UsageSnapshot(timestamp, services, enabledServices);
    }

    public static UsageSnapshot Empty(
        DateTimeOffset? now = null,
        IReadOnlyList<ServiceId>? enabledServices = null)
    {
        var timestamp = now ?? DateTimeOffset.UtcNow;
        var services = ServiceIdExtensions.All
            .Select(id => ServiceUsage.Unavailable(id, "データ取得待ち", timestamp))
            .ToArray();

        return new UsageSnapshot(timestamp, services, enabledServices);
    }
}
