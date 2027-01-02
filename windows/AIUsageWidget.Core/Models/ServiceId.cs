namespace AIUsageWidget.Core.Models;

public enum ServiceId
{
    Codex,
    ClaudeCode,
    Antigravity
}

public static class ServiceIdExtensions
{
    public static readonly ServiceId[] All = [ServiceId.Codex, ServiceId.ClaudeCode, ServiceId.Antigravity];

    public static string GetDisplayName(this ServiceId id) => id switch
    {
        ServiceId.Codex => "Codex",
        ServiceId.ClaudeCode => "Claude Code",
        ServiceId.Antigravity => "Antigravity",
        _ => id.ToString()
    };

    public static string GetBrandHexColor(this ServiceId id) => id switch
    {
        ServiceId.Codex => "#0FB8A6",
        ServiceId.ClaudeCode => "#D97857",
        ServiceId.Antigravity => "#4285F5",
        _ => "#808080"
    };

    public static string GetKey(this ServiceId id) => id switch
    {
        ServiceId.Codex => "codex",
        ServiceId.ClaudeCode => "claudeCode",
        ServiceId.Antigravity => "antigravity",
        _ => id.ToString()
    };
}
