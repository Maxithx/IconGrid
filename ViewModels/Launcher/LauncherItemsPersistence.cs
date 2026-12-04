using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using IconGrid.Models;

namespace IconGrid.ViewModels.Launcher
{
    public class LauncherItemsPersistence
    {
        private readonly string _dataFolder;
        private readonly string _itemsFilePath;
        private readonly string _legacyItemsFilePath;

        public LauncherItemsPersistence(string dataFolder, string legacyItemsFilePath)
        {
            _dataFolder = dataFolder;
            _itemsFilePath = Path.Combine(dataFolder, "items.json");
            _legacyItemsFilePath = legacyItemsFilePath;
        }

        public void Save(IEnumerable<LauncherItem> items)
        {
            try
            {
                Directory.CreateDirectory(_dataFolder);
                var options = new JsonSerializerOptions { WriteIndented = true };
                var json = JsonSerializer.Serialize(items.ToList(), options);

                // Write-to-temp + replace keeps items.json complete even if the process is
                // killed mid-save. A truncated items.json used to load as an empty list,
                // which looks exactly like "all my shortcuts are gone".
                WriteAtomically(_itemsFilePath, json);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Failed to save items: " + ex);
            }
        }

        public List<LauncherItem> Load()
        {
            try
            {
                if (!File.Exists(_itemsFilePath))
                    return new List<LauncherItem>();

                var json = File.ReadAllText(_itemsFilePath);
                return JsonSerializer.Deserialize<List<LauncherItem>>(json) ?? new List<LauncherItem>();
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Failed to load items: " + ex);

                // Prefer the last known good snapshot over silently starting empty.
                return TryLoadBackup() ?? new List<LauncherItem>();
            }
        }

        private List<LauncherItem>? TryLoadBackup()
        {
            try
            {
                var backupPath = _itemsFilePath + ".bak";
                if (!File.Exists(backupPath))
                    return null;

                var json = File.ReadAllText(backupPath);
                return JsonSerializer.Deserialize<List<LauncherItem>>(json);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Failed to load items backup: " + ex);
                return null;
            }
        }

        private static void WriteAtomically(string path, string content)
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            var tempPath = path + ".tmp";
            File.WriteAllText(tempPath, content);

            // Back up the content we just serialized (known good), then swap it in with a
            // same-volume rename so a crash can never leave a truncated items.json.
            try
            {
                File.Copy(tempPath, path + ".bak", overwrite: true);
            }
            catch
            {
                // A missing backup must never block the real save.
            }

            File.Move(tempPath, path, overwrite: true);
        }

        public void MigrateLegacyIfNeeded()
        {
            try
            {
                if (File.Exists(_itemsFilePath) || !File.Exists(_legacyItemsFilePath))
                    return;

                Directory.CreateDirectory(_dataFolder);
                File.Copy(_legacyItemsFilePath, _itemsFilePath, overwrite: false);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Failed to migrate legacy items: " + ex);
            }
        }
    }
}
