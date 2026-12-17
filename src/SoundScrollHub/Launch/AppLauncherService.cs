using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SoundScrollHub.Settings;

namespace SoundScrollHub.Launch;

public sealed record DiscoveredApp(string Name, string TargetPath, string SourceLabel, ImageSource? Icon);

/// <summary>
/// Scans installed Windows Start Menu & Desktop shortcuts (.lnk / .url), extracts shell icons,
/// and launches apps/games with optional Administrator elevation.
/// </summary>
public static class AppLauncherService
{
    private const uint ShgfiIcon = 0x000000100;
    private const uint ShgfiLargeIcon = 0x000000000;

    private static readonly string[] IgnoredNameTokens =
    {
        "uninstall", "удалить", "удаление", "readme", "help", "manual",
        "documentation", "website", "license", "changelog", "release notes"
    };

    private static readonly ConcurrentDictionary<string, ImageSource?> IconCache =
        new(StringComparer.OrdinalIgnoreCase);

    public static List<DiscoveredApp> ScanInstalledApps()
    {
        var roots = new (string Path, string Label)[]
        {
            (Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), "Пуск"),
            (Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Пуск"),
            (Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Рабочий стол"),
            (Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), "Рабочий стол")
        };

        var seen = new Dictionary<string, DiscoveredApp>(StringComparer.OrdinalIgnoreCase);

        foreach (var (root, label) in roots)
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            {
                continue;
            }

            foreach (var file in EnumerateShortcutsSafe(root))
            {
                var name = Path.GetFileNameWithoutExtension(file).Trim();
                if (string.IsNullOrWhiteSpace(name) || IsIgnoredShortcut(name))
                {
                    continue;
                }

                if (seen.ContainsKey(name))
                {
                    continue;
                }

                var icon = GetShellIcon(file);
                seen[name] = new DiscoveredApp(name, file, label, icon);
            }
        }

        return seen.Values
            .OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static ImageSource? GetShellIcon(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return null;
        }

        return IconCache.GetOrAdd(filePath, static path =>
        {
            if (!File.Exists(path))
            {
                return null;
            }

            // For .url files (Steam / Epic Games / HoYoPlay), try reading explicit IconFile= first.
            if (path.EndsWith(".url", StringComparison.OrdinalIgnoreCase))
            {
                var urlIcon = TryExtractUrlIcon(path);
                if (urlIcon != null)
                {
                    return urlIcon;
                }
            }

            var shinfo = new ShFileInfo();
            var hImg = SHGetFileInfo(path, 0, ref shinfo, (uint)Marshal.SizeOf<ShFileInfo>(), ShgfiIcon | ShgfiLargeIcon);
            if (hImg != IntPtr.Zero && shinfo.HIcon != IntPtr.Zero)
            {
                try
                {
                    var source = Imaging.CreateBitmapSourceFromHIcon(
                        shinfo.HIcon,
                        Int32Rect.Empty,
                        BitmapSizeOptions.FromWidthAndHeight(32, 32));
                    source.Freeze();
                    return source;
                }
                catch
                {
                    return null;
                }
                finally
                {
                    DestroyIcon(shinfo.HIcon);
                }
            }

            try
            {
                using var associated = Icon.ExtractAssociatedIcon(path);
                if (associated != null)
                {
                    var source = Imaging.CreateBitmapSourceFromHIcon(
                        associated.Handle,
                        Int32Rect.Empty,
                        BitmapSizeOptions.FromWidthAndHeight(32, 32));
                    source.Freeze();
                    return source;
                }
            }
            catch
            {
                // Ignore icon extraction errors.
            }

            return null;
        });
    }

    public static bool Launch(LauncherAppEntry app)
    {
        if (string.IsNullOrWhiteSpace(app.TargetPath))
        {
            return false;
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = app.TargetPath,
                UseShellExecute = true
            };

            var dir = Path.GetDirectoryName(app.TargetPath);
            if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
            {
                psi.WorkingDirectory = dir;
            }

            if (app.RunAsAdmin)
            {
                psi.Verb = "runas";
            }

            Process.Start(psi);
            return true;
        }
        catch (Win32Exception)
        {
            // User cancelled UAC or target file not found.
            return false;
        }
        catch
        {
            return false;
        }
    }

    private static ImageSource? TryExtractUrlIcon(string urlFilePath)
    {
        try
        {
            foreach (var line in File.ReadLines(urlFilePath))
            {
                if (line.StartsWith("IconFile=", StringComparison.OrdinalIgnoreCase))
                {
                    var iconPath = line.Substring("IconFile=".Length).Trim().Trim('"');
                    if (File.Exists(iconPath))
                    {
                        using var icon = Icon.ExtractAssociatedIcon(iconPath);
                        if (icon != null)
                        {
                            var src = Imaging.CreateBitmapSourceFromHIcon(
                                icon.Handle,
                                Int32Rect.Empty,
                                BitmapSizeOptions.FromWidthAndHeight(32, 32));
                            src.Freeze();
                            return src;
                        }
                    }
                    break;
                }
            }
        }
        catch
        {
            // Fall back to SHGetFileInfo.
        }

        return null;
    }

    private static IEnumerable<string> EnumerateShortcutsSafe(string rootDir)
    {
        var stack = new Stack<string>();
        stack.Push(rootDir);

        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            string[] files;
            try
            {
                files = Directory.GetFiles(dir);
            }
            catch
            {
                continue;
            }

            foreach (var file in files)
            {
                if (file.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ||
                    file.EndsWith(".url", StringComparison.OrdinalIgnoreCase))
                {
                    yield return file;
                }
            }

            try
            {
                foreach (var sub in Directory.GetDirectories(dir))
                {
                    stack.Push(sub);
                }
            }
            catch
            {
                // Skip protected folders.
            }
        }
    }

    private static bool IsIgnoredShortcut(string name)
    {
        foreach (var token in IgnoredNameTokens)
        {
            if (name.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct ShFileInfo
    {
        public IntPtr HIcon;
        public int IIcon;
        public uint DwAttributes;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string SzDisplayName;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string SzTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr SHGetFileInfo(
        string pszPath,
        uint dwFileAttributes,
        ref ShFileInfo psfi,
        uint cbFileInfo,
        uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
