using System;
using System.Windows;
using System.Windows.Controls;
using AIUsageWidget.Win.Theme;

namespace AIUsageWidget.Win.Views
{
    public partial class UsageBarControl : UserControl
    {
        public static readonly DependencyProperty UtilizationProperty =
            DependencyProperty.Register(
                nameof(Utilization),
                typeof(double),
                typeof(UsageBarControl),
                new PropertyMetadata(0.0, OnVisualPropertyChanged));

        public static readonly DependencyProperty AccentHexProperty =
            DependencyProperty.Register(
                nameof(AccentHex),
                typeof(string),
                typeof(UsageBarControl),
                new PropertyMetadata("#3B82F6", OnVisualPropertyChanged));

        public static readonly DependencyProperty BarHeightProperty =
            DependencyProperty.Register(
                nameof(BarHeight),
                typeof(double),
                typeof(UsageBarControl),
                new PropertyMetadata(6.0, OnVisualPropertyChanged));

        public UsageBarControl()
        {
            InitializeComponent();
            Loaded += (_, _) => UpdateBarVisual();
            TrackBorder.SizeChanged += (_, _) => UpdateBarVisual();
        }

        public double Utilization
        {
            get => (double)GetValue(UtilizationProperty);
            set => SetValue(UtilizationProperty, value);
        }

        public string AccentHex
        {
            get => (string)GetValue(AccentHexProperty);
            set => SetValue(AccentHexProperty, value);
        }

        public double BarHeight
        {
            get => (double)GetValue(BarHeightProperty);
            set => SetValue(BarHeightProperty, value);
        }

        private static void OnVisualPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is UsageBarControl control)
            {
                control.UpdateBarVisual();
            }
        }

        private void UpdateBarVisual()
        {
            double barHeight = Math.Max(2.0, BarHeight);
            var radius = new CornerRadius(barHeight / 2.0);
            TrackBorder.Height = barHeight;
            TrackBorder.CornerRadius = radius;
            FillBorder.CornerRadius = radius;

            double clamped = double.IsNaN(Utilization) || double.IsInfinity(Utilization)
                ? 0.0
                : Math.Clamp(Utilization, 0.0, 1.0);

            FillBorder.Background = ThemeManager.CreateBarBrush(clamped, AccentHex);

            double trackWidth = TrackBorder.ActualWidth;
            if (trackWidth <= 0.0 || clamped <= 0.0)
            {
                FillBorder.Width = 0.0;
                return;
            }

            double targetWidth = Math.Max(barHeight, trackWidth * clamped);
            FillBorder.Width = Math.Min(trackWidth, targetWidth);
        }
    }
}
