using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AIUsageWidget.Core.Models;
using AIUsageWidget.Core.Parsing;

namespace AIUsageWidget.Win.Services;

public sealed class AntigravityProvider : IUsageProvider
{
    private const string InstallCommand = "irm https://antigravity.google/cli/install.ps1 | iex";
    private readonly Func<string> _getCustomAgyPath;

    public ServiceId ServiceId => ServiceId.Antigravity;

    public AntigravityProvider(Func<string>? getCustomAgyPath = null)
    {
        _getCustomAgyPath = getCustomAgyPath ?? (() => string.Empty);
    }

    public static string NormalizePath(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        string trimmed = raw.Trim().Trim('"', '\'').Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return string.Empty;
        }

        string expanded = Environment.ExpandEnvironmentVariables(trimmed);
        if (expanded == "~" || expanded.StartsWith("~/", StringComparison.Ordinal) || expanded.StartsWith(@"~\", StringComparison.Ordinal))
        {
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrEmpty(userProfile))
            {
                expanded = expanded.Length == 1
                    ? userProfile
                    : Path.Combine(userProfile, expanded.Substring(2));
            }
        }

        return expanded;
    }

    public string? ResolveAgyBinaryPath()
    {
        string customRaw = _getCustomAgyPath() ?? string.Empty;
        string custom = NormalizePath(customRaw);
        if (!string.IsNullOrEmpty(custom) && File.Exists(custom))
        {
            return custom;
        }

        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        var candidates = new List<string>();
        if (!string.IsNullOrEmpty(localAppData))
        {
            candidates.Add(Path.Combine(localAppData, "agy", "bin", "agy.exe"));
        }
        if (!string.IsNullOrEmpty(userProfile))
        {
            candidates.Add(Path.Combine(userProfile, ".local", "bin", "agy.exe"));
            candidates.Add(Path.Combine(userProfile, ".antigravity", "antigravity", "bin", "agy.exe"));
        }
        if (!string.IsNullOrEmpty(localAppData))
        {
            candidates.Add(Path.Combine(localAppData, "Programs", "Antigravity", "resources", "app", "bin", "agy.cmd"));
            candidates.Add(Path.Combine(localAppData, "Programs", "Antigravity", "resources", "app", "bin", "agy.exe"));
        }
        if (!string.IsNullOrEmpty(appData))
        {
            candidates.Add(Path.Combine(appData, "npm", "agy.cmd"));
        }

        foreach (string candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return ResolveViaWhere("agy");
    }

    public async Task<ServiceUsage> FetchUsageAsync(CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        string? agyPath = ResolveAgyBinaryPath();
        if (string.IsNullOrEmpty(agyPath))
        {
            return ServiceUsage.Unavailable(
                ServiceId.Antigravity,
                "agy CLI が見つかりません（設定でパス指定または agy を導入してください）",
                now);
        }

        try
        {
            string output = await RunProcessAsync(agyPath, cancellationToken).ConfigureAwait(false);
            return AntigravityUsageParser.ParseCliOutput(output, now);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return ServiceUsage.Unavailable(
                ServiceId.Antigravity,
                $"agy 実行エラー: {ex.Message}",
                now);
        }
    }

    public void LaunchAgyInPowerShell()
    {
        string? agyPath = ResolveAgyBinaryPath();
        string psScript;

        if (!string.IsNullOrEmpty(agyPath))
        {
            string escapedPath = agyPath.Replace("'", "''", StringComparison.Ordinal);
            psScript = $"Write-Host 'Launching Antigravity CLI: {escapedPath}' -ForegroundColor Cyan; & '{escapedPath}'";
        }
        else
        {
            psScript =
                "Write-Host 'Antigravity CLI (agy) が見つかりませんでした。以下のコマンドでインストールできます:' -ForegroundColor Yellow; " +
                $"Write-Host '{InstallCommand}' -ForegroundColor Cyan";
        }

        string encodedCommand = Convert.ToBase64String(Encoding.Unicode.GetBytes(psScript));
        string? wtPath = ResolveWindowsTerminalPath();

        if (!string.IsNullOrEmpty(wtPath))
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = wtPath,
                    Arguments = $"powershell.exe -NoExit -EncodedCommand {encodedCommand}",
                    UseShellExecute = true
                });
                return;
            }
            catch
            {
                // Fall back to classic PowerShell window.
            }
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoExit -EncodedCommand {encodedCommand}",
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore shell launch errors if PowerShell cannot be started.
        }
    }

    private static async Task<string> RunProcessAsync(string agyPath, CancellationToken cancellationToken)
    {
        bool isBatchScript = agyPath.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase)
            || agyPath.EndsWith(".bat", StringComparison.OrdinalIgnoreCase);

        var startInfo = new ProcessStartInfo
        {
            FileName = isBatchScript ? "cmd.exe" : agyPath,
            Arguments = isBatchScript
                ? $"/c \"\"{agyPath}\" -p /usage --output-format json\""
                : "-p /usage --output-format json",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
        {
            throw new InvalidOperationException("agy プロセスを起動できませんでした");
        }

        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(45));

        try
        {
            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch
            {
                // Ignore kill errors if process already exited.
            }

            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            throw new TimeoutException("タイムアウトしました");
        }

        string stdout = await stdoutTask.ConfigureAwait(false);
        string stderr = await stderrTask.ConfigureAwait(false);

        if (process.ExitCode != 0 && string.IsNullOrWhiteSpace(stdout))
        {
            string message = string.IsNullOrWhiteSpace(stderr)
                ? $"終了コード {process.ExitCode}"
                : stderr.Trim();
            throw new InvalidOperationException(message);
        }

        return stdout;
    }

    private static string? ResolveWindowsTerminalPath()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrEmpty(localAppData))
        {
            string candidate = Path.Combine(localAppData, "Microsoft", "WindowsApps", "wt.exe");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return ResolveViaWhere("wt.exe");
    }

    private static string? ResolveViaWhere(string commandName)
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = "where.exe",
                Arguments = commandName,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return null;
            }

            string stdout = process.StandardOutput.ReadToEnd();
            if (!process.WaitForExit(5000))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch
                {
                    // Ignore kill failure.
                }
                return null;
            }

            if (process.ExitCode != 0 || string.IsNullOrWhiteSpace(stdout))
            {
                return null;
            }

            string? fallback = null;
            using var reader = new StringReader(stdout);
            string? line;
            while ((line = reader.ReadLine()) != null)
            {
                string trimmed = line.Trim();
                if (string.IsNullOrEmpty(trimmed) || !File.Exists(trimmed))
                {
                    continue;
                }

                // Prefer Windows executable extensions (.exe/.cmd/.bat/.com) over extensionless shims (e.g., npm).
                if (trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                    || trimmed.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase)
                    || trimmed.EndsWith(".bat", StringComparison.OrdinalIgnoreCase)
                    || trimmed.EndsWith(".com", StringComparison.OrdinalIgnoreCase))
                {
                    return trimmed;
                }

                fallback ??= trimmed;
            }

            return fallback;
        }
        catch
        {
            return null;
        }
    }
}
