using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using SoundScrollHub.Settings;

namespace SoundScrollHub.Launch;

public sealed record DiscoveredApp(
    string Name,
    string TargetPath,
    string? IconPath,
    string SourceLabel,
    ImageSource? Icon);

/// <summary>
/// Smart installed app & game scanner and launcher:
/// 1. Steam library manifests (launches via steam://rungameid/<id> so DRM/overlay/cloud saves work)
/// 2. Epic Games manifests (launches via com.epicgames.launcher:// so EOS/anti-cheat work)
/// 3. Windows Uninstall registry entries (direct .exe for installed apps & standalone games)
/// 4. Start Menu & Desktop shortcuts (.lnk / .url)
/// </summary>
public static class AppLauncherService
{
    private const uint ShgfiIcon = 0x000000100;
    private const uint ShgfiLargeIcon = 0x000000000;

    private static readonly string[] IgnoredNameTokens =
    {
        "uninstall", "удалить", "удаление", "readme", "help", "manual",
        "documentation", "website", "license", "changelog", "release notes",
        "redistributable", "runtime", "sdk", "driver", "update for", "hotfix",
        "steamworks common", "proton ", "steam linux runtime"
    };

    private static readonly string[] IgnoredExeTokens =
    {
        "unins", "uninst", "setup", "install", "crash", "updater", "update", "helper", "redist", "vcredist", "dxsetup"
    };

    private static readonly Regex SteamLibraryPathRegex =
        new("\"path\"\\s+\"([^\"]+)\"", RegexOptions.Compiled);

    private static readonly Regex NormalizeNameRegex =
        new(@"[\s\-_:™®©]+", RegexOptions.Compiled);

    private static readonly ConcurrentDictionary<string, ImageSource?> IconCache =
        new(StringComparer.OrdinalIgnoreCase);

    private static readonly object ScanCacheLock = new();
    private static List<DiscoveredApp>? _cachedScanResults;
    private static DateTime _lastScanUtc = DateTime.MinValue;
    private static readonly TimeSpan ScanCacheTtl = TimeSpan.FromMinutes(3);

    private sealed record RawDiscoveredApp(string Name, string TargetPath, string? IconPath, string SourceLabel);

    public static List<DiscoveredApp> ScanInstalledApps(bool forceRefresh = false)
    {
        lock (ScanCacheLock)
        {
            if (!forceRefresh &&
                _cachedScanResults != null &&
                (DateTime.UtcNow - _lastScanUtc) < ScanCacheTtl)
            {
                return _cachedScanResults;
            }
        }

        // Smart deduplication BEFORE extracting Shell icons so we never read icons for discarded duplicates.
        // Priority:
        // 1) Steam protocol (preserves DRM/overlay/cloud saves)
        // 2) Epic Games protocol (preserves EOS/anti-cheat)
        // 3) Start Menu & Desktop shortcuts (.lnk/.url preserve launch arguments & real icons)
        // 4) Registry Uninstall direct .exe (fills in installed apps that have no shortcuts)
        var seen = new Dictionary<string, RawDiscoveredApp>(StringComparer.OrdinalIgnoreCase);

        void TryAdd(RawDiscoveredApp app)
        {
            var key = NormalizeNameKey(app.Name);
            if (string.IsNullOrWhiteSpace(key) || IsIgnoredName(app.Name))
            {
                return;
            }

            if (!seen.ContainsKey(key))
            {
                seen[key] = app;
            }
        }

        foreach (var app in ScanSteamGames()) TryAdd(app);
        foreach (var app in ScanEpicGames()) TryAdd(app);
        foreach (var app in ScanShortcuts()) TryAdd(app);
        foreach (var app in ScanRegistryInstalledApps()) TryAdd(app);

        var ordered = seen.Values
            .OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        // Extract icons in parallel only for the deduplicated unique entries.
        var results = new DiscoveredApp[ordered.Length];
        Parallel.For(0, ordered.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
        {
            var raw = ordered[i];
            var icon = GetShellIcon(raw.IconPath ?? raw.TargetPath);
            results[i] = new DiscoveredApp(raw.Name, raw.TargetPath, raw.IconPath, raw.SourceLabel, icon);
        });

        var finalList = results.ToList();
        lock (ScanCacheLock)
        {
            _cachedScanResults = finalList;
            _lastScanUtc = DateTime.UtcNow;
        }

        return finalList;
    }

    public static ImageSource? GetAppIcon(LauncherAppEntry app)
    {
        if (!string.IsNullOrWhiteSpace(app.IconPath))
        {
            var icon = GetShellIcon(app.IconPath);
            if (icon != null)
            {
                return icon;
            }
        }

        return GetShellIcon(app.TargetPath);
    }

    public static ImageSource? GetShellIcon(string? filePath)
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
            var isUri = app.TargetPath.Contains("://", StringComparison.Ordinal);
            var psi = new ProcessStartInfo
            {
                FileName = app.TargetPath,
                UseShellExecute = true
            };

