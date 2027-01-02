namespace AIUsageWidget.Core.Models;

public enum WidgetSizePreset
{
    Small,
    Medium,
    Large
}

public enum WidgetPositionMode
{
    DesktopBottom,
    AlwaysOnTop
}

public enum WidgetThemeMode
{
    System,
    Dark,
    Light
}

public sealed class AppSettings
{
    public List<ServiceId> EnabledServices { get; set; } = [ServiceId.Codex, ServiceId.ClaudeCode, ServiceId.Antigravity];

    public int RefreshIntervalMinutes { get; set; } = 5;

    public string CustomAgyPath { get; set; } = "";

    public WidgetSizePreset WidgetSize { get; set; } = WidgetSizePreset.Medium;

    public WidgetPositionMode PositionMode { get; set; } = WidgetPositionMode.DesktopBottom;

    public WidgetThemeMode ThemeMode { get; set; } = WidgetThemeMode.System;

    public bool IsPositionLocked { get; set; } = false;

    public double? WidgetLeft { get; set; } = null;

    public double? WidgetTop { get; set; } = null;

    public bool CodexWebLoggedIn { get; set; } = false;

    public bool ClaudeWebLoggedIn { get; set; } = false;

    public bool IsWidgetVisible { get; set; } = true;

    public AppSettings Clone() => new()
    {
        EnabledServices = EnabledServices is null ? [] : [.. EnabledServices],
        RefreshIntervalMinutes = RefreshIntervalMinutes,
        CustomAgyPath = CustomAgyPath ?? "",
        WidgetSize = WidgetSize,
        PositionMode = PositionMode,
        ThemeMode = ThemeMode,
        IsPositionLocked = IsPositionLocked,
        WidgetLeft = WidgetLeft,
        WidgetTop = WidgetTop,
        CodexWebLoggedIn = CodexWebLoggedIn,
        ClaudeWebLoggedIn = ClaudeWebLoggedIn,
        IsWidgetVisible = IsWidgetVisible
    };
}
