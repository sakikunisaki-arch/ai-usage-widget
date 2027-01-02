using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using AIUsageWidget.Core.Models;
using AIUsageWidget.Win.Native;

namespace AIUsageWidget.Win.Theme
{
    public static class ThemeManager
    {
        public static bool ResolveIsDark(WidgetThemeMode mode)
        {
            return mode switch
            {
                WidgetThemeMode.Dark => true,
                WidgetThemeMode.Light => false,
                _ => !DesktopWindowInterop.IsWindowsLightTheme(),
            };
        }

        public static void ApplyTheme(ResourceDictionary resources, bool isDark, bool acrylicActive)
        {
            if (resources is null)
            {
                return;
            }

            if (isDark)
            {
                SetBrush(resources, "WidgetSurfaceBrush", acrylicActive
                    ? Color.FromArgb(0xB8, 0x16, 0x1B, 0x26)
                    : Color.FromArgb(0xF0, 0x16, 0x1B, 0x26));
                SetBrush(resources, "WidgetBorderBrush", Color.FromArgb(0x2A, 0xFF, 0xFF, 0xFF));
                SetBrush(resources, "CardSurfaceBrush", Color.FromArgb(0x0F, 0xFF, 0xFF, 0xFF));
                SetBrush(resources, "PopoverBackgroundBrush", Color.FromArgb(0xF2, 0x18, 0x1D, 0x29));
                SetBrush(resources, "PopoverBorderBrush", Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF));
                SetBrush(resources, "ControlSurfaceBrush", Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF));
                SetBrush(resources, "ControlHoverBrush", Color.FromArgb(0x29, 0xFF, 0xFF, 0xFF));
                SetBrush(resources, "DividerBrush", Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF));
                SetBrush(resources, "PrimaryTextBrush", Color.FromRgb(0xF8, 0xFA, 0xFC));
                SetBrush(resources, "SecondaryTextBrush", Color.FromRgb(0x94, 0xA3, 0xB8));
                SetBrush(resources, "TertiaryTextBrush", Color.FromRgb(0x64, 0x74, 0x8B));
                SetBrush(resources, "TrackBackgroundBrush", Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF));
                SetBrush(resources, "BadgeBackgroundBrush", Color.FromArgb(0x33, 0xF5, 0x9E, 0x0B));
                SetBrush(resources, "BadgeForegroundBrush", Color.FromRgb(0xF5, 0x9E, 0x0B));
                SetBrush(resources, "WarningBannerBackgroundBrush", Color.FromArgb(0x26, 0xF5, 0x9E, 0x0B));
                SetBrush(resources, "WarningBannerBorderBrush", Color.FromArgb(0x55, 0xF5, 0x9E, 0x0B));
                SetBrush(resources, "DangerBrush", Color.FromRgb(0xEF, 0x44, 0x44));
                SetBrush(resources, "AccentBrush", Color.FromRgb(0x3B, 0x82, 0xF6));
                SetBrush(resources, "AccentHoverBrush", Color.FromRgb(0x25, 0x63, 0xEB));
                SetBrush(resources, "AccentForegroundBrush", Colors.White);
                SetBrush(resources, "ToggleOffTrackBrush", Color.FromArgb(0x3B, 0xFF, 0xFF, 0xFF));
                SetBrush(resources, "ToggleThumbBrush", Colors.White);
                SetBrush(resources, "InputBackgroundBrush", Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
                SetBrush(resources, "InputBorderBrush", Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF));
            }
            else
            {
                SetBrush(resources, "WidgetSurfaceBrush", acrylicActive
                    ? Color.FromArgb(0xC8, 0xF8, 0xFA, 0xFC)
                    : Color.FromArgb(0xF5, 0xF8, 0xFA, 0xFC));
                SetBrush(resources, "WidgetBorderBrush", Color.FromArgb(0x24, 0x0F, 0x17, 0x2A));
                SetBrush(resources, "CardSurfaceBrush", Color.FromArgb(0x0D, 0x0F, 0x17, 0x2A));
                SetBrush(resources, "PopoverBackgroundBrush", Color.FromArgb(0xF7, 0xF8, 0xFA, 0xFC));
                SetBrush(resources, "PopoverBorderBrush", Color.FromArgb(0x26, 0x0F, 0x17, 0x2A));
                SetBrush(resources, "ControlSurfaceBrush", Color.FromArgb(0x10, 0x0F, 0x17, 0x2A));
                SetBrush(resources, "ControlHoverBrush", Color.FromArgb(0x1C, 0x0F, 0x17, 0x2A));
                SetBrush(resources, "DividerBrush", Color.FromArgb(0x1A, 0x0F, 0x17, 0x2A));
                SetBrush(resources, "PrimaryTextBrush", Color.FromRgb(0x0F, 0x17, 0x2A));
                SetBrush(resources, "SecondaryTextBrush", Color.FromRgb(0x47, 0x55, 0x69));
                SetBrush(resources, "TertiaryTextBrush", Color.FromRgb(0x94, 0xA3, 0xB8));
                SetBrush(resources, "TrackBackgroundBrush", Color.FromArgb(0x1F, 0x0F, 0x17, 0x2A));
                SetBrush(resources, "BadgeBackgroundBrush", Color.FromArgb(0x33, 0xF5, 0x9E, 0x0B));
                SetBrush(resources, "BadgeForegroundBrush", Color.FromRgb(0xD9, 0x77, 0x06));
                SetBrush(resources, "WarningBannerBackgroundBrush", Color.FromArgb(0x24, 0xF5, 0x9E, 0x0B));
                SetBrush(resources, "WarningBannerBorderBrush", Color.FromArgb(0x55, 0xD9, 0x77, 0x06));
                SetBrush(resources, "DangerBrush", Color.FromRgb(0xEF, 0x44, 0x44));
                SetBrush(resources, "AccentBrush", Color.FromRgb(0x25, 0x63, 0xEB));
                SetBrush(resources, "AccentHoverBrush", Color.FromRgb(0x1D, 0x4E, 0xD8));
                SetBrush(resources, "AccentForegroundBrush", Colors.White);
                SetBrush(resources, "ToggleOffTrackBrush", Color.FromArgb(0x38, 0x0F, 0x17, 0x2A));
                SetBrush(resources, "ToggleThumbBrush", Colors.White);
                SetBrush(resources, "InputBackgroundBrush", Colors.White);
                SetBrush(resources, "InputBorderBrush", Color.FromArgb(0x30, 0x0F, 0x17, 0x2A));
            }
        }

        public static Brush CreateBarBrush(double utilization, string brandHex)
        {
            Color baseColor;
            if (utilization >= 0.85)
            {
                baseColor = Color.FromRgb(0xEF, 0x44, 0x44);
            }
            else if (utilization >= 0.60)
            {
                baseColor = Color.FromRgb(0xF5, 0x9E, 0x0B);
            }
            else
            {
                baseColor = ParseHexColor(brandHex, Color.FromRgb(0x3B, 0x82, 0xF6));
            }

            Color highlightColor = Lighten(baseColor, 0.18);
            var gradient = new LinearGradientBrush(
                highlightColor,
                baseColor,
                new Point(0, 0),
                new Point(0, 1));
            gradient.Freeze();
            return gradient;
        }

        public static SolidColorBrush CreateBrandBrush(string brandHex)
        {
            Color color = ParseHexColor(brandHex, Color.FromRgb(0x3B, 0x82, 0xF6));
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        private static void SetBrush(ResourceDictionary resources, string key, Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            resources[key] = brush;
        }

        private static Color ParseHexColor(string? hex, Color fallback)
        {
            if (string.IsNullOrWhiteSpace(hex))
            {
                return fallback;
            }

            string trimmed = hex.Trim();
            if (trimmed.StartsWith('#'))
            {
                trimmed = trimmed[1..];
            }

            if (trimmed.Length == 6 &&
                byte.TryParse(trimmed[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r) &&
                byte.TryParse(trimmed[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g) &&
                byte.TryParse(trimmed[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b))
            {
                return Color.FromRgb(r, g, b);
            }

            if (trimmed.Length == 8 &&
                byte.TryParse(trimmed[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte a) &&
                byte.TryParse(trimmed[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte r8) &&
                byte.TryParse(trimmed[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte g8) &&
                byte.TryParse(trimmed[6..8], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte b8))
            {
                return Color.FromArgb(a, r8, g8, b8);
            }

            return fallback;
        }

        private static Color Lighten(Color color, double amount)
        {
            byte r = (byte)Math.Clamp(color.R + ((255 - color.R) * amount), 0, 255);
            byte g = (byte)Math.Clamp(color.G + ((255 - color.G) * amount), 0, 255);
            byte b = (byte)Math.Clamp(color.B + ((255 - color.B) * amount), 0, 255);
            return Color.FromArgb(color.A, r, g, b);
        }
    }
}
