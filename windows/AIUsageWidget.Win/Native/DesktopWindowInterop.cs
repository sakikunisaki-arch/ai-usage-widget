using System;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using AIUsageWidget.Core.Models;
using Microsoft.Win32;

namespace AIUsageWidget.Win.Native;

public static class DesktopWindowInterop
{
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TOOLWINDOW = 0x00000080L;
    private const long WS_EX_APPWINDOW = 0x00040000L;

    private const int WM_WINDOWPOSCHANGING = 0x0046;
    private const int WM_SYSCOMMAND = 0x0112;
    private const int SC_MINIMIZE = 0xF020;

    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_FRAMECHANGED = 0x0020;

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1 = 19;
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_SYSTEMBACKDROP_TYPE = 38;

    private const int DWMWCP_ROUND = 2;
    private const int DWMSBT_NONE = 1;
    private const int DWMSBT_TRANSIENTWINDOW = 3;

    private static readonly IntPtr HWND_BOTTOM = new IntPtr(1);
    private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);

    private static readonly ConcurrentDictionary<IntPtr, WindowHookState> HookStates = new();

    private sealed class WindowHookState
    {
        public WidgetPositionMode PositionMode { get; set; }
        public HwndSourceHook? Hook { get; set; }
        public HwndSource? Source { get; set; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINDOWPOS
    {
        public IntPtr hwnd;
        public IntPtr hwndInsertAfter;
        public int x;
        public int y;
        public int cx;
        public int cy;
        public uint flags;
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLong", SetLastError = true)]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLong", SetLastError = true)]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int X,
        int Y,
        int cx,
        int cy,
        uint uFlags);

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(
        IntPtr hwnd,
        int attr,
        ref int attrValue,
        int attrSize);

    private static IntPtr GetWindowLongPtrCompat(IntPtr hWnd, int nIndex)
    {
        return IntPtr.Size == 8
            ? GetWindowLongPtr64(hWnd, nIndex)
            : new IntPtr(GetWindowLong32(hWnd, nIndex));
    }

    private static IntPtr SetWindowLongPtrCompat(IntPtr hWnd, int nIndex, IntPtr dwNewLong)
    {
        return IntPtr.Size == 8
            ? SetWindowLongPtr64(hWnd, nIndex, dwNewLong)
            : new IntPtr(SetWindowLong32(hWnd, nIndex, dwNewLong.ToInt32()));
    }

    public static bool IsWindows11OrGreater()
    {
        return Environment.OSVersion.Platform == PlatformID.Win32NT
            && Environment.OSVersion.Version.Build >= 22000;
    }

    public static bool IsWindows11_22H2OrGreater()
    {
        return Environment.OSVersion.Platform == PlatformID.Win32NT
            && Environment.OSVersion.Version.Build >= 22621;
    }

    public static bool IsWindowsLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                writable: false);
            var raw = key?.GetValue("AppsUseLightTheme");
            if (raw is int intValue)
            {
                return intValue != 0;
            }
            if (raw != null)
            {
                return Convert.ToInt32(raw) != 0;
            }
        }
        catch
        {
            // Default to dark theme on registry access errors.
        }

        return false;
    }

    public static bool ApplyBackdropAndTheme(Window window, bool isDarkTheme, bool useAcrylic = true)
    {
        if (window is null)
        {
            throw new ArgumentNullException(nameof(window));
        }

        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            int darkValue = isDarkTheme ? 1 : 0;
            int darkHr = DwmSetWindowAttribute(
                hwnd,
                DWMWA_USE_IMMERSIVE_DARK_MODE,
                ref darkValue,
                Marshal.SizeOf<int>());

            if (darkHr != 0)
            {
                DwmSetWindowAttribute(
                    hwnd,
                    DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1,
                    ref darkValue,
                    Marshal.SizeOf<int>());
            }

            if (IsWindows11OrGreater())
            {
                int cornerPreference = DWMWCP_ROUND;
                DwmSetWindowAttribute(
                    hwnd,
                    DWMWA_WINDOW_CORNER_PREFERENCE,
                    ref cornerPreference,
                    Marshal.SizeOf<int>());
            }

            if (IsWindows11_22H2OrGreater())
            {
                int backdropType = useAcrylic ? DWMSBT_TRANSIENTWINDOW : DWMSBT_NONE;
                int backdropHr = DwmSetWindowAttribute(
                    hwnd,
                    DWMWA_SYSTEMBACKDROP_TYPE,
                    ref backdropType,
                    Marshal.SizeOf<int>());

                return useAcrylic && backdropHr == 0;
            }
        }
        catch
        {
            return false;
        }

        return false;
    }

    public static void ApplyDesktopWidgetStyles(
        Window window,
        WidgetPositionMode positionMode,
        bool isDarkTheme,
        out bool acrylicApplied)
    {
        if (window is null)
        {
            throw new ArgumentNullException(nameof(window));
        }

        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
        {
            acrylicApplied = false;
            return;
        }

        IntPtr exStyle = GetWindowLongPtrCompat(hwnd, GWL_EXSTYLE);
        long updatedExStyle = (exStyle.ToInt64() | WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW;
        SetWindowLongPtrCompat(hwnd, GWL_EXSTYLE, new IntPtr(updatedExStyle));

        EnsureHookAttached(window, hwnd, positionMode);

        acrylicApplied = ApplyBackdropAndTheme(window, isDarkTheme, useAcrylic: true);
        UpdatePositionMode(window, positionMode);
    }

    public static void UpdatePositionMode(Window window, WidgetPositionMode positionMode)
    {
        if (window is null)
        {
            throw new ArgumentNullException(nameof(window));
        }

        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd != IntPtr.Zero)
        {
            EnsureHookAttached(window, hwnd, positionMode);
        }

        if (positionMode == WidgetPositionMode.AlwaysOnTop)
        {
            window.Topmost = true;
            if (hwnd != IntPtr.Zero)
            {
                SetWindowPos(
                    hwnd,
                    HWND_TOPMOST,
                    0,
                    0,
                    0,
                    0,
                    SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_FRAMECHANGED);
            }
        }
        else
        {
            window.Topmost = false;
            if (hwnd != IntPtr.Zero)
            {
                SetWindowPos(
                    hwnd,
                    HWND_BOTTOM,
                    0,
                    0,
                    0,
                    0,
                    SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_FRAMECHANGED);
            }
        }
    }

    public static void SendToBottom(Window window)
    {
        if (window is null)
        {
            throw new ArgumentNullException(nameof(window));
        }

        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        SetWindowPos(
            hwnd,
            HWND_BOTTOM,
            0,
            0,
            0,
            0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    private static void EnsureHookAttached(Window window, IntPtr hwnd, WidgetPositionMode positionMode)
    {
        var state = HookStates.GetOrAdd(hwnd, _ => new WindowHookState { PositionMode = positionMode });
        state.PositionMode = positionMode;

        if (state.Hook != null)
        {
            return;
        }

        var source = HwndSource.FromHwnd(hwnd);
        if (source == null)
        {
            return;
        }

        HwndSourceHook hook = WndProc;
        source.AddHook(hook);
        state.Source = source;
        state.Hook = hook;

        window.Closed += (_, _) =>
        {
            if (HookStates.TryRemove(hwnd, out var removed) && removed.Source != null && removed.Hook != null)
            {
                try
                {
                    removed.Source.RemoveHook(removed.Hook);
                }
                catch
                {
                    // Ignore teardown errors if the HWND source is already disposed.
                }
            }
        };
    }

    private static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_WINDOWPOSCHANGING && lParam != IntPtr.Zero)
        {
            if (HookStates.TryGetValue(hwnd, out var state)
                && state.PositionMode == WidgetPositionMode.DesktopBottom)
            {
                var pos = Marshal.PtrToStructure<WINDOWPOS>(lParam);
                if ((pos.flags & SWP_NOZORDER) == 0 && pos.hwndInsertAfter != HWND_BOTTOM)
                {
                    pos.hwndInsertAfter = HWND_BOTTOM;
                    Marshal.StructureToPtr(pos, lParam, fDeleteOld: false);
                }
            }
        }
        else if (msg == WM_SYSCOMMAND)
        {
            int command = (int)(wParam.ToInt64() & 0xFFF0);
            if (command == SC_MINIMIZE)
            {
                handled = true;
                return IntPtr.Zero;
            }
        }

        return IntPtr.Zero;
    }
}
