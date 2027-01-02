using System;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace AIUsageWidget.Win.Services;

public static class StartupManager
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppValueName = "AIUsageWidget";
    private const string UserShellFoldersKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders";
    private const string DownloadsFolderGuid = "{374DE290-123F-4565-9164-39C4925E467B}";

    public static string? GetCurrentExecutablePath()
    {
        string? processPath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(processPath))
        {
            return processPath;
        }

        try
        {
            return Process.GetCurrentProcess().MainModule?.FileName;
        }
        catch
        {
            return null;
        }
    }

    public static bool IsLaunchAtLoginEnabled()
    {
        string? currentExe = GetCurrentExecutablePath();
        if (string.IsNullOrWhiteSpace(currentExe))
        {
            return false;
        }

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            var rawValue = key?.GetValue(AppValueName) as string;
            if (string.IsNullOrWhiteSpace(rawValue))
            {
                return false;
            }

            string registeredPath = UnquotePath(rawValue);
            if (string.IsNullOrWhiteSpace(registeredPath))
            {
                return false;
            }

            string normalizedCurrent = NormalizeFullPath(currentExe);
            string normalizedRegistered = NormalizeFullPath(registeredPath);
            return string.Equals(normalizedCurrent, normalizedRegistered, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public static void SetLaunchAtLogin(bool enabled)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
            ?? Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);

        if (key == null)
        {
            throw new InvalidOperationException("レジストリの自動起動キーを開けませんでした。");
        }

        if (enabled)
        {
            string? exePath = GetCurrentExecutablePath();
            if (string.IsNullOrWhiteSpace(exePath))
            {
                throw new InvalidOperationException("現在の実行ファイルパスを取得できませんでした。");
            }

            key.SetValue(AppValueName, $"\"{exePath}\"", RegistryValueKind.String);
        }
        else
        {
            key.DeleteValue(AppValueName, throwOnMissingValue: false);
        }
    }

    public static bool IsRunningFromVolatileLocation()
    {
        string? exePath = GetCurrentExecutablePath();
        if (string.IsNullOrWhiteSpace(exePath))
        {
            return false;
        }

        string fullExePath = NormalizeFullPath(exePath);

        string tempPath = NormalizeDirectoryPath(Path.GetTempPath());
        if (!string.IsNullOrEmpty(tempPath)
            && fullExePath.StartsWith(tempPath, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string? downloadsPath = GetDownloadsFolderPath();
        if (!string.IsNullOrEmpty(downloadsPath))
        {
            string normalizedDownloads = NormalizeDirectoryPath(downloadsPath);
            if (fullExePath.StartsWith(normalizedDownloads, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string? GetDownloadsFolderPath()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(UserShellFoldersKeyPath, writable: false);
            if (key?.GetValue(DownloadsFolderGuid) is string raw && !string.IsNullOrWhiteSpace(raw))
            {
                return Environment.ExpandEnvironmentVariables(raw);
            }
        }
        catch
        {
            // Fall back to default %USERPROFILE%\Downloads.
        }

        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(userProfile))
        {
            return null;
        }

        return Path.Combine(userProfile, "Downloads");
    }

    private static string UnquotePath(string value)
    {
        string trimmed = value.Trim();
        if (trimmed.StartsWith("\"", StringComparison.Ordinal))
        {
            int endQuote = trimmed.IndexOf('"', 1);
            if (endQuote > 1)
            {
                return trimmed.Substring(1, endQuote - 1);
            }
            return trimmed.Trim('"');
        }

        return trimmed;
    }

    private static string NormalizeFullPath(string path)
    {
        try
        {
            return Path.GetFullPath(path.Trim());
        }
        catch
        {
            return path.Trim();
        }
    }

    private static string NormalizeDirectoryPath(string dirPath)
    {
        string normalized = NormalizeFullPath(dirPath);
        if (!normalized.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal))
        {
            normalized += Path.DirectorySeparatorChar;
        }
        return normalized;
    }
}
