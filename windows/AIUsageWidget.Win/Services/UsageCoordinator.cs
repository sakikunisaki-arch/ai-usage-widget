using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using AIUsageWidget.Core.Models;
using AIUsageWidget.Core.Storage;
using Microsoft.Win32;

namespace AIUsageWidget.Win.Services;

public sealed class UsageCoordinator : INotifyPropertyChanged, IDisposable
{
    private readonly JsonSettingsStore _store;
    private readonly WebSessionManager _webSessionManager;
    private readonly bool _ownsWebSessionManager;
    private readonly AntigravityProvider _antigravityProvider;
    private readonly IReadOnlyList<IUsageProvider> _providers;
    private readonly Dispatcher _dispatcher;

    private AppSettings _settings;
    private UsageSnapshot _snapshot;
    private bool _isRefreshing;
    private bool _needsAnotherRefresh;
    private string? _lastErrorMessage;
    private bool _launchAtLogin;
    private bool _monitoringStarted;
    private bool _powerEventsSubscribed;
    private bool _disposed;

    private DispatcherTimer? _refreshTimer;
    private DispatcherTimer? _uiTickTimer;
    private CancellationTokenSource? _disposeCts = new CancellationTokenSource();

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler? SnapshotUpdated;
    public event EventHandler? SettingsChanged;
    public event EventHandler<ServiceId>? LoginWindowRequested;

    public JsonSettingsStore Store => _store;
    public WebSessionManager WebSessionManager => _webSessionManager;
    public AntigravityProvider AntigravityProvider => _antigravityProvider;

    public AppSettings Settings => _settings;
    public UsageSnapshot Snapshot => _snapshot;

    public bool IsRefreshing
    {
        get => _isRefreshing;
        private set
        {
            if (_isRefreshing != value)
            {
                _isRefreshing = value;
                RaisePropertyChanged();
            }
        }
    }

    public string? LastErrorMessage
    {
        get => _lastErrorMessage;
        private set
        {
            if (!string.Equals(_lastErrorMessage, value, StringComparison.Ordinal))
            {
                _lastErrorMessage = value;
                RaisePropertyChanged();
            }
        }
    }

    public bool IsRunningFromVolatileLocation => StartupManager.IsRunningFromVolatileLocation();

    public bool LaunchAtLogin
    {
        get => _launchAtLogin;
        set
        {
            RunOnUiThread(() => SetLaunchAtLoginCore(value));
        }
    }

    public string MenuBarLabel
    {
        get
        {
            int? maxFiveHour = _snapshot.VisibleServices
                .Where(s => s.FiveHour is not null)
                .Select(s => (int?)s.FiveHour!.PercentInt)
                .Max();

            return maxFiveHour.HasValue ? $"{maxFiveHour.Value}%" : "--";
        }
    }

    public string TrayTooltipSummary
    {
        get
        {
            var visible = _snapshot.VisibleServices;
            if (visible.Count == 0)
            {
                return "AI Usage Widget";
            }

            var parts = new List<string>(visible.Count);
            foreach (var service in visible)
            {
                string shortName = service.Id switch
                {
                    ServiceId.Codex => "Codex",
                    ServiceId.ClaudeCode => "Claude",
                    ServiceId.Antigravity => "AGY",
                    _ => service.DisplayName
                };

                if (service.FiveHour is not null)
                {
                    parts.Add($"{shortName} {service.FiveHour.PercentInt}%");
                }
                else if (service.Weekly is not null)
                {
                    parts.Add($"{shortName} {service.Weekly.PercentInt}%");
                }
                else if (!string.IsNullOrEmpty(service.Status.BadgeText))
                {
                    parts.Add($"{shortName} {service.Status.BadgeText}");
                }
                else
                {
                    parts.Add($"{shortName} --");
                }
            }

            string summary = $"AI Usage: {string.Join(" / ", parts)}";
            // Windows NotifyIcon.Text limit is 63 characters (64 including null terminator).
            return summary.Length <= 63 ? summary : summary.Substring(0, 62) + "…";
        }
    }

