using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using AIUsageWidget.Core.Models;
using AIUsageWidget.Core.Parsing;
using AIUsageWidget.Win.Theme;

namespace AIUsageWidget.Win.Views
{
    public enum ServiceRowDisplayMode
    {
        Compact,
        MediumCard,
        LargeCard,
        SmallTwoService,
        SmallThreeService,
        SmallSingleService,
    }

    public partial class ServiceRowControl : UserControl
    {
        public ServiceRowControl()
        {
            InitializeComponent();
        }

        public void Bind(ServiceUsage service, ServiceRowDisplayMode mode, DateTimeOffset referenceTime)
        {
            if (service is null)
            {
                CardBorder.Child = null;
                return;
            }

            CardBorder.ClearValue(Border.BackgroundProperty);
            CardBorder.Padding = new Thickness(0);
            CardBorder.CornerRadius = new CornerRadius(0);

            CardBorder.Child = mode switch
            {
                ServiceRowDisplayMode.Compact => BuildStandardRow(service, mode, referenceTime),
                ServiceRowDisplayMode.MediumCard => BuildStandardRow(service, mode, referenceTime),
                ServiceRowDisplayMode.LargeCard => BuildStandardRow(service, mode, referenceTime),
                ServiceRowDisplayMode.SmallTwoService => BuildSmallMultiRow(service, referenceTime, showWeeklyBar: true),
                ServiceRowDisplayMode.SmallThreeService => BuildSmallMultiRow(service, referenceTime, showWeeklyBar: false),
                ServiceRowDisplayMode.SmallSingleService => BuildSmallSingleRow(service, referenceTime),
                _ => BuildStandardRow(service, ServiceRowDisplayMode.MediumCard, referenceTime),
            };
        }

        private UIElement BuildStandardRow(ServiceUsage service, ServiceRowDisplayMode mode, DateTimeOffset referenceTime)
        {
            bool isCard = mode != ServiceRowDisplayMode.Compact;
            bool isLarge = mode == ServiceRowDisplayMode.LargeCard;

            double dotSize = mode switch
            {
                ServiceRowDisplayMode.Compact => 6,
                ServiceRowDisplayMode.MediumCard => 7,
                _ => 8,
            };

            double outerSpacing = mode switch
            {
                ServiceRowDisplayMode.Compact => 2,
                ServiceRowDisplayMode.MediumCard => 3,
                _ => 6,
            };

            double barSpacing = mode switch
            {
                ServiceRowDisplayMode.Compact => 2.5,
                ServiceRowDisplayMode.MediumCard => 2.5,
                _ => 5,
            };

            double fiveHourBarHeight = mode switch
            {
                ServiceRowDisplayMode.Compact => 5,
                ServiceRowDisplayMode.MediumCard => 6,
                _ => 8,
            };

            double weeklyBarHeight = mode switch
            {
                ServiceRowDisplayMode.Compact => 4,
                ServiceRowDisplayMode.MediumCard => 5,
                _ => 6,
            };

            if (isCard)
            {
                CardBorder.SetResourceReference(Border.BackgroundProperty, "CardSurfaceBrush");
                CardBorder.CornerRadius = new CornerRadius(isLarge ? 10 : 8);
                CardBorder.Padding = isLarge ? new Thickness(10, 9, 10, 9) : new Thickness(8, 5, 8, 5);
            }

            var root = new StackPanel { Orientation = Orientation.Vertical };

            // Header row
            var headerGrid = new Grid();
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var dot = CreateBrandDot(service.Id.GetBrandHexColor(), dotSize);
            dot.Margin = new Thickness(0, 0, 6, 0);
            Grid.SetColumn(dot, 0);
            headerGrid.Children.Add(dot);

            var nameBlock = CreateText(
                service.DisplayName,
                fontSize: isLarge ? 13 : 11.5,
                weight: FontWeights.SemiBold,
                brushKey: "PrimaryTextBrush",
                isMono: false);
            nameBlock.TextTrimming = TextTrimming.CharacterEllipsis;
            nameBlock.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(nameBlock, 1);
            headerGrid.Children.Add(nameBlock);

            if (!string.IsNullOrWhiteSpace(service.Status.BadgeText))
            {
                var badge = CreateBadge(service.Status.BadgeText!, isLarge ? 9.5 : 8.5, 5, 1);
                badge.Margin = new Thickness(6, 0, 0, 0);
                Grid.SetColumn(badge, 2);
                headerGrid.Children.Add(badge);
            }

            root.Children.Add(headerGrid);

            if (service.FiveHour is null && service.Weekly is null)
            {
                var emptyText = CreateText(
                    service.Status.DetailMessage ?? "データ未取得",
                    fontSize: isLarge ? 11 : 10,
                    weight: FontWeights.Normal,
                    brushKey: "SecondaryTextBrush",
                    isMono: false);
                emptyText.TextTrimming = TextTrimming.CharacterEllipsis;
                emptyText.Margin = new Thickness(0, outerSpacing, 0, 0);
                root.Children.Add(emptyText);
            }
            else
            {
                var barsPanel = new StackPanel
                {
                    Orientation = Orientation.Vertical,
                    Margin = new Thickness(0, outerSpacing, 0, 0),
                    Opacity = service.Status.IsOk ? 1.0 : 0.65,
                };

                string brandHex = service.Id.GetBrandHexColor();
                if (service.FiveHour is not null)
                {
                    barsPanel.Children.Add(CreateStandardWindowBarRow(
                        service.FiveHour,
                        brandHex,
                        fiveHourBarHeight,
                        isLarge,
                        referenceTime));
                }

                if (service.Weekly is not null)
                {
                    UIElement weeklyRow = CreateStandardWindowBarRow(
                        service.Weekly,
                        brandHex,
                        weeklyBarHeight,
                        isLarge,
                        referenceTime);
                    if (service.FiveHour is not null && weeklyRow is FrameworkElement fe)
                    {
                        fe.Margin = new Thickness(0, barSpacing, 0, 0);
                    }

                    barsPanel.Children.Add(weeklyRow);
                }

                root.Children.Add(barsPanel);
            }

            return root;
        }

