using System;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using AIUsageWidget.Core.Models;
using AIUsageWidget.Core.Parsing;
using AIUsageWidget.Win.Native;
using AIUsageWidget.Win.Services;
using AIUsageWidget.Win.Theme;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace AIUsageWidget.Win.Views
{
    public partial class TrayPopoverWindow : Window
    {
        private readonly UsageCoordinator _coordinator;
        private bool _isSourceInitialized;
        private bool _isSyncingUi;
        private DateTime _lastDeactivatedUtc = DateTime.MinValue;

        public bool SuppressAutoHide { get; set; }

        public event EventHandler? ExitRequested;

        public TrayPopoverWindow(UsageCoordinator coordinator)
        {
            _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));

            InitializeComponent();

            _coordinator.SnapshotUpdated += OnCoordinatorUpdated;
            _coordinator.SettingsChanged += OnCoordinatorUpdated;
            _coordinator.PropertyChanged += OnCoordinatorPropertyChanged;

            SourceInitialized += OnWindowSourceInitialized;
            SizeChanged += OnWindowSizeChanged;
            Deactivated += OnWindowDeactivated;
            Closed += OnWindowClosed;

            SyncFromCoordinator();
        }

        public bool WasRecentlyDeactivated()
        {
            return (DateTime.UtcNow - _lastDeactivatedUtc).TotalMilliseconds < 250;
        }

        public void ShowNearTray()
        {
            SyncFromCoordinator();

            if (!IsVisible)
            {
                Show();
            }

            UpdateLayout();
            PositionNearTray();
            Activate();
        }

        public void ApplyTheme()
        {
            bool isDark = ThemeManager.ResolveIsDark(_coordinator.Settings.ThemeMode);
            bool acrylicApplied = DesktopWindowInterop.IsWindows11_22H2OrGreater();
            if (_isSourceInitialized)
            {
                acrylicApplied = DesktopWindowInterop.ApplyBackdropAndTheme(this, isDark, useAcrylic: true);
                PopoverBorder.CornerRadius = DesktopWindowInterop.IsWindows11OrGreater()
                    ? new CornerRadius(8)
                    : new CornerRadius(0);
            }

            if (Application.Current is not null)
            {
                ThemeManager.ApplyTheme(Application.Current.Resources, isDark, acrylicApplied);
            }
        }

        private void OnWindowSourceInitialized(object? sender, EventArgs e)
        {
            _isSourceInitialized = true;
            ApplyTheme();
            PositionNearTray();
        }

        private void OnWindowSizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (IsVisible)
            {
                PositionNearTray();
            }
        }

        private void OnWindowDeactivated(object? sender, EventArgs e)
        {
            if (SuppressAutoHide || !IsVisible)
            {
                return;
            }

            _lastDeactivatedUtc = DateTime.UtcNow;
            Hide();
        }

        private void OnWindowClosed(object? sender, EventArgs e)
        {
            _coordinator.SnapshotUpdated -= OnCoordinatorUpdated;
            _coordinator.SettingsChanged -= OnCoordinatorUpdated;
            _coordinator.PropertyChanged -= OnCoordinatorPropertyChanged;
        }

        private void OnCoordinatorUpdated(object? sender, EventArgs e)
        {
            Dispatcher.BeginInvoke(() =>
            {
                ApplyTheme();
                SyncFromCoordinator();
            });
        }

        private void OnCoordinatorPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            Dispatcher.BeginInvoke(SyncFromCoordinator);
        }

        private void SyncFromCoordinator()
        {
            _isSyncingUi = true;
            try
            {
                UsageSnapshot snapshot = _coordinator.Snapshot;
                AppSettings settings = _coordinator.Settings;

                UpdatedAtText.Text = $"更新: {UsageDateFormatting.ElapsedString(snapshot.UpdatedAt)}";
                RefreshButton.IsEnabled = !_coordinator.IsRefreshing;

                RenderServices(snapshot);

                if (!string.IsNullOrWhiteSpace(_coordinator.LastErrorMessage))
                {
                    ErrorMessageText.Text = _coordinator.LastErrorMessage;
                    ErrorMessageText.Visibility = Visibility.Visible;
                }
                else
                {
                    ErrorMessageText.Text = string.Empty;
                    ErrorMessageText.Visibility = Visibility.Collapsed;
                }

                VolatileLocationBanner.Visibility =
                    _coordinator.IsRunningFromVolatileLocation && _coordinator.LaunchAtLogin
                        ? Visibility.Visible
                        : Visibility.Collapsed;

                SizeSmallRadio.IsChecked = settings.WidgetSize == WidgetSizePreset.Small;
                SizeMediumRadio.IsChecked = settings.WidgetSize == WidgetSizePreset.Medium;
                SizeLargeRadio.IsChecked = settings.WidgetSize == WidgetSizePreset.Large;

                PosDesktopBottomRadio.IsChecked = settings.PositionMode == WidgetPositionMode.DesktopBottom;
                PosAlwaysOnTopRadio.IsChecked = settings.PositionMode == WidgetPositionMode.AlwaysOnTop;

                ThemeSystemRadio.IsChecked = settings.ThemeMode == WidgetThemeMode.System;
                ThemeDarkRadio.IsChecked = settings.ThemeMode == WidgetThemeMode.Dark;
                ThemeLightRadio.IsChecked = settings.ThemeMode == WidgetThemeMode.Light;

                Interval5Radio.IsChecked = settings.RefreshIntervalMinutes == 5;
                Interval10Radio.IsChecked = settings.RefreshIntervalMinutes == 10;
                Interval15Radio.IsChecked = settings.RefreshIntervalMinutes == 15;

                bool agyEnabled = _coordinator.IsServiceEnabled(ServiceId.Antigravity);
                AgyPathPanel.Visibility = agyEnabled ? Visibility.Visible : Visibility.Collapsed;
                if (!AgyPathTextBox.IsKeyboardFocused)
                {
                    AgyPathTextBox.Text = settings.CustomAgyPath ?? string.Empty;
                }

                WidgetVisibleCheckBox.IsChecked = settings.IsWidgetVisible;
                LockPositionCheckBox.IsChecked = settings.IsPositionLocked;
                LaunchAtLoginCheckBox.IsChecked = _coordinator.LaunchAtLogin;
            }
            finally
            {
                _isSyncingUi = false;
            }
        }

        private void RenderServices(UsageSnapshot snapshot)
        {
            ServicesStack.Children.Clear();

            var allServices = ServiceIdExtensions.All;
            for (int i = 0; i < allServices.Length; i++)
            {
                ServiceId serviceId = allServices[i];
                UIElement section = BuildServiceSection(serviceId, snapshot);
                if (i > 0 && section is FrameworkElement fe)
                {
                    fe.Margin = new Thickness(0, 8, 0, 0);
                }

                ServicesStack.Children.Add(section);
            }
        }

        private UIElement BuildServiceSection(ServiceId serviceId, UsageSnapshot snapshot)
        {
            bool isEnabled = _coordinator.IsServiceEnabled(serviceId);
            ServiceUsage service = snapshot.Services.FirstOrDefault(s => s.Id == serviceId)
                ?? ServiceUsage.Unavailable(serviceId, "取得待ち");

            var toggle = new CheckBox
            {
                IsChecked = isEnabled,
                ToolTip = $"{serviceId.GetDisplayName()} の表示を切り替え",
                VerticalAlignment = VerticalAlignment.Center,
            };
            toggle.SetResourceReference(FrameworkElement.StyleProperty, "MiniToggleSwitchStyle");
            toggle.Click += (_, _) =>
            {
                if (_isSyncingUi)
                {
                    return;
                }

                _coordinator.SetServiceEnabled(serviceId, toggle.IsChecked == true);
            };

            if (!isEnabled)
            {
                var disabledGrid = new Grid { Margin = new Thickness(0, 1, 0, 1) };
                disabledGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                disabledGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                disabledGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                toggle.Margin = new Thickness(0, 0, 8, 0);
                Grid.SetColumn(toggle, 0);
                disabledGrid.Children.Add(toggle);

                var mutedName = CreateText(serviceId.GetDisplayName(), 12.5, FontWeights.Normal, "SecondaryTextBrush", isMono: false);
                mutedName.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(mutedName, 1);
                disabledGrid.Children.Add(mutedName);

                var hiddenLabel = CreateText("非表示", 10.5, FontWeights.Normal, "TertiaryTextBrush", isMono: false);
                hiddenLabel.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(hiddenLabel, 2);
                disabledGrid.Children.Add(hiddenLabel);

                return disabledGrid;
            }

            var panel = new StackPanel
            {
                Orientation = Orientation.Vertical,
                Margin = new Thickness(0, 1, 0, 1),
            };

            // Top row
            var topGrid = new Grid();
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            toggle.Margin = new Thickness(0, 0, 7, 0);
            Grid.SetColumn(toggle, 0);
            topGrid.Children.Add(toggle);

            var dot = new Ellipse
            {
                Width = 7,
                Height = 7,
                Fill = ThemeManager.CreateBrandBrush(serviceId.GetBrandHexColor()),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0),
            };
            Grid.SetColumn(dot, 1);
            topGrid.Children.Add(dot);

            var nameText = CreateText(service.DisplayName, 12.5, FontWeights.SemiBold, "PrimaryTextBrush", isMono: false);
            nameText.VerticalAlignment = VerticalAlignment.Center;
            nameText.TextTrimming = TextTrimming.CharacterEllipsis;
            Grid.SetColumn(nameText, 2);
            topGrid.Children.Add(nameText);

            var actionsPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0),
            };

            if (!string.IsNullOrWhiteSpace(service.Status.BadgeText))
            {
                var badgeText = CreateText(service.Status.BadgeText!, 9.5, FontWeights.Medium, "BadgeForegroundBrush", isMono: false);
                var badge = new Border
                {
                    CornerRadius = new CornerRadius(999),
                    Padding = new Thickness(6, 1.5, 6, 1.5),
                    Margin = new Thickness(0, 0, 5, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = badgeText,
                };
                badge.SetResourceReference(Border.BackgroundProperty, "BadgeBackgroundBrush");
                actionsPanel.Children.Add(badge);
            }

            if (serviceId == ServiceId.Antigravity)
            {
                var cliButton = new Button
                {
                    Content = "CLI起動",
                    ToolTip = "ターミナルで agy を開いてログイン",
                    FontSize = 10.5,
                    Padding = new Thickness(7, 2.5, 7, 2.5),
                };
                cliButton.SetResourceReference(FrameworkElement.StyleProperty, "SecondaryButtonStyle");
                cliButton.Click += (_, _) => _coordinator.RequestLogin(ServiceId.Antigravity);
                actionsPanel.Children.Add(cliButton);
            }
            else
            {
                bool loggedIn = _coordinator.IsWebLoggedIn(serviceId);
                var loginButton = new Button
                {
                    Content = loggedIn ? "再ログイン" : "ログイン",
                    FontSize = 10.5,
                    Padding = new Thickness(8, 2.5, 8, 2.5),
                };
                loginButton.SetResourceReference(FrameworkElement.StyleProperty, "PrimaryAccentButtonStyle");
                loginButton.Click += (_, _) => _coordinator.RequestLogin(serviceId);
                actionsPanel.Children.Add(loginButton);

                if (loggedIn)
                {
                    var logoutButton = new Button
                    {
                        ToolTip = "ログアウト",
                        Margin = new Thickness(3, 0, 0, 0),
                        Padding = new Thickness(4, 3, 4, 3),
                        Content = new Path
                        {
                            Data = Geometry.Parse("M5,1 H1.5 V11 H5 M8.5,3.2 L11.3,6 L8.5,8.8 M4.5,6 H11"),
                            StrokeThickness = 1.3,
                            StrokeStartLineCap = PenLineCap.Round,
                            StrokeEndLineCap = PenLineCap.Round,
                            Width = 11,
                            Height = 11,
                            Stretch = Stretch.Uniform,
                        },
                    };
                    if (logoutButton.Content is Path logoutPath)
                    {
                        logoutPath.SetResourceReference(Shape.StrokeProperty, "SecondaryTextBrush");
                    }

                    logoutButton.SetResourceReference(FrameworkElement.StyleProperty, "IconButtonStyle");
                    logoutButton.Click += async (_, _) =>
                    {
                        try
                        {
                            await _coordinator.LogoutAsync(serviceId);
                        }
                        catch
                        {
                            // Errors are surfaced via coordinator state.
                        }
                    };
                    actionsPanel.Children.Add(logoutButton);
                }
            }

            Grid.SetColumn(actionsPanel, 3);
            topGrid.Children.Add(actionsPanel);
            panel.Children.Add(topGrid);

            string brandHex = serviceId.GetBrandHexColor();
            if (service.FiveHour is not null)
            {
                panel.Children.Add(BuildMiniWindowRow(service.FiveHour, brandHex));
            }

            if (service.Weekly is not null)
            {
                panel.Children.Add(BuildMiniWindowRow(service.Weekly, brandHex));
            }

            if (!string.IsNullOrWhiteSpace(service.Status.DetailMessage))
            {
                var detail = CreateText(service.Status.DetailMessage!, 10.5, FontWeights.Normal, "SecondaryTextBrush", isMono: false);
                detail.TextWrapping = TextWrapping.Wrap;
                detail.MaxHeight = 32;
                detail.TextTrimming = TextTrimming.CharacterEllipsis;
                detail.Margin = new Thickness(0, 3, 0, 0);
                panel.Children.Add(detail);
            }

            return panel;
        }

        private static UIElement BuildMiniWindowRow(UsageWindow window, string brandHex)
        {
            var grid = new Grid { Margin = new Thickness(0, 4, 0, 0) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });

            var label = CreateText(window.Label, 10, FontWeights.Medium, "SecondaryTextBrush", isMono: true);
            label.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(label, 0);
            grid.Children.Add(label);

            var bar = new UsageBarControl
            {
                Utilization = window.ClampedUtilization,
                AccentHex = brandHex,
                BarHeight = 5,
                Margin = new Thickness(4, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(bar, 1);
            grid.Children.Add(bar);

            var pct = CreateText($"{window.PercentInt}%", 10.5, FontWeights.SemiBold, "PrimaryTextBrush", isMono: true);
            pct.HorizontalAlignment = HorizontalAlignment.Right;
            pct.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(pct, 2);
            grid.Children.Add(pct);

            var rem = CreateText(UsageDateFormatting.RemainingString(window.ResetsAt), 10, FontWeights.Normal, "SecondaryTextBrush", isMono: true);
            rem.HorizontalAlignment = HorizontalAlignment.Right;
            rem.VerticalAlignment = VerticalAlignment.Center;
            rem.Margin = new Thickness(4, 0, 0, 0);
            Grid.SetColumn(rem, 3);
            grid.Children.Add(rem);

            return grid;
        }

        private static TextBlock CreateText(string text, double fontSize, FontWeight weight, string brushKey, bool isMono)
        {
            var tb = new TextBlock
            {
                Text = text,
                FontSize = fontSize,
                FontWeight = weight,
            };
            tb.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
            tb.SetResourceReference(TextBlock.FontFamilyProperty, isMono ? "MonoFontFamily" : "PrimaryFontFamily");
            return tb;
        }

        private void PositionNearTray()
        {
            Forms.Screen? targetScreen = Forms.Screen.FromPoint(Forms.Control.MousePosition)
                ?? Forms.Screen.PrimaryScreen;

            Rect workAreaDip = GetScreenWorkAreaInDips(targetScreen);
            double popupWidth = ActualWidth > 0 ? ActualWidth : Width;
            double popupHeight = ActualHeight > 0 ? ActualHeight : 420;

            double targetLeft = workAreaDip.Right - popupWidth - 12;
            double targetTop = workAreaDip.Bottom - popupHeight - 12;

            Left = Math.Max(workAreaDip.Left + 8, Math.Min(targetLeft, workAreaDip.Right - popupWidth - 8));
            Top = Math.Max(workAreaDip.Top + 8, Math.Min(targetTop, workAreaDip.Bottom - popupHeight - 8));
        }

        private Rect GetScreenWorkAreaInDips(Forms.Screen? screen)
        {
            if (screen is null)
            {
                return SystemParameters.WorkArea;
            }

            PresentationSource? source = PresentationSource.FromVisual(this);
            Matrix transform;
            if (source?.CompositionTarget is not null)
            {
                transform = source.CompositionTarget.TransformFromDevice;
            }
            else
            {
                DpiScale dpi = VisualTreeHelper.GetDpi(this);
                double sx = dpi.DpiScaleX > 0 ? 1.0 / dpi.DpiScaleX : 1.0;
                double sy = dpi.DpiScaleY > 0 ? 1.0 / dpi.DpiScaleY : 1.0;
                transform = new Matrix(sx, 0, 0, sy, 0, 0);
            }

            Point topLeft = transform.Transform(new Point(screen.WorkingArea.Left, screen.WorkingArea.Top));
            Point bottomRight = transform.Transform(new Point(screen.WorkingArea.Right, screen.WorkingArea.Bottom));
            return new Rect(topLeft, bottomRight);
        }

        private async void OnRefreshClick(object sender, RoutedEventArgs e)
        {
            try
            {
                await _coordinator.RefreshNowAsync();
            }
            catch
            {
                // Errors are surfaced via coordinator state.
            }
        }

        private void OnWidgetSizeChecked(object sender, RoutedEventArgs e)
        {
            if (_isSyncingUi)
            {
                return;
            }

            if (sender == SizeSmallRadio)
            {
                _coordinator.SetWidgetSize(WidgetSizePreset.Small);
            }
            else if (sender == SizeMediumRadio)
            {
                _coordinator.SetWidgetSize(WidgetSizePreset.Medium);
            }
            else if (sender == SizeLargeRadio)
            {
                _coordinator.SetWidgetSize(WidgetSizePreset.Large);
            }
        }

        private void OnPositionModeChecked(object sender, RoutedEventArgs e)
        {
            if (_isSyncingUi)
            {
                return;
            }

            if (sender == PosDesktopBottomRadio)
            {
                _coordinator.SetPositionMode(WidgetPositionMode.DesktopBottom);
            }
            else if (sender == PosAlwaysOnTopRadio)
            {
                _coordinator.SetPositionMode(WidgetPositionMode.AlwaysOnTop);
            }
        }

        private void OnThemeModeChecked(object sender, RoutedEventArgs e)
        {
            if (_isSyncingUi)
            {
                return;
            }

            if (sender == ThemeSystemRadio)
            {
                _coordinator.SetThemeMode(WidgetThemeMode.System);
            }
            else if (sender == ThemeDarkRadio)
            {
                _coordinator.SetThemeMode(WidgetThemeMode.Dark);
            }
            else if (sender == ThemeLightRadio)
            {
                _coordinator.SetThemeMode(WidgetThemeMode.Light);
            }
        }

        private void OnRefreshIntervalChecked(object sender, RoutedEventArgs e)
        {
            if (_isSyncingUi)
            {
                return;
            }

            if (sender == Interval5Radio)
            {
                _coordinator.SetRefreshIntervalMinutes(5);
            }
            else if (sender == Interval10Radio)
            {
                _coordinator.SetRefreshIntervalMinutes(10);
            }
            else if (sender == Interval15Radio)
            {
                _coordinator.SetRefreshIntervalMinutes(15);
            }
        }

        private void OnAgyPathLostFocus(object sender, RoutedEventArgs e)
        {
            CommitCustomAgyPath();
        }

        private void OnAgyPathKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                CommitCustomAgyPath();
                e.Handled = true;
            }
        }

        private void CommitCustomAgyPath()
        {
            if (_isSyncingUi)
            {
                return;
            }

            string trimmed = (AgyPathTextBox.Text ?? string.Empty).Trim();
            if (!string.Equals(trimmed, _coordinator.Settings.CustomAgyPath ?? string.Empty, StringComparison.Ordinal))
            {
                _coordinator.SetCustomAgyPath(trimmed);
                _ = _coordinator.RefreshNowAsync();
            }
        }

        private void OnBrowseAgyPathClick(object sender, RoutedEventArgs e)
        {
            SuppressAutoHide = true;
            try
            {
                var dialog = new OpenFileDialog
                {
                    Title = "agy 実行ファイルを選択してください",
                    Filter = "agy CLI (agy.exe;agy.cmd)|agy.exe;agy.cmd|すべてのファイル (*.*)|*.*",
                    CheckFileExists = true,
                    Multiselect = false,
                };

                if (dialog.ShowDialog(this) == true)
                {
                    AgyPathTextBox.Text = dialog.FileName;
                    _coordinator.SetCustomAgyPath(dialog.FileName);
                    _ = _coordinator.RefreshNowAsync();
                }
            }
            finally
            {
                SuppressAutoHide = false;
                Activate();
            }
        }

        private void OnWidgetVisibleClick(object sender, RoutedEventArgs e)
        {
            if (_isSyncingUi)
            {
                return;
            }

            _coordinator.SetWidgetVisible(WidgetVisibleCheckBox.IsChecked == true);
        }

        private void OnLockPositionClick(object sender, RoutedEventArgs e)
        {
            if (_isSyncingUi)
            {
                return;
            }

            _coordinator.SetPositionLocked(LockPositionCheckBox.IsChecked == true);
        }

        private void OnLaunchAtLoginClick(object sender, RoutedEventArgs e)
        {
            if (_isSyncingUi)
            {
                return;
            }

            _coordinator.LaunchAtLogin = LaunchAtLoginCheckBox.IsChecked == true;
            SyncFromCoordinator();
        }

        private void OnExitClick(object sender, RoutedEventArgs e)
        {
            ExitRequested?.Invoke(this, EventArgs.Empty);
        }
    }
}
