using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;

namespace SoundScrollHub.Updates;

public enum UpdateStatus
{
    Idle,
    Checking,
    UpToDate,
    UpdateAvailable,
    Downloading,
    Installing,
    DevBuildSkipped,
    Error
}

public sealed record ReleaseInfo(string TagName, Version Version, string DownloadUrl, string AssetName);

/// <summary>
/// Checks GitHub Releases for newer SoundScrollHub versions, downloads the portable ZIP,
/// and applies an in-place SoundScrollHub.exe swap without touching themes/ or settings.json.
/// </summary>
public sealed class UpdateService
{
    private const string LatestReleaseApiUrl = "https://api.github.com/repos/Redricks34/SoundScrollHub/releases/latest";

    private static readonly HttpClient ApiHttp = CreateApiHttpClient();
    private static readonly HttpClient DownloadHttp = CreateDownloadHttpClient();

    public Version CurrentVersion { get; }
    public string CurrentVersionTag => $"v{CurrentVersion.Major}.{CurrentVersion.Minor}.{CurrentVersion.Build}";
    public UpdateStatus Status { get; private set; } = UpdateStatus.Idle;
    public ReleaseInfo? LatestRelease { get; private set; }
    public int DownloadProgressPercent { get; private set; }
    public string? LastError { get; private set; }

    public event Action? StateChanged;

    public UpdateService()
    {
        var asmVersion = Assembly.GetExecutingAssembly().GetName().Version;
        CurrentVersion = asmVersion != null
            ? new Version(Math.Max(0, asmVersion.Major), Math.Max(0, asmVersion.Minor), Math.Max(0, asmVersion.Build))
            : new Version(0, 1, 0);
    }