        private UIElement CreateStandardWindowBarRow(
            UsageWindow window,
            string brandHex,
            double barHeight,
            bool isLarge,
            DateTimeOffset referenceTime)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(isLarge ? 24 : 20) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(isLarge ? 38 : 32) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(isLarge ? 50 : 44) });

            var label = CreateText(
                window.Label,
                fontSize: isLarge ? 10.5 : 9,
                weight: FontWeights.Medium,
                brushKey: "SecondaryTextBrush",
                isMono: true);
            label.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(label, 0);
            grid.Children.Add(label);

            var bar = new UsageBarControl
            {
                Utilization = window.ClampedUtilization,
                AccentHex = brandHex,
                BarHeight = barHeight,
                Margin = new Thickness(4, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(bar, 1);
            grid.Children.Add(bar);

            var percent = CreateText(
                $"{window.PercentInt}%",
                fontSize: isLarge ? 11 : 10,
                weight: FontWeights.SemiBold,
                brushKey: "PrimaryTextBrush",
                isMono: true);
            percent.HorizontalAlignment = HorizontalAlignment.Right;
            percent.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(percent, 2);
            grid.Children.Add(percent);

            var remaining = CreateText(
                UsageDateFormatting.RemainingString(window.ResetsAt, referenceTime),
                fontSize: isLarge ? 10 : 9,
                weight: FontWeights.Normal,
                brushKey: "SecondaryTextBrush",
                isMono: true);
            remaining.HorizontalAlignment = HorizontalAlignment.Right;
            remaining.VerticalAlignment = VerticalAlignment.Center;
            remaining.TextTrimming = TextTrimming.CharacterEllipsis;
            remaining.Margin = new Thickness(4, 0, 0, 0);
            Grid.SetColumn(remaining, 3);
            grid.Children.Add(remaining);

            return grid;
        }

        private UIElement BuildSmallMultiRow(ServiceUsage service, DateTimeOffset referenceTime, bool showWeeklyBar)
        {
            var root = new StackPanel { Orientation = Orientation.Vertical };
            double verticalGap = showWeeklyBar ? 3 : 2;
            string brandHex = service.Id.GetBrandHexColor();

            // Header row
            var headerGrid = new Grid();
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var dot = CreateBrandDot(brandHex, 6);
            dot.Margin = new Thickness(0, 0, 5, 0);
            Grid.SetColumn(dot, 0);
            headerGrid.Children.Add(dot);

            var nameBlock = CreateText(
                service.DisplayName,
                fontSize: 11,
                weight: FontWeights.SemiBold,
                brushKey: "PrimaryTextBrush",
                isMono: false);
            nameBlock.TextTrimming = TextTrimming.CharacterEllipsis;
            nameBlock.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(nameBlock, 1);
            headerGrid.Children.Add(nameBlock);

            if (!string.IsNullOrWhiteSpace(service.Status.BadgeText))
            {
                var badge = CreateBadge(service.Status.BadgeText!, 8, 4, 1);
                badge.Margin = new Thickness(4, 0, 0, 0);
                Grid.SetColumn(badge, 2);
                headerGrid.Children.Add(badge);
            }
            else if (!showWeeklyBar && service.FiveHour is not null)
            {
                var pct = CreateText(
                    $"{service.FiveHour.PercentInt}%",
                    fontSize: 11,
                    weight: FontWeights.Bold,
                    brushKey: "PrimaryTextBrush",
                    isMono: true);
                pct.Margin = new Thickness(4, 0, 0, 0);
                pct.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(pct, 2);
                headerGrid.Children.Add(pct);
            }

            root.Children.Add(headerGrid);

            if (service.FiveHour is null && service.Weekly is null)
            {
                var detail = CreateText(
                    service.Status.DetailMessage ?? "データ未取得",
                    fontSize: 9,
                    weight: FontWeights.Normal,
                    brushKey: "SecondaryTextBrush",
                    isMono: false);
                detail.TextTrimming = TextTrimming.CharacterEllipsis;
                detail.Margin = new Thickness(0, verticalGap, 0, 0);
                root.Children.Add(detail);
                return root;
            }

            if (showWeeklyBar)
            {
                var bars = new StackPanel
                {
                    Orientation = Orientation.Vertical,
                    Margin = new Thickness(0, verticalGap, 0, 0),
                    Opacity = service.Status.IsOk ? 1.0 : 0.65,
                };

                if (service.FiveHour is not null)
                {
                    bars.Children.Add(CreateSmallCompactBarRow(service.FiveHour, brandHex, 5));
                }

                if (service.Weekly is not null)
                {
                    UIElement row = CreateSmallCompactBarRow(service.Weekly, brandHex, 4);
                    if (service.FiveHour is not null && row is FrameworkElement fe)
                    {
                        fe.Margin = new Thickness(0, 2.5, 0, 0);
                    }

                    bars.Children.Add(row);
                }

                root.Children.Add(bars);
            }
            else
            {
                var compactPanel = new StackPanel
                {
                    Orientation = Orientation.Vertical,
                    Margin = new Thickness(0, verticalGap, 0, 0),
                    Opacity = service.Status.IsOk ? 1.0 : 0.65,
                };

                UsageWindow? primary = service.FiveHour ?? service.Weekly;
                if (primary is not null)
                {
                    compactPanel.Children.Add(new UsageBarControl
                    {
                        Utilization = primary.ClampedUtilization,
                        AccentHex = brandHex,
                        BarHeight = 5,
                    });
                }

                var subGrid = new Grid { Margin = new Thickness(0, 2, 0, 0) };
                subGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                subGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                if (service.FiveHour is not null)
                {
                    var leftText = CreateText(
                        $"5h {UsageDateFormatting.RemainingString(service.FiveHour.ResetsAt, referenceTime)}",
                        fontSize: 8.5,
                        weight: FontWeights.Normal,
                        brushKey: "SecondaryTextBrush",
                        isMono: true);
                    leftText.TextTrimming = TextTrimming.CharacterEllipsis;
                    Grid.SetColumn(leftText, 0);
                    subGrid.Children.Add(leftText);
                }

                if (service.Weekly is not null)
                {
                    var rightText = CreateText(
                        $"7d {service.Weekly.PercentInt}%",
                        fontSize: 8.5,
                        weight: FontWeights.Medium,
                        brushKey: "SecondaryTextBrush",
                        isMono: true);
                    rightText.Margin = new Thickness(4, 0, 0, 0);
                    Grid.SetColumn(rightText, 1);
                    subGrid.Children.Add(rightText);
                }

                compactPanel.Children.Add(subGrid);
                root.Children.Add(compactPanel);
            }

            return root;
        }

        private UIElement CreateSmallCompactBarRow(UsageWindow window, string brandHex, double height)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(17) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });

            var label = CreateText(
                window.Label,
                fontSize: 8.5,
                weight: FontWeights.Medium,
                brushKey: "SecondaryTextBrush",
                isMono: true);
            label.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(label, 0);
            grid.Children.Add(label);

            var bar = new UsageBarControl
            {
                Utilization = window.ClampedUtilization,
                AccentHex = brandHex,
                BarHeight = height,
                Margin = new Thickness(3, 0, 3, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(bar, 1);
            grid.Children.Add(bar);

            var pct = CreateText(
                $"{window.PercentInt}%",
                fontSize: 9.5,
                weight: FontWeights.SemiBold,
                brushKey: "PrimaryTextBrush",
                isMono: true);
            pct.HorizontalAlignment = HorizontalAlignment.Right;
            pct.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(pct, 2);
            grid.Children.Add(pct);

            return grid;
        }

        private UIElement BuildSmallSingleRow(ServiceUsage service, DateTimeOffset referenceTime)
        {
            string brandHex = service.Id.GetBrandHexColor();
            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // Header
            var headerGrid = new Grid();
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var dot = CreateBrandDot(brandHex, 8);
            dot.Margin = new Thickness(0, 0, 6, 0);
            Grid.SetColumn(dot, 0);
            headerGrid.Children.Add(dot);

            var nameBlock = CreateText(
                service.DisplayName,
                fontSize: 13.5,
                weight: FontWeights.Bold,
                brushKey: "PrimaryTextBrush",
                isMono: false);
            nameBlock.TextTrimming = TextTrimming.CharacterEllipsis;
            nameBlock.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(nameBlock, 1);
            headerGrid.Children.Add(nameBlock);

            if (!string.IsNullOrWhiteSpace(service.Status.BadgeText))
            {
                var badge = CreateBadge(service.Status.BadgeText!, 8.5, 5, 1);
                badge.Margin = new Thickness(4, 0, 0, 0);
                Grid.SetColumn(badge, 2);
                headerGrid.Children.Add(badge);
            }

            Grid.SetRow(headerGrid, 0);
            root.Children.Add(headerGrid);

            // Body
            if (service.FiveHour is null && service.Weekly is null)
            {
                var emptyText = CreateText(
                    service.Status.DetailMessage ?? "データ未取得",
                    fontSize: 11,
                    weight: FontWeights.Normal,
                    brushKey: "SecondaryTextBrush",
                    isMono: false);
                emptyText.TextWrapping = TextWrapping.Wrap;
                emptyText.VerticalAlignment = VerticalAlignment.Center;
                emptyText.Margin = new Thickness(0, 6, 0, 6);
                Grid.SetRow(emptyText, 1);
                root.Children.Add(emptyText);
            }
            else
            {
                var stack = new StackPanel
                {
                    Orientation = Orientation.Vertical,
                    VerticalAlignment = VerticalAlignment.Center,
                    Opacity = service.Status.IsOk ? 1.0 : 0.65,
                    Margin = new Thickness(0, 6, 0, 4),
                };

                if (service.FiveHour is not null)
                {
                    stack.Children.Add(CreateSmallSingleWindowBlock(
                        service.FiveHour,
                        brandHex,
                        percentFontSize: 16,
                        barHeight: 8,
                        referenceTime));
                }

                if (service.Weekly is not null)
                {
                    UIElement block = CreateSmallSingleWindowBlock(
                        service.Weekly,
                        brandHex,
                        percentFontSize: 14,
                        barHeight: 7,
                        referenceTime);
                    if (service.FiveHour is not null && block is FrameworkElement fe)
                    {
                        fe.Margin = new Thickness(0, 8, 0, 0);
                    }

                    stack.Children.Add(block);
                }

                Grid.SetRow(stack, 1);
                root.Children.Add(stack);
            }

            return root;
        }

        private UIElement CreateSmallSingleWindowBlock(
            UsageWindow window,
            string brandHex,
            double percentFontSize,
            double barHeight,
            DateTimeOffset referenceTime)
        {
            var stack = new StackPanel { Orientation = Orientation.Vertical };

            var topGrid = new Grid();
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var label = CreateText(
                window.Label,
                fontSize: 10,
                weight: FontWeights.Medium,
                brushKey: "SecondaryTextBrush",
                isMono: true);
            label.VerticalAlignment = VerticalAlignment.Bottom;
            label.Margin = new Thickness(0, 0, 4, 2);
            Grid.SetColumn(label, 0);
            topGrid.Children.Add(label);

            var pct = CreateText(
                $"{window.PercentInt}%",
                fontSize: percentFontSize,
                weight: FontWeights.Bold,
                brushKey: "PrimaryTextBrush",
                isMono: true);
            pct.VerticalAlignment = VerticalAlignment.Bottom;
            Grid.SetColumn(pct, 1);
            topGrid.Children.Add(pct);

            var rem = CreateText(
                UsageDateFormatting.RemainingString(window.ResetsAt, referenceTime),
                fontSize: 9.5,
                weight: FontWeights.Normal,
                brushKey: "SecondaryTextBrush",
                isMono: true);
            rem.HorizontalAlignment = HorizontalAlignment.Right;
            rem.VerticalAlignment = VerticalAlignment.Bottom;
            rem.Margin = new Thickness(4, 0, 0, 2);
            rem.TextTrimming = TextTrimming.CharacterEllipsis;
            Grid.SetColumn(rem, 2);
            topGrid.Children.Add(rem);

            stack.Children.Add(topGrid);

            stack.Children.Add(new UsageBarControl
            {
                Utilization = window.ClampedUtilization,
                AccentHex = brandHex,
                BarHeight = barHeight,
                Margin = new Thickness(0, 3, 0, 0),
            });

            return stack;
        }

        private static Ellipse CreateBrandDot(string hex, double size)
        {
            return new Ellipse
            {
                Width = size,
                Height = size,
                Fill = ThemeManager.CreateBrandBrush(hex),
                VerticalAlignment = VerticalAlignment.Center,
            };
        }

        private static Border CreateBadge(string text, double fontSize, double horizontalPad, double verticalPad)
        {
            var badgeText = CreateText(text, fontSize, FontWeights.Medium, "BadgeForegroundBrush", isMono: false);
            var border = new Border
            {
                CornerRadius = new CornerRadius(999),
                Padding = new Thickness(horizontalPad, verticalPad, horizontalPad, verticalPad),
                VerticalAlignment = VerticalAlignment.Center,
                Child = badgeText,
            };
            border.SetResourceReference(Border.BackgroundProperty, "BadgeBackgroundBrush");
            return border;
        }

        private static TextBlock CreateText(
            string text,
            double fontSize,
            FontWeight weight,
            string brushKey,
            bool isMono)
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
    }
}
