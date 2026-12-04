using System;
using System.IO;
using System.Linq;
using IconGrid.Models;
using Newtonsoft.Json;

namespace IconGrid.Helpers.Settings;

public class ConfigManager
{
    private const string PrimaryFolderName = "IconGrid";
    private const string LegacyFolderName = "DesktopLauncherBar";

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

        // Write-to-temp + replace: a crash mid-write can otherwise leave a truncated
        // config.json, which would reset the user's layout, overlay position and settings.
        WriteFileAtomically(ConfigPath, json, ConfigPath + ".bak");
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

        // Keep a copy of the content that was just serialized (known good). File.Replace
        // would instead back up the *previous* destination, which may be the corrupt file
        // we are recovering from — leaving no usable backup for the next failure.
        if (!string.IsNullOrEmpty(backupPath))
        {
            try
            {
                File.Copy(tempPath, backupPath, overwrite: true);
            }
            catch
            {
                // A missing backup must never block the real save.
            }
        }

        // A same-volume rename is atomic: readers see either the old or the new file.
        File.Move(tempPath, path, overwrite: true);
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