    /// <summary>
    /// Detects if running as a multi-file dev build (SoundScrollHub.dll next to SoundScrollHub.exe).
    /// Auto-updating a dev build would overwrite local bin\Debug binaries.
    /// </summary>
    public static bool IsDevelopmentBuild()
    {
        var exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath))
        {
            return true;
        }

        var dir = Path.GetDirectoryName(exePath);
        if (string.IsNullOrWhiteSpace(dir))
        {
            return true;
        }

        return File.Exists(Path.Combine(dir, "SoundScrollHub.dll"));
    }

    public async Task<ReleaseInfo?> CheckForUpdatesAsync()
    {
        if (Status == UpdateStatus.Checking || Status == UpdateStatus.Downloading || Status == UpdateStatus.Installing)
        {
            return LatestRelease;
        }

        SetState(UpdateStatus.Checking, progress: 0, error: null);

        try
        {
            HttpResponseMessage? response = null;
            Exception? lastEx = null;
            for (var attempt = 1; attempt <= 2; attempt++)
            {
                try
                {
                    response = await ApiHttp.GetAsync(LatestReleaseApiUrl).ConfigureAwait(false);
                    break;
                }
                catch (Exception ex) when (attempt < 2 && (ex is TaskCanceledException || ex is HttpRequestException))
                {
                    lastEx = ex;
                    await Task.Delay(600).ConfigureAwait(false);
                }
            }

            if (response == null)
            {
                throw lastEx ?? new HttpRequestException("No response from GitHub API");
            }

            using (response)
            {
                if (!response.IsSuccessStatusCode)
                {
                    LogUpdateError($"CheckForUpdates HTTP {(int)response.StatusCode}");
                    SetState(UpdateStatus.Error, error: $"HTTP {(int)response.StatusCode}");
                    return null;
                }

                var json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                var tagName = root.TryGetProperty("tag_name", out var tagProp) ? tagProp.GetString() : null;
                if (string.IsNullOrWhiteSpace(tagName) || !TryParseSemVer(tagName, out var remoteVersion))
                {
                    SetState(UpdateStatus.Error, error: "Invalid tag");
                    return null;
                }

                string? zipUrl = null;
                string? zipName = null;
                if (root.TryGetProperty("assets", out var assetsProp) && assetsProp.ValueKind == JsonValueKind.Array)
                {
                    foreach (var asset in assetsProp.EnumerateArray())
                    {
                        var name = asset.TryGetProperty("name", out var n) ? n.GetString() : null;
                        var url = asset.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                        if (!string.IsNullOrWhiteSpace(name) &&
                            !string.IsNullOrWhiteSpace(url) &&
                            name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                        {
                            zipName = name;
                            zipUrl = url;
                            break;
                        }
                    }
                }

                if (remoteVersion > CurrentVersion && !string.IsNullOrWhiteSpace(zipUrl) && !string.IsNullOrWhiteSpace(zipName))
                {
                    LatestRelease = new ReleaseInfo(tagName, remoteVersion, zipUrl, zipName);
                    SetState(UpdateStatus.UpdateAvailable);
                    return LatestRelease;
                }

                LatestRelease = null;
                SetState(UpdateStatus.UpToDate);
                return null;
            }
        }
        catch (Exception ex)
        {
            LogUpdateError($"CheckForUpdates failed: {ex}");
            SetState(UpdateStatus.Error, error: ex.Message);
            return null;
        }
    }

    /// <summary>
    /// Downloads the latest release ZIP, extracts SoundScrollHub.exe, spawns the swapper script,
    /// and invokes requestShutdown() so the running executable exits cleanly and restarts updated.
    /// </summary>
    public async Task<bool> DownloadAndInstallAsync(Action requestShutdown)
    {
        var release = LatestRelease ?? await CheckForUpdatesAsync().ConfigureAwait(false);
        if (release == null)
        {
            return false;
        }

        if (IsDevelopmentBuild())
        {
            SetState(UpdateStatus.DevBuildSkipped, error: "Dev build");
            return false;
        }

        var targetExe = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(targetExe) || !File.Exists(targetExe))
        {
            SetState(UpdateStatus.Error, error: "Missing target exe");
            return false;
        }

        var tempDir = Path.Combine(Path.GetTempPath(), "SoundScrollHubUpdate");
        var zipPath = Path.Combine(tempDir, "release.zip");
        var extractDir = Path.Combine(tempDir, "extracted");

        try
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
            Directory.CreateDirectory(tempDir);

            SetState(UpdateStatus.Downloading, progress: 0, error: null);

            using (var response = await DownloadHttp.GetAsync(release.DownloadUrl, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                var totalBytes = response.Content.Headers.ContentLength ?? -1L;

                await using var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
                await using var output = File.Create(zipPath);

                var buffer = new byte[81920];
                long totalRead = 0;
                int lastReported = -1;

                while (true)
                {
                    var read = await input.ReadAsync(buffer).ConfigureAwait(false);
                    if (read == 0)
                    {
                        break;
                    }

                    await output.WriteAsync(buffer.AsMemory(0, read)).ConfigureAwait(false);
                    totalRead += read;

                    if (totalBytes > 0)
                    {
                        var pct = (int)Math.Clamp((totalRead * 100L) / totalBytes, 0, 100);
                        if (pct != lastReported)
                        {
                            lastReported = pct;
                            SetState(UpdateStatus.Downloading, progress: pct);
                        }
                    }
                }
            }

            SetState(UpdateStatus.Installing, progress: 100);
            ZipFile.ExtractToDirectory(zipPath, extractDir, overwriteFiles: true);

            var extractedExe = Directory
                .GetFiles(extractDir, "SoundScrollHub.exe", SearchOption.AllDirectories)
                .FirstOrDefault();

            if (string.IsNullOrWhiteSpace(extractedExe) || !File.Exists(extractedExe))
            {
                SetState(UpdateStatus.Error, error: "SoundScrollHub.exe not found in ZIP");
                return false;
            }

            var currentPid = Environment.ProcessId;
            var scriptPath = Path.Combine(tempDir, "apply_update.ps1");

            static string PsQuote(string s) => "'" + s.Replace("'", "''") + "'";

            var script =
                "$ErrorActionPreference = 'SilentlyContinue'\r\n" +
                $"$procId = {currentPid}\r\n" +
                $"$src = {PsQuote(extractedExe)}\r\n" +
                $"$dst = {PsQuote(targetExe)}\r\n" +
                $"$tmp = {PsQuote(tempDir)}\r\n" +
                "for ($i = 0; $i -lt 120; $i++) {\r\n" +
                "    if (-not (Get-Process -Id $procId -ErrorAction SilentlyContinue)) { break }\r\n" +
                "    Start-Sleep -Milliseconds 250\r\n" +
                "}\r\n" +
                "for ($i = 0; $i -lt 15; $i++) {\r\n" +
                "    try {\r\n" +
                "        Copy-Item -LiteralPath $src -Destination $dst -Force -ErrorAction Stop\r\n" +
                "        break\r\n" +
                "    } catch {\r\n" +
                "        Start-Sleep -Milliseconds 300\r\n" +
                "    }\r\n" +
                "}\r\n" +
                "Start-Process -FilePath $dst -ArgumentList '--restart'\r\n" +
                "Start-Sleep -Milliseconds 500\r\n" +
                "Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue\r\n";

            // UTF-8 with BOM so Windows PowerShell 5.1 reads Cyrillic and any Unicode paths cleanly.
            var utf8Bom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
            await File.WriteAllTextAsync(scriptPath, script, utf8Bom).ConfigureAwait(false);

            Process.Start(new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            });

            requestShutdown();
            return true;
        }
        catch (Exception ex)
        {
            LogUpdateError($"DownloadAndInstall failed: {ex}");
            SetState(UpdateStatus.Error, error: ex.Message);
            return false;
        }
    }

    private void SetState(UpdateStatus status, int? progress = null, string? error = null)
    {
        Status = status;
        if (progress.HasValue)
        {
            DownloadProgressPercent = progress.Value;
        }
        LastError = error;
        StateChanged?.Invoke();
    }

    private static bool TryParseSemVer(string tag, out Version version)
    {
        var cleaned = tag.Trim().TrimStart('v', 'V');
        var dashIdx = cleaned.IndexOf('-');
        if (dashIdx >= 0)
        {
            cleaned = cleaned.Substring(0, dashIdx);
        }

        if (Version.TryParse(cleaned, out var parsed))
        {
            version = new Version(
                Math.Max(0, parsed.Major),
                Math.Max(0, parsed.Minor),
                Math.Max(0, parsed.Build));
            return true;
        }

        version = new Version(0, 0, 0);
        return false;
    }

    private static HttpClient CreateApiHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(15),
            PooledConnectionLifetime = TimeSpan.FromMinutes(1),
            UseProxy = true,
            Proxy = WebRequest.GetSystemWebProxy()
        };
        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(25),
            DefaultRequestVersion = HttpVersion.Version11
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("SoundScrollHub-Updater/1.0");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    private static HttpClient CreateDownloadHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = true,
            ConnectTimeout = TimeSpan.FromSeconds(15),
            PooledConnectionLifetime = TimeSpan.FromMinutes(1),
            AutomaticDecompression = DecompressionMethods.None,
            UseProxy = true,
            Proxy = WebRequest.GetSystemWebProxy()
        };
        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromMinutes(10),
            DefaultRequestVersion = HttpVersion.Version11
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("SoundScrollHub-Updater/1.0");
        client.DefaultRequestHeaders.Accept.ParseAdd("*/*");
        return client;
    }

    private static void LogUpdateError(string message)
    {
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "SoundScrollHub");
            Directory.CreateDirectory(dir);
            File.AppendAllText(
                Path.Combine(dir, "update.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}\r\n");
        }
        catch
        {
            // Ignore logging failures.
        }
    }
}
