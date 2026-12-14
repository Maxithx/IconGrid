using System;
using Microsoft.Win32;

namespace IconGrid.Helpers.Hardware;

/// <summary>
/// Detects an ASUS Armoury Crate installation so the Hardware page can show its state and point
/// the user at ASUS when it is missing. Armoury Crate is the only vendor tool that exposes laptop
/// fan curves/EC values, so its presence is relevant next to the motherboard information.
/// <para>
/// Detection is read-only and covers the three ways the app appears on a machine: an MSIX package
/// (registered under the uninstall keys), the classic uninstaller entry, and its Windows service.
/// </para>
/// </summary>
public static class ArmouryCrateDetector
{
    private static readonly string[] UninstallKeys =
    {
        @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
        @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
    };

    /// <summary>True when Armoury Crate (any component) is installed.</summary>
    public static bool IsInstalled(out string? version)
    {
        version = null;

        try
        {
            foreach (var root in UninstallKeys)
            {
                using var key = Registry.LocalMachine.OpenSubKey(root);
                if (key == null)
                {
                    continue;
                }

                foreach (var subKeyName in key.GetSubKeyNames())
                {
                    using var subKey = key.OpenSubKey(subKeyName);
                    var displayName = subKey?.GetValue("DisplayName") as string;
                    if (string.IsNullOrWhiteSpace(displayName) ||
                        !displayName.Contains("Armoury Crate", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    version = subKey?.GetValue("DisplayVersion") as string;
                    return true;
                }
            }
        }
        catch
        {
            // Registry access is best-effort; a locked key must never break the page.
        }

        try
        {
            // The service is installed even when the user only has the Lite Service (MSIX UI).
            using var service = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\ArmouryCrateService");
            if (service != null)
            {
                return true;
            }
        }
        catch
        {
        }

        return IsInstalledInKnownFolder(out version);
    }

    private static bool IsInstalledInKnownFolder(out string? version)
    {
        version = null;

        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
        };

        foreach (var root in roots)
        {
            if (string.IsNullOrWhiteSpace(root))
            {
                continue;
            }

            try
            {
                if (System.IO.Directory.Exists(System.IO.Path.Combine(root, "ASUS", "ARMOURY CRATE Lite Service")))
                {
                    return true;
                }
            }
            catch
            {
            }
        }

        return false;
    }
}
