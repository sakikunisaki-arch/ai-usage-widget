using AIUsageWidget.Core.Models;
using AIUsageWidget.Core.Parsing;
using AIUsageWidget.Core.Storage;
using Xunit;

namespace AIUsageWidget.Core.Tests;

public sealed class UsageSnapshotAndFormattingTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 4, 12, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void ServiceIdExtensions_ReturnExpectedDisplayNamesColorsAndKeys()
    {
        Assert.Equal(
            new[] { ServiceId.Codex, ServiceId.ClaudeCode, ServiceId.Antigravity },
            ServiceIdExtensions.All);

        Assert.Equal("Codex", ServiceId.Codex.GetDisplayName());
        Assert.Equal("Claude Code", ServiceId.ClaudeCode.GetDisplayName());
        Assert.Equal("Antigravity", ServiceId.Antigravity.GetDisplayName());

        Assert.Equal("#0FB8A6", ServiceId.Codex.GetBrandHexColor());
        Assert.Equal("#D97857", ServiceId.ClaudeCode.GetBrandHexColor());
        Assert.Equal("#4285F5", ServiceId.Antigravity.GetBrandHexColor());

        Assert.Equal("codex", ServiceId.Codex.GetKey());
        Assert.Equal("claudeCode", ServiceId.ClaudeCode.GetKey());
        Assert.Equal("antigravity", ServiceId.Antigravity.GetKey());
    }

    [Fact]
    public void FetchStatus_FactoriesAndFormattedMessages_MatchSpecification()
    {
        var ok = FetchStatus.Ok();
        Assert.True(ok.IsOk);
        Assert.Null(ok.BadgeText);
        Assert.Null(ok.DetailMessage);

        var auth = FetchStatus.AuthRequired("再ログインしてください");
        Assert.False(auth.IsOk);
        Assert.Equal("要ログイン", auth.BadgeText);
        Assert.Equal("再ログインしてください", auth.DetailMessage);

        var limitedNoRetry = FetchStatus.RateLimited();
        Assert.Equal("制限中", limitedNoRetry.BadgeText);
        Assert.Equal("レート制限中（しばらく待って再試行）", limitedNoRetry.DetailMessage);

        var limitedShort = FetchStatus.RateLimited(30);
        Assert.Equal("レート制限中（約1分後に再試行）", limitedShort.DetailMessage);

        var limitedMinutes = FetchStatus.RateLimited(180);
        Assert.Equal("レート制限中（約3分後に再試行）", limitedMinutes.DetailMessage);

        var unavailable = FetchStatus.Unavailable("通信エラー");
        Assert.Equal("未取得", unavailable.BadgeText);
        Assert.Equal("通信エラー", unavailable.DetailMessage);
    }

    [Fact]
    public void UsageWindow_ClampedUtilizationAndPercentInt_HandleEdgeValues()
    {
        var negative = new UsageWindow("5h", -0.2, null);
        Assert.Equal(0.0, negative.ClampedUtilization);
        Assert.Equal(0, negative.PercentInt);

        var midpoint = new UsageWindow("5h", 0.425, null);
        Assert.Equal(0.425, midpoint.ClampedUtilization);
        Assert.Equal(43, midpoint.PercentInt);

        var over = new UsageWindow("7d", 1.25, null);
        Assert.Equal(1.0, over.ClampedUtilization);
        Assert.Equal(125, over.PercentInt);
    }

    [Fact]
    public void UsageSnapshot_VisibleServices_RespectsCanonicalOrder_EmptyList_AndNullFallback()
    {
        var services = new[]
        {
            ServiceUsage.Placeholder(ServiceId.Antigravity, FixedNow),
            ServiceUsage.Placeholder(ServiceId.Codex, FixedNow),
            ServiceUsage.Placeholder(ServiceId.ClaudeCode, FixedNow)
        };

        var nullEnabled = new UsageSnapshot(FixedNow, services, EnabledServices: null);
        Assert.Equal(
            new[] { ServiceId.Antigravity, ServiceId.Codex, ServiceId.ClaudeCode },
            nullEnabled.VisibleServices.Select(s => s.Id).ToArray());

        var subset = new UsageSnapshot(FixedNow, services, [ServiceId.Antigravity, ServiceId.Codex]);
        Assert.Equal(
            new[] { ServiceId.Codex, ServiceId.Antigravity },
            subset.VisibleServices.Select(s => s.Id).ToArray());

        var emptyEnabled = new UsageSnapshot(FixedNow, services, []);
        Assert.Empty(emptyEnabled.VisibleServices);

        var updated = nullEnabled.WithEnabledServices([ServiceId.ClaudeCode, ServiceId.Codex]);
        Assert.NotNull(updated.EnabledServices);
        Assert.Equal(new[] { ServiceId.Codex, ServiceId.ClaudeCode }, updated.EnabledServices);
        Assert.Equal(new[] { ServiceId.Codex, ServiceId.ClaudeCode }, updated.VisibleServices.Select(s => s.Id).ToArray());
    }

    [Fact]
    public void UsageSnapshot_EmptyAndPlaceholder_CreateExpectedServices()
    {
        var empty = UsageSnapshot.Empty(FixedNow);
        Assert.Equal(3, empty.Services.Count);
        Assert.All(empty.Services, s =>
        {
            Assert.Equal(FetchStatusKind.Unavailable, s.Status.Kind);
            Assert.Equal("データ取得待ち", s.Status.DetailMessage);
        });

        var placeholder = UsageSnapshot.Placeholder(FixedNow, [ServiceId.ClaudeCode]);
        Assert.Equal(3, placeholder.Services.Count);
        Assert.Single(placeholder.VisibleServices);
        Assert.Equal(ServiceId.ClaudeCode, placeholder.VisibleServices[0].Id);
        Assert.True(placeholder.VisibleServices[0].Status.IsOk);
    }

    [Fact]
    public void UsageDateFormatting_ParseIso8601_HandlesVariantsAndInvalidInputs()
    {
        Assert.Equal(
            new DateTimeOffset(2026, 4, 12, 10, 30, 0, TimeSpan.Zero),
            UsageDateFormatting.ParseIso8601("2026-04-12T10:30:00Z"));

        Assert.Equal(
            new DateTimeOffset(2026, 4, 12, 10, 30, 0, TimeSpan.Zero),
            UsageDateFormatting.ParseIso8601("2026-04-12T19:30:00+09:00"));

        var withNanoseconds = UsageDateFormatting.ParseIso8601("2026-04-12T10:30:00.123456789Z");
        Assert.NotNull(withNanoseconds);
        Assert.Equal(new DateTimeOffset(2026, 4, 12, 10, 30, 0, TimeSpan.Zero).AddTicks(1234567), withNanoseconds);

        Assert.Null(UsageDateFormatting.ParseIso8601(null));
        Assert.Null(UsageDateFormatting.ParseIso8601(""));
        Assert.Null(UsageDateFormatting.ParseIso8601("2026-04-12"));
        Assert.Null(UsageDateFormatting.ParseIso8601("not-a-date"));
    }

    [Fact]
    public void UsageDateFormatting_RemainingString_FormatsEdgeCases()
    {
        Assert.Equal("--", UsageDateFormatting.RemainingString(null, FixedNow));
        Assert.Equal("まもなく", UsageDateFormatting.RemainingString(FixedNow.AddSeconds(-5), FixedNow));
        Assert.Equal("まもなく", UsageDateFormatting.RemainingString(FixedNow, FixedNow));
        Assert.Equal("1m", UsageDateFormatting.RemainingString(FixedNow.AddSeconds(30), FixedNow));
        Assert.Equal("45m", UsageDateFormatting.RemainingString(FixedNow.AddMinutes(45), FixedNow));
        Assert.Equal("2h 15m", UsageDateFormatting.RemainingString(FixedNow.AddHours(2).AddMinutes(15), FixedNow));
        Assert.Equal("4d 3h", UsageDateFormatting.RemainingString(FixedNow.AddDays(4).AddHours(3).AddMinutes(20), FixedNow));
    }

    [Fact]
    public void UsageDateFormatting_ElapsedString_FormatsEdgeCases()
    {
        Assert.Equal("今", UsageDateFormatting.ElapsedString(FixedNow.AddMinutes(5), FixedNow));
        Assert.Equal("今", UsageDateFormatting.ElapsedString(FixedNow.AddSeconds(-59), FixedNow));
        Assert.Equal("1分前", UsageDateFormatting.ElapsedString(FixedNow.AddSeconds(-60), FixedNow));
        Assert.Equal("59分前", UsageDateFormatting.ElapsedString(FixedNow.AddMinutes(-59), FixedNow));
        Assert.Equal("1時間前", UsageDateFormatting.ElapsedString(FixedNow.AddMinutes(-60), FixedNow));
        Assert.Equal("23時間前", UsageDateFormatting.ElapsedString(FixedNow.AddHours(-23), FixedNow));
        Assert.Equal("2日前", UsageDateFormatting.ElapsedString(FixedNow.AddHours(-48), FixedNow));
    }

    [Fact]
    public void AppSettings_Clone_ProducesIndependentCopy()
    {
        var original = new AppSettings
        {
            EnabledServices = [ServiceId.Codex, ServiceId.Antigravity],
            RefreshIntervalMinutes = 10,
            CustomAgyPath = @"C:\tools\agy.exe",
            WidgetSize = WidgetSizePreset.Large,
            PositionMode = WidgetPositionMode.AlwaysOnTop,
            ThemeMode = WidgetThemeMode.Dark,
            IsPositionLocked = true,
            WidgetLeft = 120.5,
            WidgetTop = 240.25,
            CodexWebLoggedIn = true,
            ClaudeWebLoggedIn = true,
            IsWidgetVisible = false
        };

        var copy = original.Clone();
        copy.EnabledServices.Add(ServiceId.ClaudeCode);
        copy.RefreshIntervalMinutes = 15;

        Assert.Equal(new[] { ServiceId.Codex, ServiceId.Antigravity }, original.EnabledServices);
        Assert.Equal(10, original.RefreshIntervalMinutes);
        Assert.Equal(@"C:\tools\agy.exe", copy.CustomAgyPath);
        Assert.Equal(WidgetSizePreset.Large, copy.WidgetSize);
        Assert.Equal(WidgetPositionMode.AlwaysOnTop, copy.PositionMode);
        Assert.Equal(WidgetThemeMode.Dark, copy.ThemeMode);
        Assert.True(copy.IsPositionLocked);
        Assert.Equal(120.5, copy.WidgetLeft);
        Assert.Equal(240.25, copy.WidgetTop);
        Assert.True(copy.CodexWebLoggedIn);
        Assert.True(copy.ClaudeWebLoggedIn);
        Assert.False(copy.IsWidgetVisible);
    }

    [Fact]
    public void JsonSettingsStore_SettingsRoundTrip_NormalizationAndCorruptFallback()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"ai-usage-widget-tests-{Guid.NewGuid():N}");
        try
        {
            var store = new JsonSettingsStore(tempDir);

            // Missing file returns defaults.
            var defaults = store.LoadSettings();
            Assert.Equal(
                new[] { ServiceId.Codex, ServiceId.ClaudeCode, ServiceId.Antigravity },
                defaults.EnabledServices);
            Assert.Equal(5, defaults.RefreshIntervalMinutes);

            // Save & load round-trip with normalization (dedup + invalid interval fallback).
            var custom = new AppSettings
            {
                EnabledServices = [ServiceId.Antigravity, ServiceId.Codex, ServiceId.Antigravity],
                RefreshIntervalMinutes = 0,
                CustomAgyPath = @"C:\bin\agy.cmd",
                WidgetSize = WidgetSizePreset.Small,
                PositionMode = WidgetPositionMode.AlwaysOnTop,
                ThemeMode = WidgetThemeMode.Light,
                IsPositionLocked = true,
                WidgetLeft = 50.0,
                WidgetTop = 75.5,
                CodexWebLoggedIn = true,
                ClaudeWebLoggedIn = false,
                IsWidgetVisible = false
            };

            store.SaveSettings(custom);
            var reloaded = store.LoadSettings();

            Assert.Equal(new[] { ServiceId.Antigravity, ServiceId.Codex }, reloaded.EnabledServices);
            Assert.Equal(5, reloaded.RefreshIntervalMinutes);
            Assert.Equal(@"C:\bin\agy.cmd", reloaded.CustomAgyPath);
            Assert.Equal(WidgetSizePreset.Small, reloaded.WidgetSize);
            Assert.Equal(WidgetPositionMode.AlwaysOnTop, reloaded.PositionMode);
            Assert.Equal(WidgetThemeMode.Light, reloaded.ThemeMode);
            Assert.True(reloaded.IsPositionLocked);
            Assert.Equal(50.0, reloaded.WidgetLeft);
            Assert.Equal(75.5, reloaded.WidgetTop);
            Assert.True(reloaded.CodexWebLoggedIn);
            Assert.False(reloaded.ClaudeWebLoggedIn);
            Assert.False(reloaded.IsWidgetVisible);

            // Explicit empty enabled services is preserved (not reset to all).
            reloaded.EnabledServices = [];
            reloaded.RefreshIntervalMinutes = 15;
            store.SaveSettings(reloaded);
            var reloadedEmpty = store.LoadSettings();
            Assert.Empty(reloadedEmpty.EnabledServices);
            Assert.Equal(15, reloadedEmpty.RefreshIntervalMinutes);

            // Corrupt JSON falls back gracefully to defaults.
            File.WriteAllText(Path.Combine(tempDir, "settings.json"), "{ invalid json");
            var fallback = store.LoadSettings();
            Assert.Equal(
                new[] { ServiceId.Codex, ServiceId.ClaudeCode, ServiceId.Antigravity },
                fallback.EnabledServices);
            Assert.Equal(5, fallback.RefreshIntervalMinutes);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void JsonSettingsStore_SnapshotRoundTrip_AndCorruptFallback()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"ai-usage-widget-tests-{Guid.NewGuid():N}");
        try
        {
            var store = new JsonSettingsStore(tempDir);

            // Missing file returns null.
            Assert.Null(store.LoadSnapshot());

            var snapshot = new UsageSnapshot(
                UpdatedAt: FixedNow,
                Services:
                [
                    new ServiceUsage(
                        ServiceId.Codex,
                        "Codex",
                        FixedNow,
                        new UsageWindow("5h", 0.42, FixedNow.AddHours(2)),
                        new UsageWindow("7d", 0.28, FixedNow.AddDays(4)),
                        FetchStatus.Ok()),
                    new ServiceUsage(
                        ServiceId.ClaudeCode,
                        "Claude Code",
                        FixedNow,
                        null,
                        null,
                        FetchStatus.RateLimited(180)),
                    new ServiceUsage(
                        ServiceId.Antigravity,
                        "Antigravity",
                        FixedNow,
                        null,
                        null,
                        FetchStatus.AuthRequired("再サインインしてください"))
                ],
                EnabledServices: [ServiceId.Codex, ServiceId.Antigravity]);

            store.SaveSnapshot(snapshot);
            var loaded = store.LoadSnapshot();

            Assert.NotNull(loaded);
            Assert.Equal(FixedNow, loaded.UpdatedAt);
            Assert.Equal(3, loaded.Services.Count);
            Assert.NotNull(loaded.EnabledServices);
            Assert.Equal(new[] { ServiceId.Codex, ServiceId.Antigravity }, loaded.EnabledServices);
            Assert.Equal(new[] { ServiceId.Codex, ServiceId.Antigravity }, loaded.VisibleServices.Select(s => s.Id).ToArray());

            Assert.Equal(snapshot.Services[0], loaded.Services[0]);
            Assert.Equal(snapshot.Services[1], loaded.Services[1]);
            Assert.Equal("レート制限中（約3分後に再試行）", loaded.Services[1].Status.DetailMessage);
            Assert.Equal(snapshot.Services[2], loaded.Services[2]);
            Assert.Equal("要ログイン", loaded.Services[2].Status.BadgeText);

            // Corrupt JSON returns null gracefully.
            File.WriteAllText(Path.Combine(tempDir, "snapshot.json"), "not valid json");
            Assert.Null(store.LoadSnapshot());
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
