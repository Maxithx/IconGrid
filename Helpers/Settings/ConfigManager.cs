using System;
using System.IO;
using System.Linq;
using System.Threading;
using IconGrid.Models;
using Newtonsoft.Json;

namespace IconGrid.Helpers.Settings;

public class ConfigManager
{
    private const string PrimaryFolderName = "IconGrid";
    private const string LegacyFolderName = "DesktopLauncherBar";

    // Same retry budget as the monitor agent's state writes: antivirus scanners and sync
    // clients hold handles on freshly written files for a few milliseconds.
    private const int AtomicWriteRetryCount = 8;
    private const int AtomicWriteRetryDelayMs = 6;

    public string BaseDirectory { get; }
    public string ConfigPath { get; }

    public ConfigManager()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        BaseDirectory = Path.Combine(appData, PrimaryFolderName);
        var legacyDirectory = Path.Combine(appData, LegacyFolderName);

        // Ensure base dir exists and migrate any legacy data if missing.
        Directory.CreateDirectory(BaseDirectory);
        if (Directory.Exists(legacyDirectory))
        {
            foreach (var fileName in new[] { "config.json", "items.json" })
            {
                CopyIfMissing(Path.Combine(legacyDirectory, fileName), Path.Combine(BaseDirectory, fileName));
            }

            // Migrate icon pack if the new location is missing or empty.
            var legacyPack = Path.Combine(legacyDirectory, "IconPack");
            var targetPack = Path.Combine(BaseDirectory, "IconPack");
            CopyDirectoryIfMissing(legacyPack, targetPack);
        }

        ConfigPath = Path.Combine(BaseDirectory, "config.json");
    }

    public ConfigModel LoadConfig()
    {
        try
        {
            if (!File.Exists(ConfigPath))
            {
                var defaultConfig = ConfigModel.CreateDefault();
                SaveConfig(defaultConfig);
                return defaultConfig;
            }

            var json = File.ReadAllText(ConfigPath);
            var config = JsonConvert.DeserializeObject<ConfigModel>(json);
            if (config != null)
            {
                return config;
            }

            throw new InvalidDataException("config.json contained no usable configuration.");
        }
        catch
        {
            // A truncated/corrupt config (for example a crash or power loss during an
            // older non-atomic write) must not silently reset every setting to defaults.
            // Prefer the last good backup that SaveConfig keeps next to the real file.
            var recovered = TryLoadBackup();
            if (recovered != null)
            {
                SaveConfig(recovered);

                // The atomic replace moved the corrupt file into the backup slot; put the
                // known-good content back so a second corruption can still be recovered.
                TryWriteKnownGoodBackup(recovered);
                return recovered;
            }

            var fallback = ConfigModel.CreateDefault();
            SaveConfig(fallback);
            return fallback;
        }
    }

    public void SaveConfig(ConfigModel config)
    {
        var json = JsonConvert.SerializeObject(config, Formatting.Indented);

        // An unchanged configuration is not rewritten: callers save on every settings
        // tick and from several code paths, and each save costs a ~25 KB temp file plus
        // an atomic replace. The cached content is verified against the file on disk so a
        // change written by another IconGrid process is never silently ignored.
        if (IsAlreadyOnDisk(ConfigPath, json))
        {
            return;
        }

        // Write-to-temp + replace: a crash mid-write can otherwise leave a truncated
        // config.json, which would reset the user's layout, overlay position and settings.
        WriteFileAtomically(ConfigPath, json, ConfigPath + ".bak");

        _lastWrittenPath = ConfigPath;
        _lastWrittenContent = json;
    }

    private static string? _lastWrittenPath;
    private static string? _lastWrittenContent;

    private static bool IsAlreadyOnDisk(string path, string content)
    {
        if (!string.Equals(_lastWrittenPath, path, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(_lastWrittenContent, content, StringComparison.Ordinal))
        {
            return false;
        }

        try
        {
            return File.Exists(path) && File.ReadAllText(path) == content;
        }
        catch
        {
            return false;
        }
    }

    private ConfigModel? TryLoadBackup()
    {
        try
        {
            var backupPath = ConfigPath + ".bak";
            if (!File.Exists(backupPath))
            {
                return null;
            }

            var json = File.ReadAllText(backupPath);
            return JsonConvert.DeserializeObject<ConfigModel>(json);
        }
        catch
        {
            return null;
        }
    }

    private static void WriteFileAtomically(string path, string content, string? backupPath = null)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = path + ".tmp";
        File.WriteAllText(tempPath, content);

        for (var attempt = 0; attempt < AtomicWriteRetryCount; attempt++)
        {
            try
            {
                if (File.Exists(path))
                {
                    // File.Replace is a single atomic rename and keeps the previous file as the
                    // backup. It is also cheap: config.json/items.json are saved on every slider
                    // tick, so copying the file on every save was a waste.
                    File.Replace(tempPath, path, backupPath, ignoreMetadataErrors: true);
                    return;
                }

                File.Move(tempPath, path);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A transient lock (antivirus, sync client, a reader still closing the file)
                // must not turn into a lost save or an unhandled exception in the caller.
                if (attempt < AtomicWriteRetryCount - 1)
                {
                    Thread.Sleep(AtomicWriteRetryDelayMs);
                    continue;
                }

                // Last resort after the retries: a plain overwrite still leaves a complete
                // destination, even on a filesystem without ReplaceFile support.
                File.Move(tempPath, path, overwrite: true);
                return;
            }
        }
    }

    /// <summary>
    /// Writes a known-good copy of the configuration into the backup slot. Called after
    /// recovering from a corrupt config.json, where the atomic replace would otherwise have
    /// moved the corrupt file into the backup.
    /// </summary>
    private void TryWriteKnownGoodBackup(ConfigModel config)
    {
        try
        {
            var backupPath = ConfigPath + ".bak";
            var tempPath = backupPath + ".tmp";
            File.WriteAllText(tempPath, JsonConvert.SerializeObject(config, Formatting.Indented));
            File.Move(tempPath, backupPath, overwrite: true);
        }
        catch
        {
            // A missing backup must never block startup.
        }
    }

    private static void CopyIfMissing(string sourcePath, string targetPath)
    {
        try
        {
            if (!File.Exists(sourcePath) || File.Exists(targetPath))
            {
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
            File.Copy(sourcePath, targetPath, overwrite: false);
        }
        catch
        {
            // best-effort migration; ignore errors
        }
    }

    private static void CopyDirectoryIfMissing(string sourceDir, string targetDir)
    {
        try
        {
            if (!Directory.Exists(sourceDir))
            {
                return;
            }

            var targetHasFiles = Directory.Exists(targetDir) &&
                                 Directory.EnumerateFileSystemEntries(targetDir).Any();
            if (targetHasFiles)
            {
                return;
            }

            foreach (var dirPath in Directory.GetDirectories(sourceDir, "*", SearchOption.AllDirectories))
            {
                Directory.CreateDirectory(dirPath.Replace(sourceDir, targetDir));
            }

            foreach (var filePath in Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories))
            {
                var targetPath = filePath.Replace(sourceDir, targetDir);
                Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
                File.Copy(filePath, targetPath, overwrite: false);
            }
        }
        catch
        {
            // best-effort migration; ignore errors
        }
    }
}
