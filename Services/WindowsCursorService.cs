
using Microsoft.Win32;
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Collections.Generic;
using System.ComponentModel;

namespace NOVACursors.Services;

public static class WindowsCursorService
{
    private const uint SPI_SETCURSORS = 0x0057;
    private const uint WM_SETTINGCHANGE = 0x001A;
    private const uint SMTO_ABORTIFHUNG = 0x0002;

    private static readonly IntPtr HWND_BROADCAST =
        new IntPtr(0xffff);

    private const string RegistryPath =
        @"Control Panel\Cursors";

    private const string AccessibilityPath =
        @"Software\Microsoft\Accessibility";

    private static readonly string[] Roles =
    {
        "Arrow", "Help", "AppStarting", "Wait", "Crosshair",
        "IBeam", "NWPen", "No", "SizeNS", "SizeWE",
        "SizeNWSE", "SizeNESW", "SizeAll", "UpArrow", "Hand"
    };

    private static readonly string[] ValuesToBackup =
        Roles.Append("Scheme Source")
             .Append("CursorBaseSize")
             .ToArray();

    private sealed class RegistryEntry
    {
        public bool Exists { get; set; }
        public string? Value { get; set; }

        public RegistryValueKind Kind { get; set; } =
            RegistryValueKind.String;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SystemParametersInfo(
        uint action,
        uint param,
        IntPtr data,
        uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode,
        SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(
        IntPtr hWnd,
        uint Msg,
        UIntPtr wParam,
        string lParam,
        uint fuFlags,
        uint uTimeout,
        out UIntPtr lpdwResult);

    private static string BackupPath(string folder) =>
        Path.Combine(folder, "windows-cursors-backup.json");

    private static string AccessibilityBackupPath(string folder) =>
        Path.Combine(folder, "windows-accessibility-backup.json");

    private static void SaveBackupOnce(string folder)
    {
        string path = BackupPath(folder);

        if (File.Exists(path))
            return;

        using var key = Registry.CurrentUser.OpenSubKey(
            RegistryPath,
            writable: false);

        var backup = new Dictionary<string, RegistryEntry>(
            StringComparer.OrdinalIgnoreCase);

        foreach (string name in ValuesToBackup)
        {
            if (key == null ||
                !key.GetValueNames().Contains(
                    name,
                    StringComparer.OrdinalIgnoreCase))
            {
                backup[name] = new RegistryEntry
                {
                    Exists = false
                };

                continue;
            }

            var kind = key.GetValueKind(name);

            var value = key.GetValue(
                name,
                null,
                RegistryValueOptions.DoNotExpandEnvironmentNames);

            backup[name] = new RegistryEntry
            {
                Exists = true,
                Value = value?.ToString(),
                Kind = kind
            };
        }

        Directory.CreateDirectory(folder);

        File.WriteAllText(
            path,
            JsonSerializer.Serialize(
                backup,
                new JsonSerializerOptions
                {
                    WriteIndented = true
                }));
    }

    private static void SaveAccessibilityBackupOnce(string folder)
    {
        string path = AccessibilityBackupPath(folder);

        if (File.Exists(path))
            return;

        using var key = Registry.CurrentUser.OpenSubKey(
            AccessibilityPath,
            writable: false);

        const string name = "CursorSize";

        var backup = new Dictionary<string, RegistryEntry>(
            StringComparer.OrdinalIgnoreCase);

        if (key == null ||
            !key.GetValueNames().Contains(
                name,
                StringComparer.OrdinalIgnoreCase))
        {
            backup[name] = new RegistryEntry
            {
                Exists = false
            };
        }
        else
        {
            backup[name] = new RegistryEntry
            {
                Exists = true,
                Value = key.GetValue(name)?.ToString(),
                Kind = key.GetValueKind(name)
            };
        }

        Directory.CreateDirectory(folder);

        File.WriteAllText(
            path,
            JsonSerializer.Serialize(
                backup,
                new JsonSerializerOptions
                {
                    WriteIndented = true
                }));
    }

    // Schreibt die Größenstufe und aktualisiert Windows.
    public static void SetWindowsPointerSize(int level)
    {
        SetWindowsPointerSizeCore(level);
        RefreshCursors();
    }

    private static void SetWindowsPointerSizeCore(int level)
    {
        level = Math.Clamp(level, 1, 15);

        using var key = Registry.CurrentUser.CreateSubKey(
            AccessibilityPath);

        if (key == null)
        {
            throw new InvalidOperationException(
                "Die Windows-Zeigereinstellungen konnten nicht geöffnet werden.");
        }

        key.SetValue(
            "CursorSize",
            level,
            RegistryValueKind.DWord);
    }

    public static bool IsCursorApplied(string cursorFile)
    {
        if (!File.Exists(cursorFile))
            return false;

        using var key = Registry.CurrentUser.OpenSubKey(
            RegistryPath,
            writable: false);

        if (key == null)
            return false;

        string expectedPath = Path.GetFullPath(cursorFile);

        foreach (string role in Roles)
        {
            string? current = key.GetValue(role)?.ToString();

            if (string.IsNullOrWhiteSpace(current))
                return false;

            try
            {
                if (!string.Equals(
                    Path.GetFullPath(current),
                    expectedPath,
                    StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }
            catch
            {
                return false;
            }
        }

        return true;
    }

    public static bool IsWindowsDefaultActive(string appDataFolder)
    {
        string backupPath = BackupPath(appDataFolder);

        if (!File.Exists(backupPath))
            return true;

        try
        {
            var backup =
                JsonSerializer.Deserialize<Dictionary<string, RegistryEntry>>(
                    File.ReadAllText(backupPath));

            if (backup == null)
                return false;

            using var key = Registry.CurrentUser.OpenSubKey(
                RegistryPath,
                writable: false);

            if (key == null)
                return false;

            if (!backup.TryGetValue("Arrow", out var arrow))
                return false;

            bool currentExists = key.GetValueNames().Contains(
                "Arrow",
                StringComparer.OrdinalIgnoreCase);

            if (arrow.Exists != currentExists)
                return false;

            if (!arrow.Exists)
                return true;

            string? current = key.GetValue(
                "Arrow",
                null,
                RegistryValueOptions.DoNotExpandEnvironmentNames
            )?.ToString();

            return string.Equals(
                arrow.Value ?? string.Empty,
                current ?? string.Empty,
                StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public static void Apply(
        string cursorFile,
        string appDataFolder,
        int size)
    {
        if (!File.Exists(cursorFile))
        {
            throw new FileNotFoundException(
                "Die Cursor-Datei wurde nicht gefunden.",
                cursorFile);
        }

        int level = Math.Clamp(size, 1, 15);

        SaveBackupOnce(appDataFolder);
        SaveAccessibilityBackupOnce(appDataFolder);

        SetWindowsPointerSizeCore(level);

        using (var key = Registry.CurrentUser.CreateSubKey(
            RegistryPath))
        {
            if (key == null)
            {
                throw new InvalidOperationException(
                    "Die Windows-Cursoreinstellungen konnten nicht geöffnet werden.");
            }

            foreach (string role in Roles)
            {
                key.SetValue(
                    role,
                    Path.GetFullPath(cursorFile),
                    RegistryValueKind.String);
            }
        }

        RefreshCursors();
    }

    public static void ApplyArrowOnly(
        string cursorFile,
        string appDataFolder,
        int size)
    {
        if (!File.Exists(cursorFile))
        {
            throw new FileNotFoundException(
                "Die Cursor-Datei wurde nicht gefunden.", cursorFile);
        }

        int level = Math.Clamp(size, 1, 15);
        SaveBackupOnce(appDataFolder);
        SaveAccessibilityBackupOnce(appDataFolder);
        SetWindowsPointerSizeCore(level);

        using (var key = Registry.CurrentUser.CreateSubKey(RegistryPath))
        {
            if (key == null)
                throw new InvalidOperationException(
                    "Die Windows-Cursoreinstellungen konnten nicht geöffnet werden.");

            key.SetValue("Arrow", Path.GetFullPath(cursorFile), RegistryValueKind.String);
        }

        RefreshCursors();
    }

    public static void Restore(string appDataFolder)
    {
        RestoreCursorSettings(appDataFolder);
        RestoreAccessibilitySettings(appDataFolder);

        RefreshCursors();
    }

    private static void RestoreCursorSettings(string folder)
    {
        string path = BackupPath(folder);

        if (!File.Exists(path))
            return;

        var backup =
            JsonSerializer.Deserialize<Dictionary<string, RegistryEntry>>(
                File.ReadAllText(path));

        if (backup == null)
        {
            throw new InvalidDataException(
                "Die Sicherung der Windows-Cursoreinstellungen ist ungültig.");
        }

        using var key = Registry.CurrentUser.CreateSubKey(
            RegistryPath);

        if (key == null)
        {
            throw new InvalidOperationException(
                "Die Windows-Cursoreinstellungen konnten nicht geöffnet werden.");
        }

        foreach (string name in ValuesToBackup)
        {
            if (!backup.TryGetValue(name, out var entry) ||
                !entry.Exists)
            {
                key.DeleteValue(
                    name,
                    throwOnMissingValue: false);
            }
            else
            {
                object value = entry.Kind switch
                {
                    RegistryValueKind.DWord =>
                        int.Parse(entry.Value ?? "0"),

                    RegistryValueKind.QWord =>
                        long.Parse(entry.Value ?? "0"),

                    _ => entry.Value ?? string.Empty
                };

                key.SetValue(name, value, entry.Kind);
            }
        }
    }

    private static void RestoreAccessibilitySettings(string folder)
    {
        string path = AccessibilityBackupPath(folder);

        if (!File.Exists(path))
            return;

        var backup =
            JsonSerializer.Deserialize<Dictionary<string, RegistryEntry>>(
                File.ReadAllText(path));

        if (backup == null)
        {
            throw new InvalidDataException(
                "Die Sicherung der Windows-Größeneinstellungen ist ungültig.");
        }

        using var key = Registry.CurrentUser.CreateSubKey(
            AccessibilityPath);

        if (key == null)
        {
            throw new InvalidOperationException(
                "Die Windows-Barrierefreiheitseinstellungen konnten nicht geöffnet werden.");
        }

        if (!backup.TryGetValue("CursorSize", out var entry) ||
            !entry.Exists)
        {
            key.DeleteValue(
                "CursorSize",
                throwOnMissingValue: false);
        }
        else
        {
            object value = entry.Kind == RegistryValueKind.DWord
                ? int.Parse(entry.Value ?? "1")
                : entry.Value ?? "1";

            key.SetValue(
                "CursorSize",
                value,
                entry.Kind);
        }
    }

    private static void RefreshCursors()
    {
        UIntPtr result;

        SendMessageTimeout(
            HWND_BROADCAST,
            WM_SETTINGCHANGE,
            UIntPtr.Zero,
            RegistryPath,
            SMTO_ABORTIFHUNG,
            3000,
            out result);

        SendMessageTimeout(
            HWND_BROADCAST,
            WM_SETTINGCHANGE,
            UIntPtr.Zero,
            AccessibilityPath,
            SMTO_ABORTIFHUNG,
            3000,
            out result);

        if (SystemParametersInfo(
            SPI_SETCURSORS,
            0,
            IntPtr.Zero,
            0))
        {
            return;
        }

        int error = Marshal.GetLastWin32Error();

        throw new Win32Exception(
            error,
            "Windows konnte die Cursor-Einstellungen nicht sofort neu laden.");
    }
}
