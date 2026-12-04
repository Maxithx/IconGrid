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
                var recovered = TryLoadBackup();
                if (recovered != null)
                {
                    TryWriteKnownGoodBackup(recovered);
                }

                return recovered ?? new List<LauncherItem>();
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

            try
            {
                if (File.Exists(path))
                {
                    // Single atomic rename; items.json is ~900 KB and is saved on every item
                    // change, so copying it on each save was wasteful.
                    File.Replace(tempPath, path, path + ".bak", ignoreMetadataErrors: true);
                    return;
                }

                File.Move(tempPath, path);
            }
            catch
            {
                File.Move(tempPath, path, overwrite: true);
            }
        }

        /// <summary>
        /// Writes a known-good items snapshot into the backup slot (used after recovering a
        /// truncated items.json, where the atomic replace moved the broken file into .bak).
        /// </summary>
        private void TryWriteKnownGoodBackup(List<LauncherItem> items)
        {
            try
            {
                var backupPath = _itemsFilePath + ".bak";
                var tempPath = backupPath + ".tmp";
                File.WriteAllText(tempPath, JsonSerializer.Serialize(items, new JsonSerializerOptions { WriteIndented = true }));
                File.Move(tempPath, backupPath, overwrite: true);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Failed to write items backup: " + ex);
            }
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
