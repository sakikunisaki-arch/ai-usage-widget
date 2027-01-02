using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Resources;
using System.Windows.Threading;
using AIUsageWidget.Core.Models;
using AIUsageWidget.Win.Services;
using AIUsageWidget.Win.Theme;
using AIUsageWidget.Win.Views;
using Microsoft.Win32;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace AIUsageWidget.Win
{
    public partial class App : Application
    {
        private const string SingleInstanceMutexName = @"Local\AIUsageWidget_Win_SingleInstance";

        private Mutex? _singleInstanceMutex;
        private WebSessionManager? _webSessionManager;
        private UsageCoordinator? _coordinator;
        private DesktopWidgetWindow? _widgetWindow;
        private TrayPopoverWindow? _popoverWindow;
        private WebLoginWindow? _activeLoginWindow;

        private Forms.NotifyIcon? _notifyIcon;
        private Forms.ContextMenuStrip? _trayMenu;
        private Forms.ToolStripMenuItem? _toggleWidgetMenuItem;
        private Drawing.Icon? _trayIcon;
        private bool _ownsTrayIcon;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            _singleInstanceMutex = new Mutex(
                initiallyOwned: true,
                name: SingleInstanceMutexName,
                out bool createdNew);

            if (!createdNew)
            {
                _singleInstanceMutex.Dispose();
                _singleInstanceMutex = null;
                Shutdown(0);
                return;
            }

            DispatcherUnhandledException += OnDispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
            TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

            try
            {
                _webSessionManager = new WebSessionManager();
                _coordinator = new UsageCoordinator(webSessionManager: _webSessionManager);

                bool initialDark = ThemeManager.ResolveIsDark(_coordinator.Settings.ThemeMode);
                ThemeManager.ApplyTheme(Resources, initialDark, acrylicActive: false);

                _coordinator.LoginWindowRequested += OnLoginWindowRequested;
                _coordinator.SnapshotUpdated += OnCoordinatorStateChanged;
                _coordinator.SettingsChanged += OnCoordinatorStateChanged;
                SystemEvents.UserPreferenceChanged += OnSystemUserPreferenceChanged;

                _widgetWindow = new DesktopWidgetWindow(_coordinator);
                _widgetWindow.OpenSettingsRequested += (_, _) => ShowTrayPopover();
                _widgetWindow.ExitRequested += (_, _) => Shutdown();

                _popoverWindow = new TrayPopoverWindow(_coordinator);
                _popoverWindow.ExitRequested += (_, _) => Shutdown();

                InitializeTrayIcon();

                if (_coordinator.Settings.IsWidgetVisible)
                {
                    _widgetWindow.Show();
                }

                _coordinator.StartMonitoring();
            }
            catch (Exception ex)
            {
                LogException("OnStartup", ex);
                MessageBox.Show(
                    $"AI Usage Widget の起動中にエラーが発生しました:\n{ex.Message}",
                    "AI Usage Widget",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                Shutdown(1);
            }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            SystemEvents.UserPreferenceChanged -= OnSystemUserPreferenceChanged;
            DispatcherUnhandledException -= OnDispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException -= OnDomainUnhandledException;
            TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;

            if (_coordinator is not null)
            {
                _coordinator.LoginWindowRequested -= OnLoginWindowRequested;
                _coordinator.SnapshotUpdated -= OnCoordinatorStateChanged;
                _coordinator.SettingsChanged -= OnCoordinatorStateChanged;
            }

            CloseWindowSafely(_activeLoginWindow);
            _activeLoginWindow = null;

            CloseWindowSafely(_popoverWindow);
            _popoverWindow = null;

            CloseWindowSafely(_widgetWindow);
            _widgetWindow = null;

            if (_notifyIcon is not null)
            {
                try
                {
                    _notifyIcon.Visible = false;
                    _notifyIcon.Dispose();
                }
                catch
                {
                    // Ignore teardown errors.
                }

                _notifyIcon = null;
            }

            _trayMenu?.Dispose();
            _trayMenu = null;
            _toggleWidgetMenuItem = null;

            if (_ownsTrayIcon)
            {
                _trayIcon?.Dispose();
            }

            _trayIcon = null;

            try
            {
                _coordinator?.Dispose();
            }
            catch
            {
                // Ignore teardown errors.
            }

            _coordinator = null;

            try
            {
                _webSessionManager?.Dispose();
            }
            catch
            {
                // Ignore teardown errors.
            }

            _webSessionManager = null;

            if (_singleInstanceMutex is not null)
            {
                try
                {
                    _singleInstanceMutex.ReleaseMutex();
                }
                catch
                {
                    // Ignore if mutex was not owned.
                }

                _singleInstanceMutex.Dispose();
                _singleInstanceMutex = null;
            }

            base.OnExit(e);
        }

        private void InitializeTrayIcon()
        {
            _trayIcon = LoadTrayIcon(out _ownsTrayIcon);

            _trayMenu = new Forms.ContextMenuStrip();
            _trayMenu.Opening += (_, _) =>
            {
                if (_toggleWidgetMenuItem is not null && _coordinator is not null)
                {
                    _toggleWidgetMenuItem.Text = _coordinator.Settings.IsWidgetVisible
                        ? "ウィジェットを隠す"
                        : "ウィジェットを表示";
                }
            };

            var openSettingsItem = new Forms.ToolStripMenuItem("設定を開く");
            openSettingsItem.Click += (_, _) => Dispatcher.BeginInvoke(ShowTrayPopover);

            var refreshItem = new Forms.ToolStripMenuItem("今すぐ更新");
            refreshItem.Click += (_, _) =>
            {
                if (_coordinator is not null)
                {
                    _ = _coordinator.RefreshNowAsync();
                }
            };

            _toggleWidgetMenuItem = new Forms.ToolStripMenuItem("ウィジェットを隠す");
            _toggleWidgetMenuItem.Click += (_, _) => Dispatcher.BeginInvoke(() =>
            {
                if (_coordinator is not null)
                {
                    _coordinator.SetWidgetVisible(!_coordinator.Settings.IsWidgetVisible);
                }
            });

            var resetPositionItem = new Forms.ToolStripMenuItem("位置をリセット");
            resetPositionItem.Click += (_, _) => Dispatcher.BeginInvoke(() =>
            {
                _coordinator?.ResetWidgetPosition();
                _widgetWindow?.RestoreOrResetPosition();
            });

            var exitItem = new Forms.ToolStripMenuItem("終了");
            exitItem.Click += (_, _) => Dispatcher.BeginInvoke(() => Shutdown());

            _trayMenu.Items.Add(openSettingsItem);
            _trayMenu.Items.Add(refreshItem);
            _trayMenu.Items.Add(_toggleWidgetMenuItem);
            _trayMenu.Items.Add(resetPositionItem);
            _trayMenu.Items.Add(new Forms.ToolStripSeparator());
            _trayMenu.Items.Add(exitItem);

            _notifyIcon = new Forms.NotifyIcon
            {
                Icon = _trayIcon,
                Text = FormatTrayTooltip(_coordinator?.TrayTooltipSummary),
                ContextMenuStrip = _trayMenu,
                Visible = true,
            };

            _notifyIcon.MouseClick += (_, args) =>
            {
                if (args.Button == Forms.MouseButtons.Left)
                {
                    Dispatcher.BeginInvoke(ToggleTrayPopover);
                }
            };
        }

        private Drawing.Icon LoadTrayIcon(out bool ownsIcon)
        {
            try
            {
                StreamResourceInfo? resourceInfo = GetResourceStream(
                    new Uri("pack://application:,,,/Assets/AppIcon.ico", UriKind.Absolute));
                if (resourceInfo?.Stream is not null)
                {
                    using Stream stream = resourceInfo.Stream;
                    ownsIcon = true;
                    return new Drawing.Icon(stream);
                }
            }
            catch (Exception ex)
            {
                LogException("LoadTrayIcon", ex);
            }

            ownsIcon = false;
            return Drawing.SystemIcons.Application;
        }

        private void ToggleTrayPopover()
        {
            if (_popoverWindow is null)
            {
                return;
            }

            if (_popoverWindow.IsVisible)
            {
                _popoverWindow.Hide();
                return;
            }

            if (_popoverWindow.WasRecentlyDeactivated())
            {
                return;
            }

            _popoverWindow.ShowNearTray();
        }

        private void ShowTrayPopover()
        {
            _popoverWindow?.ShowNearTray();
        }

        private void OnCoordinatorStateChanged(object? sender, EventArgs e)
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (_notifyIcon is not null && _coordinator is not null)
                {
                    _notifyIcon.Text = FormatTrayTooltip(_coordinator.TrayTooltipSummary);
                }
            });
        }

        private void OnLoginWindowRequested(object? sender, ServiceId serviceId)
        {
            if (serviceId == ServiceId.Antigravity || _coordinator is null || _webSessionManager is null)
            {
                return;
            }

            Dispatcher.BeginInvoke(() =>
            {
                if (_activeLoginWindow is not null)
                {
                    try
                    {
                        _activeLoginWindow.Close();
                    }
                    catch
                    {
                        // Ignore close errors.
                    }

                    _activeLoginWindow = null;
                }

                if (_popoverWindow is not null)
                {
                    _popoverWindow.SuppressAutoHide = true;
                }

                var loginWindow = new WebLoginWindow(serviceId, _coordinator, _webSessionManager);
                loginWindow.Closed += (_, _) =>
                {
                    if (ReferenceEquals(_activeLoginWindow, loginWindow))
                    {
                        _activeLoginWindow = null;
                    }

                    if (_popoverWindow is not null)
                    {
                        _popoverWindow.SuppressAutoHide = false;
                    }
                };

                _activeLoginWindow = loginWindow;
                loginWindow.Show();
                loginWindow.Activate();
            });
        }

        private void OnSystemUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (_coordinator is null || _coordinator.Settings.ThemeMode != WidgetThemeMode.System)
            {
                return;
            }

            Dispatcher.BeginInvoke(() =>
            {
                if (_coordinator is null || _coordinator.Settings.ThemeMode != WidgetThemeMode.System)
                {
                    return;
                }

                bool isDark = ThemeManager.ResolveIsDark(WidgetThemeMode.System);
                bool acrylicActive = _widgetWindow?.IsAcrylicApplied ?? false;
                ThemeManager.ApplyTheme(Resources, isDark, acrylicActive);
                _widgetWindow?.ApplyThemeAndBackdrop();
                _popoverWindow?.ApplyTheme();
            });
        }

        private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            LogException("DispatcherUnhandledException", e.Exception);
            e.Handled = true;
        }

        private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            LogException("AppDomain.UnhandledException", e.ExceptionObject as Exception);
        }

        private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
        {
            LogException("TaskScheduler.UnobservedTaskException", e.Exception);
            e.SetObserved();
        }

        private static string FormatTrayTooltip(string? label)
        {
            string text = string.IsNullOrWhiteSpace(label) ? "AI Usage Widget" : label.Trim();
            const int maxLength = 63;
            return text.Length <= maxLength ? text : text[..(maxLength - 1)] + "…";
        }

        private static void CloseWindowSafely(Window? window)
        {
            if (window is null)
            {
                return;
            }

            try
            {
                window.Close();
            }
            catch
            {
                // Ignore window close errors during shutdown.
            }
        }

        private static void LogException(string source, Exception? ex)
        {
            try
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "AIUsageWidget");
                Directory.CreateDirectory(dir);
                string logPath = Path.Combine(dir, "error.log");
                string entry = $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}] [{source}] {ex?.ToString() ?? "(null)"}{Environment.NewLine}{Environment.NewLine}";
                File.AppendAllText(logPath, entry);
            }
            catch
            {
                // Never throw from error logger.
            }
        }
    }
}
