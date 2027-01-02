using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using AIUsageWidget.Core.Models;
using AIUsageWidget.Core.Parsing;
using AIUsageWidget.Win.Native;
using AIUsageWidget.Win.Services;
using AIUsageWidget.Win.Theme;
using Forms = System.Windows.Forms;

namespace AIUsageWidget.Win.Views
{
    public partial class DesktopWidgetWindow : Window
    {
        private const double DefaultMarginDip = 24.0;

        private readonly UsageCoordinator _coordinator;
        private readonly DispatcherTimer _clockTimer;
        private bool _isSourceInitialized;
        private bool _isAcrylicApplied;
        private bool _positionRestored;

        public event EventHandler? OpenSettingsRequested;
        public event EventHandler? ExitRequested;

        public bool IsAcrylicApplied => _isAcrylicApplied;

        public DesktopWidgetWindow(UsageCoordinator coordinator)
        {
            _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));

            InitializeComponent();

            _coordinator.SnapshotUpdated += OnCoordinatorSnapshotUpdated;
            _coordinator.SettingsChanged += OnCoordinatorSettingsChanged;

            _clockTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(30),
            };
            _clockTimer.Tick += (_, _) => RenderContent();

            SourceInitialized += OnWindowSourceInitialized;
            Loaded += OnWindowLoaded;
            Closed += OnWindowClosed;

            ApplySizePreset(_coordinator.Settings.WidgetSize);
            UpdateDragCursor();
            RenderContent();
        }

        public void ApplyThemeAndBackdrop()
        {
            bool isDark = ThemeManager.ResolveIsDark(_coordinator.Settings.ThemeMode);
            if (_isSourceInitialized)
            {
                _isAcrylicApplied = DesktopWindowInterop.ApplyBackdropAndTheme(this, isDark, useAcrylic: true);
                SurfaceBorder.CornerRadius = DesktopWindowInterop.IsWindows11OrGreater()
                    ? new CornerRadius(8)
                    : new CornerRadius(0);
            }

            if (Application.Current is not null)
            {
                ThemeManager.ApplyTheme(Application.Current.Resources, isDark, _isAcrylicApplied);
            }
        }

        public void RestoreOrResetPosition()
        {
            ApplySizePreset(_coordinator.Settings.WidgetSize);

            double? savedLeft = _coordinator.Settings.WidgetLeft;
            double? savedTop = _coordinator.Settings.WidgetTop;

            if (savedLeft.HasValue && savedTop.HasValue && IsRectVisibleOnAnyScreen(savedLeft.Value, savedTop.Value, Width, Height))
            {
                Left = savedLeft.Value;
                Top = savedTop.Value;
            }
            else
            {
                PositionAtDefaultTopRight();
            }

            _positionRestored = true;
        }

        private void OnWindowSourceInitialized(object? sender, EventArgs e)
        {
            _isSourceInitialized = true;
            bool isDark = ThemeManager.ResolveIsDark(_coordinator.Settings.ThemeMode);
            DesktopWindowInterop.ApplyDesktopWidgetStyles(
                this,
                _coordinator.Settings.PositionMode,
                isDark,
                out _isAcrylicApplied);
            SurfaceBorder.CornerRadius = DesktopWindowInterop.IsWindows11OrGreater()
                ? new CornerRadius(8)
                : new CornerRadius(0);

            if (Application.Current is not null)
            {
                ThemeManager.ApplyTheme(Application.Current.Resources, isDark, _isAcrylicApplied);
            }

            RestoreOrResetPosition();
        }

        private void OnWindowLoaded(object sender, RoutedEventArgs e)
        {
            if (!_positionRestored)
            {
                RestoreOrResetPosition();
            }

            if (_coordinator.Settings.PositionMode == WidgetPositionMode.DesktopBottom)
            {
                DesktopWindowInterop.SendToBottom(this);
            }

            _clockTimer.Start();
            RenderContent();
        }

        private void OnWindowClosed(object? sender, EventArgs e)
        {
            _clockTimer.Stop();
            _coordinator.SnapshotUpdated -= OnCoordinatorSnapshotUpdated;
            _coordinator.SettingsChanged -= OnCoordinatorSettingsChanged;
        }

        private void OnCoordinatorSnapshotUpdated(object? sender, EventArgs e)
        {
            Dispatcher.BeginInvoke(RenderContent);
        }

        private void OnCoordinatorSettingsChanged(object? sender, EventArgs e)
        {
            Dispatcher.BeginInvoke(() =>
            {
                var settings = _coordinator.Settings;
                ApplySizePreset(settings.WidgetSize);
                UpdateDragCursor();

                if (_isSourceInitialized)
                {
                    DesktopWindowInterop.UpdatePositionMode(this, settings.PositionMode);
                    ApplyThemeAndBackdrop();
                }

                if (!settings.WidgetLeft.HasValue || !settings.WidgetTop.HasValue)
                {
                    PositionAtDefaultTopRight();
                }

                if (settings.IsWidgetVisible)
                {
                    if (!IsVisible)
                    {
                        Show();
                        if (settings.PositionMode == WidgetPositionMode.DesktopBottom)
                        {
                            DesktopWindowInterop.SendToBottom(this);
                        }
                    }
                }
                else if (IsVisible)
                {
                    Hide();
                }

                RenderContent();
            });
        }

        private void ApplySizePreset(WidgetSizePreset preset)
        {
            switch (preset)
            {
                case WidgetSizePreset.Small:
                    Width = 180;
                    Height = 180;
                    SurfaceBorder.Padding = new Thickness(12);
                    break;
                case WidgetSizePreset.Large:
                    Width = 360;
                    Height = 340;
                    SurfaceBorder.Padding = new Thickness(14);
                    break;
                default:
                    Width = 360;
                    Height = 176;
                    SurfaceBorder.Padding = new Thickness(12);
                    break;
            }
        }

        private void UpdateDragCursor()
        {
            SurfaceBorder.Cursor = _coordinator.Settings.IsPositionLocked
                ? Cursors.Arrow
                : Cursors.SizeAll;
        }

        private void RenderContent()
        {
            ContentHost.Children.Clear();

            UsageSnapshot snapshot = _coordinator.Snapshot;
            IReadOnlyList<ServiceUsage> visibleServices = snapshot.VisibleServices;
            WidgetSizePreset size = _coordinator.Settings.WidgetSize;
            DateTimeOffset now = DateTimeOffset.Now;

            if (visibleServices.Count == 0)
            {
                ContentHost.Children.Add(BuildEmptyState(size == WidgetSizePreset.Small));
                return;
            }

            UIElement body = size switch
            {
                WidgetSizePreset.Small => BuildSmallBody(visibleServices, snapshot.UpdatedAt, now),
                WidgetSizePreset.Large => BuildLargeBody(visibleServices, snapshot.UpdatedAt, now),
                _ => BuildMediumBody(visibleServices, snapshot.UpdatedAt, now),
            };

            ContentHost.Children.Add(body);
        }

        private UIElement BuildEmptyState(bool isSmall)
        {
            var stack = new StackPanel
            {
                Orientation = Orientation.Vertical,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4),
            };

            var iconPath = new Path
            {
                Data = Geometry.Parse("M3,6 H15 M3,11 H15 M3,16 H15 M6,4 V8 M12,9 V13 M8,14 V18"),
                StrokeThickness = 1.6,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                Width = isSmall ? 18 : 22,
                Height = isSmall ? 18 : 22,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 6),
            };
            iconPath.SetResourceReference(Shape.StrokeProperty, "SecondaryTextBrush");
            stack.Children.Add(iconPath);

            var title = CreateText(
                "表示するサービスがありません",
                isSmall ? 11 : 13,
                FontWeights.SemiBold,
                "PrimaryTextBrush");
            title.TextAlignment = TextAlignment.Center;
            title.TextWrapping = TextWrapping.Wrap;
            stack.Children.Add(title);

            var subtitle = CreateText(
                "タスクトレイから ON にしてください",
                isSmall ? 9.5 : 11,
                FontWeights.Normal,
                "SecondaryTextBrush");
            subtitle.TextAlignment = TextAlignment.Center;
            subtitle.TextWrapping = TextWrapping.Wrap;
            subtitle.Margin = new Thickness(0, 4, 0, 0);
            stack.Children.Add(subtitle);

            return stack;
        }

        private UIElement BuildSmallBody(
            IReadOnlyList<ServiceUsage> visibleServices,
            DateTimeOffset updatedAt,
            DateTimeOffset now)
        {
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            if (visibleServices.Count == 1)
            {
                var single = new ServiceRowControl();
                single.Bind(visibleServices[0], ServiceRowDisplayMode.SmallSingleService, now);
                Grid.SetRow(single, 0);
                grid.Children.Add(single);

                UIElement footer = BuildSmallFooter(updatedAt, now);
                Grid.SetRow(footer, 1);
                grid.Children.Add(footer);
                return grid;
            }

            bool showWeeklyBar = visibleServices.Count == 2;
            double itemSpacing = showWeeklyBar ? 8 : 6;
            ServiceRowDisplayMode mode = showWeeklyBar
                ? ServiceRowDisplayMode.SmallTwoService
                : ServiceRowDisplayMode.SmallThreeService;

            var list = new StackPanel { Orientation = Orientation.Vertical };
            for (int i = 0; i < visibleServices.Count; i++)
            {
                var row = new ServiceRowControl();
                row.Bind(visibleServices[i], mode, now);
                if (i > 0)
                {
                    row.Margin = new Thickness(0, itemSpacing, 0, 0);
                }

                list.Children.Add(row);
            }

            Grid.SetRow(list, 0);
            grid.Children.Add(list);

            if (showWeeklyBar)
            {
                UIElement footer = BuildSmallFooter(updatedAt, now);
                Grid.SetRow(footer, 1);
                grid.Children.Add(footer);
            }

            return grid;
        }

        private UIElement BuildSmallFooter(DateTimeOffset updatedAt, DateTimeOffset now)
        {
            var footerGrid = new Grid { Margin = new Thickness(0, 4, 0, 0) };
            footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var clockIcon = new Path
            {
                Data = Geometry.Parse("M6,1 A5,5 0 1 0 6,11 A5,5 0 1 0 6,1 Z M6,3 V6 L8,7.2"),
                StrokeThickness = 1.1,
                Width = 9,
                Height = 9,
                Stretch = Stretch.Uniform,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 4, 0),
            };
            clockIcon.SetResourceReference(Shape.StrokeProperty, "SecondaryTextBrush");
            Grid.SetColumn(clockIcon, 0);
            footerGrid.Children.Add(clockIcon);

            var label = CreateText(
                $"更新: {UsageDateFormatting.ElapsedString(updatedAt, now)}",
                9,
                FontWeights.Normal,
                "SecondaryTextBrush");
            label.VerticalAlignment = VerticalAlignment.Center;
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            Grid.SetColumn(label, 1);
            footerGrid.Children.Add(label);

            if (_coordinator.Settings.IsPositionLocked)
            {
                UIElement lockGlyph = CreateLockGlyph(8.5);
                Grid.SetColumn(lockGlyph, 2);
                footerGrid.Children.Add(lockGlyph);
            }

            return footerGrid;
        }

        private UIElement BuildMediumBody(
            IReadOnlyList<ServiceUsage> visibleServices,
            DateTimeOffset updatedAt,
            DateTimeOffset now)
        {
            if (visibleServices.Count <= 2)
            {
                bool isSingle = visibleServices.Count == 1;
                ServiceRowDisplayMode mode = isSingle
                    ? ServiceRowDisplayMode.LargeCard
                    : ServiceRowDisplayMode.MediumCard;

                var root = new StackPanel { Orientation = Orientation.Vertical };
                UIElement header = BuildHeader(compact: !isSingle, updatedAt, now);
                root.Children.Add(header);

                var rowsPanel = new StackPanel
                {
                    Orientation = Orientation.Vertical,
                    Margin = new Thickness(0, isSingle ? 8 : 5, 0, 0),
                };

                for (int i = 0; i < visibleServices.Count; i++)
                {
                    var row = new ServiceRowControl();
                    row.Bind(visibleServices[i], mode, now);
                    if (i > 0)
                    {
                        row.Margin = new Thickness(0, 5, 0, 0);
                    }

                    rowsPanel.Children.Add(row);
                }

                root.Children.Add(rowsPanel);
                return root;
            }

            // 3 services in Medium: header-less compact layout to avoid vertical clipping
            var compactStack = new StackPanel
            {
                Orientation = Orientation.Vertical,
                VerticalAlignment = VerticalAlignment.Center,
            };

            for (int i = 0; i < visibleServices.Count; i++)
            {
                var row = new ServiceRowControl();
                row.Bind(visibleServices[i], ServiceRowDisplayMode.Compact, now);
                if (i > 0)
                {
                    row.Margin = new Thickness(0, 5, 0, 0);
                }

                compactStack.Children.Add(row);
            }

            return compactStack;
        }

        private UIElement BuildLargeBody(
            IReadOnlyList<ServiceUsage> visibleServices,
            DateTimeOffset updatedAt,
            DateTimeOffset now)
        {
            var root = new StackPanel
            {
                Orientation = Orientation.Vertical,
                Margin = new Thickness(2),
            };

            root.Children.Add(BuildHeader(compact: false, updatedAt, now));

            var rowsPanel = new StackPanel
            {
                Orientation = Orientation.Vertical,
                Margin = new Thickness(0, 10, 0, 0),
            };

            for (int i = 0; i < visibleServices.Count; i++)
            {
                var row = new ServiceRowControl();
                row.Bind(visibleServices[i], ServiceRowDisplayMode.LargeCard, now);
                if (i > 0)
                {
                    row.Margin = new Thickness(0, 10, 0, 0);
                }

                rowsPanel.Children.Add(row);
            }

            root.Children.Add(rowsPanel);
            return root;
        }

        private UIElement BuildHeader(bool compact, DateTimeOffset updatedAt, DateTimeOffset now)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var chartIcon = new Path
            {
                Data = Geometry.Parse("M1,11 V6 H3.6 V11 Z M5.2,11 V2 H7.8 V11 Z M9.4,11 V4.5 H12 V11 Z"),
                Width = compact ? 11 : 13,
                Height = compact ? 11 : 13,
                Stretch = Stretch.Uniform,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0),
            };
            chartIcon.SetResourceReference(Shape.FillProperty, "PrimaryTextBrush");
            Grid.SetColumn(chartIcon, 0);
            grid.Children.Add(chartIcon);

            var title = CreateText(
                "AI Usage",
                compact ? 11.5 : 14,
                compact ? FontWeights.SemiBold : FontWeights.Bold,
                "PrimaryTextBrush");
            title.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(title, 1);
            grid.Children.Add(title);

            if (_coordinator.Settings.IsPositionLocked)
            {
                UIElement lockGlyph = CreateLockGlyph(compact ? 9.5 : 10.5);
                if (lockGlyph is FrameworkElement fe)
                {
                    fe.Margin = new Thickness(0, 0, 6, 0);
                }

                Grid.SetColumn(lockGlyph, 2);
                grid.Children.Add(lockGlyph);
            }

            var elapsed = CreateText(
                UsageDateFormatting.ElapsedString(updatedAt, now),
                compact ? 10 : 11,
                FontWeights.Normal,
                "SecondaryTextBrush");
            elapsed.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(elapsed, 3);
            grid.Children.Add(elapsed);

            return grid;
        }

        private static UIElement CreateLockGlyph(double size)
        {
            var path = new Path
            {
                Data = Geometry.Parse("M3,6 V4.2 A3,3 0 0 1 9,4.2 V6 M2,6 H10 V11.5 H2 Z"),
                StrokeThickness = 1.2,
                Width = size,
                Height = size,
                Stretch = Stretch.Uniform,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "位置がロックされています",
            };
            path.SetResourceReference(Shape.StrokeProperty, "SecondaryTextBrush");
            return path;
        }

        private static TextBlock CreateText(string text, double fontSize, FontWeight weight, string brushKey)
        {
            var tb = new TextBlock
            {
                Text = text,
                FontSize = fontSize,
                FontWeight = weight,
            };
            tb.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
            tb.SetResourceReference(TextBlock.FontFamilyProperty, "PrimaryFontFamily");
            return tb;
        }

        private void OnRootMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState != MouseButtonState.Pressed)
            {
                return;
            }

            if (_coordinator.Settings.IsPositionLocked)
            {
                return;
            }

            try
            {
                DragMove();
                _coordinator.SaveWidgetPosition(Left, Top);
                if (_coordinator.Settings.PositionMode == WidgetPositionMode.DesktopBottom)
                {
                    DesktopWindowInterop.SendToBottom(this);
                }
            }
            catch (InvalidOperationException)
            {
                // Ignore if mouse button was released before DragMove started.
            }
        }

        private void OnContextMenuOpened(object sender, RoutedEventArgs e)
        {
            var settings = _coordinator.Settings;
            SizeSmallMenuItem.IsChecked = settings.WidgetSize == WidgetSizePreset.Small;
            SizeMediumMenuItem.IsChecked = settings.WidgetSize == WidgetSizePreset.Medium;
            SizeLargeMenuItem.IsChecked = settings.WidgetSize == WidgetSizePreset.Large;
            LockPositionMenuItem.IsChecked = settings.IsPositionLocked;
            AlwaysOnTopMenuItem.IsChecked = settings.PositionMode == WidgetPositionMode.AlwaysOnTop;
        }

        private void OnRefreshClick(object sender, RoutedEventArgs e)
        {
            _ = _coordinator.RefreshNowAsync();
        }

        private void OnSizeSmallClick(object sender, RoutedEventArgs e)
        {
            _coordinator.SetWidgetSize(WidgetSizePreset.Small);
        }

        private void OnSizeMediumClick(object sender, RoutedEventArgs e)
        {
            _coordinator.SetWidgetSize(WidgetSizePreset.Medium);
        }

        private void OnSizeLargeClick(object sender, RoutedEventArgs e)
        {
            _coordinator.SetWidgetSize(WidgetSizePreset.Large);
        }

        private void OnLockPositionClick(object sender, RoutedEventArgs e)
        {
            _coordinator.SetPositionLocked(!_coordinator.Settings.IsPositionLocked);
        }

        private void OnAlwaysOnTopClick(object sender, RoutedEventArgs e)
        {
            WidgetPositionMode next = _coordinator.Settings.PositionMode == WidgetPositionMode.AlwaysOnTop
                ? WidgetPositionMode.DesktopBottom
                : WidgetPositionMode.AlwaysOnTop;
            _coordinator.SetPositionMode(next);
        }

        private void OnOpenSettingsClick(object sender, RoutedEventArgs e)
        {
            OpenSettingsRequested?.Invoke(this, EventArgs.Empty);
        }

        private void OnHideWidgetClick(object sender, RoutedEventArgs e)
        {
            _coordinator.SetWidgetVisible(false);
        }

        private void OnResetPositionClick(object sender, RoutedEventArgs e)
        {
            _coordinator.ResetWidgetPosition();
            PositionAtDefaultTopRight();
        }

        private void OnExitClick(object sender, RoutedEventArgs e)
        {
            ExitRequested?.Invoke(this, EventArgs.Empty);
        }

        private void PositionAtDefaultTopRight()
        {
            Rect primaryWorkArea = GetScreenWorkAreaInDips(Forms.Screen.PrimaryScreen);
            double targetLeft = primaryWorkArea.Right - Width - DefaultMarginDip;
            double targetTop = primaryWorkArea.Top + DefaultMarginDip;

            Left = Math.Max(primaryWorkArea.Left + 8, targetLeft);
            Top = Math.Max(primaryWorkArea.Top + 8, targetTop);
        }

        private bool IsRectVisibleOnAnyScreen(double left, double top, double width, double height)
        {
            if (double.IsNaN(left) || double.IsNaN(top) || double.IsInfinity(left) || double.IsInfinity(top))
            {
                return false;
            }

            var windowRect = new Rect(left, top, width, height);
            foreach (Forms.Screen screen in Forms.Screen.AllScreens)
            {
                Rect workArea = GetScreenWorkAreaInDips(screen);
                Rect overlap = Rect.Intersect(windowRect, workArea);
                if (!overlap.IsEmpty && overlap.Width >= 48 && overlap.Height >= 48)
                {
                    return true;
                }
            }

            return false;
        }

        private Rect GetScreenWorkAreaInDips(Forms.Screen? screen)
        {
            if (screen is null)
            {
                return SystemParameters.WorkArea;
            }

            Matrix transform = GetTransformFromDevice();
            var topLeft = transform.Transform(new Point(screen.WorkingArea.Left, screen.WorkingArea.Top));
            var bottomRight = transform.Transform(new Point(screen.WorkingArea.Right, screen.WorkingArea.Bottom));
            return new Rect(topLeft, bottomRight);
        }

        private Matrix GetTransformFromDevice()
        {
            PresentationSource? source = PresentationSource.FromVisual(this);
            if (source?.CompositionTarget is not null)
            {
                return source.CompositionTarget.TransformFromDevice;
            }

            DpiScale dpi = VisualTreeHelper.GetDpi(this);
            double scaleX = dpi.DpiScaleX > 0 ? 1.0 / dpi.DpiScaleX : 1.0;
            double scaleY = dpi.DpiScaleY > 0 ? 1.0 / dpi.DpiScaleY : 1.0;
            return new Matrix(scaleX, 0, 0, scaleY, 0, 0);
        }
    }
}
