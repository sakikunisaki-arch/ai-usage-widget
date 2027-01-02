using System.Text.Json.Serialization;

namespace AIUsageWidget.Core.Models;

public sealed record UsageWindow(
    string Label,
    double Utilization,
    DateTimeOffset? ResetsAt)
{
    [JsonIgnore]
    public double ClampedUtilization => Math.Clamp(Utilization, 0.0, 1.0);

    [JsonIgnore]
    public int PercentInt => (int)Math.Round(Math.Max(Utilization, 0.0) * 100.0, MidpointRounding.AwayFromZero);
}
