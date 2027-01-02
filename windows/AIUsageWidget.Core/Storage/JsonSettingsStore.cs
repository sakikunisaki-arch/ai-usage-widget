using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AIUsageWidget.Core.Models;

namespace AIUsageWidget.Core.Storage;

public sealed class JsonSettingsStore
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public string BaseDirectory { get; }

    private string SettingsPath => Path.Combine(BaseDirectory, "settings.json");

    private string SnapshotPath => Path.Combine(BaseDirectory, "snapshot.json");

    public JsonSettingsStore(string? baseDirectory = null)
    {
        BaseDirectory = string.IsNullOrWhiteSpace(baseDirectory)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AIUsageWidget")
            : baseDirectory;
    }

    public AppSettings LoadSettings()
    {
        if (!File.Exists(SettingsPath))
        {
            return new AppSettings();
        }

        try
        {
            var json = File.ReadAllText(SettingsPath, Utf8NoBom);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, SerializerOptions);
            return NormalizeSettings(settings ?? new AppSettings());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return new AppSettings();
        }
    }

    public void SaveSettings(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var normalized = NormalizeSettings(settings.Clone());
        WriteJsonAtomic(SettingsPath, normalized);
    }

    public UsageSnapshot? LoadSnapshot()
    {
        if (!File.Exists(SnapshotPath))
        {
            return null;
        }

        try
        {
            var json = File.ReadAllText(SnapshotPath, Utf8NoBom);
            var snapshot = JsonSerializer.Deserialize<UsageSnapshot>(json, SerializerOptions);
            if (snapshot is null || snapshot.Services is null)
            {
                return null;
            }

            return snapshot;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return null;
        }
    }

    public void SaveSnapshot(UsageSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        WriteJsonAtomic(SnapshotPath, snapshot);
    }

    private static AppSettings NormalizeSettings(AppSettings settings)
    {
        if (settings.EnabledServices is null)
        {
            settings.EnabledServices = [.. ServiceIdExtensions.All];
        }
        else
        {
            var seen = new HashSet<ServiceId>();
            var deduped = new List<ServiceId>(settings.EnabledServices.Count);
            foreach (var service in settings.EnabledServices)
            {
                if (Enum.IsDefined(service) && seen.Add(service))
                {
                    deduped.Add(service);
                }
            }

            settings.EnabledServices = deduped;
        }

        if (settings.RefreshIntervalMinutes < 1)
        {
            settings.RefreshIntervalMinutes = 5;
        }

        settings.CustomAgyPath ??= "";

        if (!Enum.IsDefined(settings.WidgetSize))
        {
            settings.WidgetSize = WidgetSizePreset.Medium;
        }

        if (!Enum.IsDefined(settings.PositionMode))
        {
            settings.PositionMode = WidgetPositionMode.DesktopBottom;
        }

        if (!Enum.IsDefined(settings.ThemeMode))
        {
            settings.ThemeMode = WidgetThemeMode.System;
        }

        if (settings.WidgetLeft is double left && !double.IsFinite(left))
        {
            settings.WidgetLeft = null;
        }

        if (settings.WidgetTop is double top && !double.IsFinite(top))
        {
            settings.WidgetTop = null;
        }

        return settings;
    }

    private void WriteJsonAtomic<T>(string targetPath, T value)
    {
        Directory.CreateDirectory(BaseDirectory);
        var tempPath = Path.Combine(
            BaseDirectory,
            $".{Path.GetFileName(targetPath)}.{Guid.NewGuid():N}.tmp");

        try
        {
            var json = JsonSerializer.Serialize(value, SerializerOptions);
            File.WriteAllText(tempPath, json, Utf8NoBom);
            File.Move(tempPath, targetPath, overwrite: true);
        }
        catch
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch
            {
                // Ignore temp cleanup failures.
            }

            throw;
        }
    }
}