    public UsageCoordinator(
        JsonSettingsStore? store = null,
        WebSessionManager? webSessionManager = null)
    {
        _dispatcher = Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
        _store = store ?? new JsonSettingsStore();
        _ownsWebSessionManager = webSessionManager is null;
        _webSessionManager = webSessionManager ?? new WebSessionManager();

        _settings = _store.LoadSettings();
        var loadedSnapshot = _store.LoadSnapshot()
            ?? UsageSnapshot.Empty(enabledServices: _settings.EnabledServices);
        _snapshot = loadedSnapshot.WithEnabledServices(_settings.EnabledServices);
        _launchAtLogin = StartupManager.IsLaunchAtLoginEnabled();

        _antigravityProvider = new AntigravityProvider(() => _settings.CustomAgyPath);
        _providers = new IUsageProvider[]
        {
            new CodexProvider(_webSessionManager, () => IsWebLoggedIn(ServiceId.Codex)),
            new ClaudeCodeProvider(_webSessionManager, () => IsWebLoggedIn(ServiceId.ClaudeCode)),
            _antigravityProvider
        };

        StartMonitoring();
    }

    public void StartMonitoring()
    {
        RunOnUiThread(() =>
        {
            if (_disposed || _monitoringStarted)
            {
                return;
            }

            _monitoringStarted = true;
            RestartRefreshTimerOnUiThread();

            _uiTickTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
            {
                Interval = TimeSpan.FromMinutes(1)
            };
            _uiTickTimer.Tick += OnUiTick;
            _uiTickTimer.Start();

            if (!_powerEventsSubscribed)
            {
                SystemEvents.PowerModeChanged += OnPowerModeChanged;
                _powerEventsSubscribed = true;
            }

            // Defer initial refresh to allow callers to wire up events immediately after construction.
            _dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                if (!_disposed)
                {
                    _ = RefreshNowAsync();
                }
            }));
        });
    }

    public bool IsServiceEnabled(ServiceId service)
    {
        return _settings.EnabledServices.Contains(service);
    }

    public void SetServiceEnabled(ServiceId service, bool enabled)
    {
        RunOnUiThread(() =>
        {
            if (_disposed)
            {
                return;
            }

            bool currentlyEnabled = _settings.EnabledServices.Contains(service);
            if (currentlyEnabled == enabled)
            {
                return;
            }

            var enabledSet = new HashSet<ServiceId>(_settings.EnabledServices);
            if (enabled)
            {
                enabledSet.Add(service);
            }
            else
            {
                enabledSet.Remove(service);
            }

            _settings.EnabledServices = ServiceIdExtensions.All
                .Where(id => enabledSet.Contains(id))
                .ToList();

            PersistSettingsOnUiThread();

            var updated = _snapshot.WithEnabledServices(_settings.EnabledServices);
            ApplyAndPersistSnapshotOnUiThread(updated);
            RaiseSettingsChanged();

            if (enabled)
            {
                var existing = _snapshot.Services.FirstOrDefault(s => s.Id == service);
                bool hasFreshOkData = false;
                if (existing is not null && existing.Status.IsOk)
                {
                    var staleThreshold = TimeSpan.FromMinutes(Math.Max(1, _settings.RefreshIntervalMinutes));
                    hasFreshOkData = (DateTimeOffset.UtcNow - existing.FetchedAt) < staleThreshold;
                }

                if (!hasFreshOkData)
                {
                    _ = RefreshNowAsync();
                }
            }
        });
    }

    public bool IsWebLoggedIn(ServiceId service)
    {
        return service switch
        {
            ServiceId.Codex => _settings.CodexWebLoggedIn,
            ServiceId.ClaudeCode => _settings.ClaudeWebLoggedIn,
            _ => false
        };
    }

    public void RequestLogin(ServiceId service)
    {
        RunOnUiThread(() =>
        {
            if (_disposed)
            {
                return;
            }

            if (service == ServiceId.Antigravity)
            {
                _antigravityProvider.LaunchAgyInPowerShell();
                return;
            }

            LoginWindowRequested?.Invoke(this, service);
        });
    }

    public async Task CompleteWebLoginAsync(ServiceId service)
    {
        if (_disposed)
        {
            return;
        }

        await RunOnUiThreadAsync(() =>
        {
            if (service == ServiceId.Codex)
            {
                _settings.CodexWebLoggedIn = true;
            }
            else if (service == ServiceId.ClaudeCode)
            {
                _settings.ClaudeWebLoggedIn = true;
            }

            PersistSettingsOnUiThread();
            RaiseSettingsChanged();
        }).ConfigureAwait(false);

        await _webSessionManager.ResetBackgroundSessionAsync(service).ConfigureAwait(false);
        // Trigger refresh asynchronously so the login window can close immediately
        // without waiting on slower providers such as agy.exe.
        _ = RefreshNowAsync();
    }

    public async Task LogoutAsync(ServiceId service)
    {
        if (_disposed)
        {
            return;
        }

        await RunOnUiThreadAsync(() =>
        {
            if (service == ServiceId.Codex)
            {
                _settings.CodexWebLoggedIn = false;
            }
            else if (service == ServiceId.ClaudeCode)
            {
                _settings.ClaudeWebLoggedIn = false;
            }

            PersistSettingsOnUiThread();
            RaiseSettingsChanged();
        }).ConfigureAwait(false);

        try
        {
            await _webSessionManager.ClearCookiesForServiceAsync(service).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            RunOnUiThread(() => LastErrorMessage = $"ログアウトエラー: {ex.Message}");
        }

        await RefreshNowAsync().ConfigureAwait(false);
    }

    public void SetRefreshIntervalMinutes(int minutes)
    {
        int clamped = Math.Max(1, minutes);
        RunOnUiThread(() =>
        {
            if (_disposed || _settings.RefreshIntervalMinutes == clamped)
            {
                return;
            }

            _settings.RefreshIntervalMinutes = clamped;
            PersistSettingsOnUiThread();
            RestartRefreshTimerOnUiThread();
            RaiseSettingsChanged();
        });
    }

    public void SetCustomAgyPath(string path)
    {
        string normalized = path?.Trim() ?? string.Empty;
        RunOnUiThread(() =>
        {
            if (_disposed || string.Equals(_settings.CustomAgyPath, normalized, StringComparison.Ordinal))
            {
                return;
            }

            _settings.CustomAgyPath = normalized;
            PersistSettingsOnUiThread();
            RaiseSettingsChanged();
        });
    }

    public void SetWidgetSize(WidgetSizePreset size)
    {
        RunOnUiThread(() =>
        {
            if (_disposed || _settings.WidgetSize == size)
            {
                return;
            }

            _settings.WidgetSize = size;
            PersistSettingsOnUiThread();
            RaiseSettingsChanged();
        });
    }

    public void SetPositionMode(WidgetPositionMode mode)
    {
        RunOnUiThread(() =>
        {
            if (_disposed || _settings.PositionMode == mode)
            {
                return;
            }

            _settings.PositionMode = mode;
            PersistSettingsOnUiThread();
            RaiseSettingsChanged();
        });
    }

    public void SetThemeMode(WidgetThemeMode mode)
    {
        RunOnUiThread(() =>
        {
            if (_disposed || _settings.ThemeMode == mode)
            {
                return;
            }

            _settings.ThemeMode = mode;
            PersistSettingsOnUiThread();
            RaiseSettingsChanged();
        });
    }

    public void SetPositionLocked(bool locked)
    {
        RunOnUiThread(() =>
        {
            if (_disposed || _settings.IsPositionLocked == locked)
            {
                return;
            }

            _settings.IsPositionLocked = locked;
            PersistSettingsOnUiThread();
            RaiseSettingsChanged();
        });
    }

    public void SetWidgetVisible(bool visible)
    {
        RunOnUiThread(() =>
        {
            if (_disposed || _settings.IsWidgetVisible == visible)
            {
                return;
            }

            _settings.IsWidgetVisible = visible;
            PersistSettingsOnUiThread();
            RaiseSettingsChanged();
        });
    }

    public void SaveWidgetPosition(double left, double top)
    {
        if (!double.IsFinite(left) || !double.IsFinite(top))
        {
            return;
        }

        RunOnUiThread(() =>
        {
            if (_disposed)
            {
                return;
            }

            _settings.WidgetLeft = left;
            _settings.WidgetTop = top;
            PersistSettingsOnUiThread();
            RaisePropertyChanged(nameof(Settings));
        });
    }

    public void ResetWidgetPosition()
    {
        RunOnUiThread(() =>
        {
            if (_disposed)
            {
                return;
            }

            _settings.WidgetLeft = null;
            _settings.WidgetTop = null;
            PersistSettingsOnUiThread();
            RaiseSettingsChanged();
        });
    }

    public async Task RefreshNowAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            return;
        }

        bool shouldStart = await RunOnUiThreadAsync(() =>
        {
            if (_disposed)
            {
                return false;
            }

            if (_isRefreshing)
            {
                _needsAnotherRefresh = true;
                return false;
            }

            IsRefreshing = true;
            return true;
        }).ConfigureAwait(false);

        if (!shouldStart)
        {
            return;
        }

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            _disposeCts?.Token ?? CancellationToken.None);

        try
        {
            bool runAgain;
            do
            {
                await RunOnUiThreadAsync(() => _needsAnotherRefresh = false).ConfigureAwait(false);
                await PerformRefreshPassAsync(linkedCts.Token).ConfigureAwait(false);
                runAgain = await RunOnUiThreadAsync(() => _needsAnotherRefresh && !_disposed).ConfigureAwait(false);
            }
            while (runAgain && !linkedCts.Token.IsCancellationRequested);
        }
        catch (OperationCanceledException)
        {
            // Ignore cancellation during shutdown or caller cancel.
        }
        finally
        {
            if (!_disposed)
            {
                RunOnUiThread(() => IsRefreshing = false);
            }
        }
    }

    private async Task PerformRefreshPassAsync(CancellationToken cancellationToken)
    {
        var (activeProviders, currentById, orderedEnabled) = await RunOnUiThreadAsync(() =>
        {
            var enabledSet = new HashSet<ServiceId>(_settings.EnabledServices);
            var active = _providers.Where(p => enabledSet.Contains(p.ServiceId)).ToList();
            var map = _snapshot.Services.ToDictionary(s => s.Id, s => s);
            var ordered = ServiceIdExtensions.All.Where(id => enabledSet.Contains(id)).ToArray();
            return (active, map, ordered);
        }).ConfigureAwait(false);

        if (activeProviders.Count == 0)
        {
            var orderedServices = ServiceIdExtensions.All
                .Select(id => currentById.TryGetValue(id, out var existing)
                    ? existing
                    : ServiceUsage.Unavailable(id, "表示するサービスがありません"))
                .ToArray();

            var updated = new UsageSnapshot(DateTimeOffset.UtcNow, orderedServices, orderedEnabled);
            await RunOnUiThreadAsync(() => ApplyAndPersistSnapshotOnUiThread(updated)).ConfigureAwait(false);
            return;
        }

        var pendingTasks = activeProviders
            .Select(provider => SafeFetchProviderAsync(provider, cancellationToken))
            .ToList();

        // Persist and notify incrementally as each provider completes so a slow provider
        // (such as agy.exe) never blocks fast providers from updating the widget.
        while (pendingTasks.Count > 0)
        {
            var finished = await Task.WhenAny(pendingTasks).ConfigureAwait(false);
            pendingTasks.Remove(finished);

            ServiceUsage fresh = await finished.ConfigureAwait(false);
            if (_disposed || cancellationToken.IsCancellationRequested)
            {
                return;
            }

            await RunOnUiThreadAsync(() =>
            {
                if (_disposed)
                {
                    return;
                }

                ServiceUsage merged;
                if (!fresh.Status.IsOk
                    && fresh.FiveHour is null
                    && fresh.Weekly is null
                    && currentById.TryGetValue(fresh.Id, out var prev)
                    && (prev.FiveHour is not null || prev.Weekly is not null))
                {
                    merged = new ServiceUsage(
                        Id: fresh.Id,
                        DisplayName: fresh.DisplayName,
                        FetchedAt: prev.FetchedAt,
                        FiveHour: prev.FiveHour,
                        Weekly: prev.Weekly,
                        Status: fresh.Status);
                }
                else
                {
                    merged = fresh;
                }

                currentById[fresh.Id] = merged;

                var currentEnabledSet = new HashSet<ServiceId>(_settings.EnabledServices);
                var currentOrderedEnabled = ServiceIdExtensions.All
                    .Where(id => currentEnabledSet.Contains(id))
                    .ToArray();

                var orderedServices = ServiceIdExtensions.All
                    .Select(id => currentById.TryGetValue(id, out var existing)
                        ? existing
                        : ServiceUsage.Unavailable(id, "取得中…"))
                    .ToArray();

                var updated = new UsageSnapshot(DateTimeOffset.UtcNow, orderedServices, currentOrderedEnabled);
                ApplyAndPersistSnapshotOnUiThread(updated);
            }).ConfigureAwait(false);
        }
    }

    private static async Task<ServiceUsage> SafeFetchProviderAsync(
        IUsageProvider provider,
        CancellationToken cancellationToken)
    {
        try
        {
            return await provider.FetchUsageAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return ServiceUsage.Unavailable(
                provider.ServiceId,
                $"取得エラー: {ex.Message}",
                DateTimeOffset.UtcNow);
        }
    }

    private void ApplyAndPersistSnapshotOnUiThread(UsageSnapshot updated)
    {
        _snapshot = updated;

        try
        {
            _store.SaveSnapshot(updated);
            LastErrorMessage = null;
        }
        catch (Exception ex)
        {
            LastErrorMessage = $"データ保存エラー: {ex.Message}";
        }

        RaisePropertyChanged(nameof(Snapshot));
        RaisePropertyChanged(nameof(MenuBarLabel));
        RaisePropertyChanged(nameof(TrayTooltipSummary));
        SnapshotUpdated?.Invoke(this, EventArgs.Empty);
    }

    private void PersistSettingsOnUiThread()
    {
        try
        {
            _store.SaveSettings(_settings);
            LastErrorMessage = null;
        }
        catch (Exception ex)
        {
            LastErrorMessage = $"設定保存エラー: {ex.Message}";
        }
    }

    private void SetLaunchAtLoginCore(bool enabled)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            StartupManager.SetLaunchAtLogin(enabled);
            _launchAtLogin = StartupManager.IsLaunchAtLoginEnabled();
            LastErrorMessage = null;
        }
        catch (Exception ex)
        {
            _launchAtLogin = StartupManager.IsLaunchAtLoginEnabled();
            LastErrorMessage = $"自動起動設定エラー: {ex.Message}";
        }

        RaisePropertyChanged(nameof(LaunchAtLogin));
        RaiseSettingsChanged();
    }

    private void RestartRefreshTimerOnUiThread()
    {
        if (_refreshTimer != null)
        {
            _refreshTimer.Stop();
            _refreshTimer.Tick -= OnRefreshTimerTick;
        }

        int intervalMinutes = Math.Max(1, _settings.RefreshIntervalMinutes);
        _refreshTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
        {
            Interval = TimeSpan.FromMinutes(intervalMinutes)
        };
        _refreshTimer.Tick += OnRefreshTimerTick;
        _refreshTimer.Start();
    }

    private void OnRefreshTimerTick(object? sender, EventArgs e)
    {
        if (!_disposed)
        {
            _ = RefreshNowAsync();
        }
    }

    private void OnUiTick(object? sender, EventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        RaisePropertyChanged(nameof(Snapshot));
        RaisePropertyChanged(nameof(MenuBarLabel));
        RaisePropertyChanged(nameof(TrayTooltipSummary));
        SnapshotUpdated?.Invoke(this, EventArgs.Empty);
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode != PowerModes.Resume || _disposed)
        {
            return;
        }

        RunOnUiThread(() =>
        {
            if (!_disposed)
            {
                _ = RefreshNowAsync();
            }
        });
    }

    private void RaiseSettingsChanged()
    {
        RaisePropertyChanged(nameof(Settings));
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RaisePropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    private void RunOnUiThread(Action action)
    {
        if (_dispatcher.CheckAccess())
        {
            action();
            return;
        }

        if (_dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished)
        {
            return;
        }

        _dispatcher.BeginInvoke(action);
    }

    private Task RunOnUiThreadAsync(Action action)
    {
        if (_dispatcher.CheckAccess())
        {
            action();
            return Task.CompletedTask;
        }

        if (_dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished)
        {
            return Task.CompletedTask;
        }

        return _dispatcher.InvokeAsync(action).Task;
    }

    private Task<T> RunOnUiThreadAsync<T>(Func<T> func)
    {
        if (_dispatcher.CheckAccess())
        {
            return Task.FromResult(func());
        }

        if (_dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished)
        {
            return Task.FromResult(default(T)!);
        }

        return _dispatcher.InvokeAsync(func).Task;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;

        try
        {
            _disposeCts?.Cancel();
        }
        catch
        {
            // Ignore cancellation errors.
        }
        _disposeCts?.Dispose();
        _disposeCts = null;

        if (_powerEventsSubscribed)
        {
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            _powerEventsSubscribed = false;
        }

        void StopTimersOnUiThread()
        {
            if (_refreshTimer != null)
            {
                _refreshTimer.Stop();
                _refreshTimer.Tick -= OnRefreshTimerTick;
                _refreshTimer = null;
            }

            if (_uiTickTimer != null)
            {
                _uiTickTimer.Stop();
                _uiTickTimer.Tick -= OnUiTick;
                _uiTickTimer = null;
            }
        }

        if (_dispatcher.CheckAccess())
        {
            StopTimersOnUiThread();
        }
        else if (!_dispatcher.HasShutdownStarted && !_dispatcher.HasShutdownFinished)
        {
            try
            {
                _dispatcher.Invoke(StopTimersOnUiThread);
            }
            catch
            {
                // Ignore if dispatcher is shutting down.
            }
        }

        if (_ownsWebSessionManager)
        {
            _webSessionManager.Dispose();
        }
    }
}