            if (!isUri)
            {
                var dir = Path.GetDirectoryName(app.TargetPath);
                if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
                {
                    psi.WorkingDirectory = dir;
                }

                if (app.RunAsAdmin)
                {
                    psi.Verb = "runas";
                }
            }

            Process.Start(psi);
            return true;
        }
        catch (Win32Exception)
        {
            return false;
        }
        catch
        {
            return false;
        }
    }

    private static IEnumerable<RawDiscoveredApp> ScanSteamGames()
    {
        var results = new List<RawDiscoveredApp>();
        var steamPath = GetSteamInstallPath();
        if (string.IsNullOrWhiteSpace(steamPath) || !Directory.Exists(steamPath))
        {
            return results;
        }

        var libraryPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { steamPath };
        var vdfPath = Path.Combine(steamPath, "steamapps", "libraryfolders.vdf");
        if (File.Exists(vdfPath))
        {
            try
            {
                var content = File.ReadAllText(vdfPath);
                foreach (Match m in SteamLibraryPathRegex.Matches(content))
                {
                    var lib = m.Groups[1].Value.Replace("\\\\", "\\");
                    if (Directory.Exists(lib))
                    {
                        libraryPaths.Add(lib);
                    }
                }
            }
            catch
            {
                // Ignore malformed VDF.
            }
        }

        var steamExe = Path.Combine(steamPath, "steam.exe");

        foreach (var lib in libraryPaths)
        {
            var steamAppsDir = Path.Combine(lib, "steamapps");
            if (!Directory.Exists(steamAppsDir))
            {
                continue;
            }

            string[] manifests;
            try
            {
                manifests = Directory.GetFiles(steamAppsDir, "appmanifest_*.acf");
            }
            catch
            {
                continue;
            }

            foreach (var manifest in manifests)
            {
                try
                {
                    var text = File.ReadAllText(manifest);
                    var appId = MatchAcfValue(text, "appid");
                    var name = MatchAcfValue(text, "name");
                    var installDir = MatchAcfValue(text, "installdir");

                    if (string.IsNullOrWhiteSpace(appId) ||
                        string.IsNullOrWhiteSpace(name) ||
                        appId == "228980" ||
                        IsIgnoredName(name))
                    {
                        continue;
                    }

                    string? iconPath = null;
                    if (!string.IsNullOrWhiteSpace(installDir))
                    {
                        var gameDir = Path.Combine(steamAppsDir, "common", installDir);
                        iconPath = FindPrimaryExecutableInDir(gameDir);
                    }

                    iconPath ??= File.Exists(steamExe) ? steamExe : null;

                    results.Add(new RawDiscoveredApp(
                        name.Trim(),
                        $"steam://rungameid/{appId}",
                        iconPath,
                        "Steam"));
                }
                catch
                {
                    // Skip unreadable manifest.
                }
            }
        }

        return results;
    }

    private static IEnumerable<RawDiscoveredApp> ScanEpicGames()
    {
        var results = new List<RawDiscoveredApp>();
        var manifestsDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "Epic",
            "EpicGamesLauncher",
            "Data",
            "Manifests");

        if (!Directory.Exists(manifestsDir))
        {
            return results;
        }

        string[] files;
        try
        {
            files = Directory.GetFiles(manifestsDir, "*.item");
        }
        catch
        {
            return results;
        }

        foreach (var file in files)
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                var root = doc.RootElement;

                var displayName = root.TryGetProperty("DisplayName", out var dn) ? dn.GetString() : null;
                var appName = root.TryGetProperty("AppName", out var an) ? an.GetString() : null;
                var ns = root.TryGetProperty("CatalogNamespace", out var cn) ? cn.GetString() : null;
                var itemId = root.TryGetProperty("CatalogItemId", out var ci) ? ci.GetString() : null;
                var installLoc = root.TryGetProperty("InstallLocation", out var il) ? il.GetString() : null;
                var launchExe = root.TryGetProperty("LaunchExecutable", out var le) ? le.GetString() : null;

                if (string.IsNullOrWhiteSpace(displayName) ||
                    string.IsNullOrWhiteSpace(appName) ||
                    string.IsNullOrWhiteSpace(ns) ||
                    string.IsNullOrWhiteSpace(itemId))
                {
                    continue;
                }

                string? exePath = null;
                if (!string.IsNullOrWhiteSpace(installLoc) && !string.IsNullOrWhiteSpace(launchExe))
                {
                    var candidate = Path.Combine(installLoc, launchExe);
                    if (File.Exists(candidate))
                    {
                        exePath = candidate;
                    }
                }

                var uri = $"com.epicgames.launcher://apps/{Uri.EscapeDataString($"{ns}:{itemId}:{appName}")}?action=launch&silent=true";

                results.Add(new RawDiscoveredApp(
                    displayName.Trim(),
                    uri,
                    exePath,
                    "Epic Games"));
            }
            catch
            {
                // Skip malformed Epic manifest.
            }
        }

        return results;
    }

    private static IEnumerable<RawDiscoveredApp> ScanRegistryInstalledApps()
    {
        var results = new List<RawDiscoveredApp>();
        var hives = new (RegistryKey Root, string SubKey)[]
        {
            (Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall")
        };

        foreach (var (root, subKeyPath) in hives)
        {
            try
            {
                using var uninstallKey = root.OpenSubKey(subKeyPath);
                if (uninstallKey == null)
                {
                    continue;
                }

                foreach (var subName in uninstallKey.GetSubKeyNames())
                {
                    try
                    {
                        using var appKey = uninstallKey.OpenSubKey(subName);
                        if (appKey == null)
                        {
                            continue;
                        }

                        if (appKey.GetValue("SystemComponent") is int sysComp && sysComp == 1)
                        {
                            continue;
                        }

                        var displayName = appKey.GetValue("DisplayName") as string;
                        if (string.IsNullOrWhiteSpace(displayName) || IsIgnoredName(displayName))
                        {
                            continue;
                        }

                        var exePath = ExtractExeFromDisplayIcon(appKey.GetValue("DisplayIcon") as string);
                        if (exePath == null)
                        {
                            var installLoc = appKey.GetValue("InstallLocation") as string;
                            if (!string.IsNullOrWhiteSpace(installLoc) && Directory.Exists(installLoc))
                            {
                                exePath = FindPrimaryExecutableInDir(installLoc);
                            }
                        }

                        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath) || IsIgnoredExe(exePath))
                        {
                            continue;
                        }

                        // Skip generic launcher.exe entries registered for individual sub-apps unless the app itself is a launcher.
                        var exeFileName = Path.GetFileName(exePath);
                        if (string.Equals(exeFileName, "launcher.exe", StringComparison.OrdinalIgnoreCase) &&
                            !displayName.Contains("launcher", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        results.Add(new RawDiscoveredApp(
                            displayName.Trim(),
                            exePath,
                            exePath,
                            "Установлено"));
                    }
                    catch
                    {
                        // Skip unreadable subkey.
                    }
                }
            }
            catch
            {
                // Skip inaccessible registry hive.
            }
        }

        return results;
    }

    private static IEnumerable<RawDiscoveredApp> ScanShortcuts()
    {
        var results = new List<RawDiscoveredApp>();
        var roots = new (string Path, string Label)[]
        {
            (Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), "Пуск"),
            (Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Пуск"),
            (Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Рабочий стол"),
            (Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory), "Рабочий стол")
        };

        foreach (var (root, label) in roots)
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            {
                continue;
            }

            foreach (var file in EnumerateShortcutsSafe(root))
            {
                var name = Path.GetFileNameWithoutExtension(file).Trim();
                if (string.IsNullOrWhiteSpace(name) || IsIgnoredName(name))
                {
                    continue;
                }

                results.Add(new RawDiscoveredApp(name, file, file, label));
            }
        }

        return results;
    }

    private static string? GetSteamInstallPath()
    {
        try
        {
            using var cu = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            var path = cu?.GetValue("SteamPath") as string;
            if (!string.IsNullOrWhiteSpace(path))
            {
                return path.Replace('/', '\\');
            }

            using var lm = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Valve\Steam");
            return lm?.GetValue("InstallPath") as string;
        }
        catch
        {
            return null;
        }
    }

    private static string? MatchAcfValue(string text, string key)
    {
        var m = Regex.Match(text, $"\"{Regex.Escape(key)}\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value : null;
    }

    private static string? ExtractExeFromDisplayIcon(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var cleaned = raw.Trim();
        var commaIdx = cleaned.LastIndexOf(',');
        if (commaIdx > 0 && int.TryParse(cleaned.Substring(commaIdx + 1).Trim(), out _))
        {
            cleaned = cleaned.Substring(0, commaIdx);
        }

        cleaned = cleaned.Trim().Trim('"');
        if (cleaned.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(cleaned))
        {
            return cleaned;
        }

        return null;
    }

    private static string? FindPrimaryExecutableInDir(string dir)
    {
        if (!Directory.Exists(dir))
        {
            return null;
        }

        try
        {
            var exes = Directory.GetFiles(dir, "*.exe", SearchOption.TopDirectoryOnly)
                .Where(f => !IsIgnoredExe(f))
                .Select(f => new FileInfo(f))
                .OrderByDescending(f => f.Length)
                .ToList();

            return exes.FirstOrDefault()?.FullName;
        }
        catch
        {
            return null;
        }
    }

    private static string NormalizeNameKey(string name)
    {
        return NormalizeNameRegex.Replace(name.Trim().ToLowerInvariant(), " ").Trim();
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

    private static bool IsIgnoredName(string name)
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

    private static bool IsIgnoredExe(string exePath)
    {
        var fileName = Path.GetFileNameWithoutExtension(exePath);
        foreach (var token in IgnoredExeTokens)
        {
            if (fileName.Contains(token, StringComparison.OrdinalIgnoreCase))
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
