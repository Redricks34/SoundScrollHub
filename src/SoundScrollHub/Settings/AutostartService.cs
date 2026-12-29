using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;

namespace SoundScrollHub.Settings;

/// <summary>
/// Manages Windows autostart for SoundScrollHub:
/// - Standard user autostart via HKCU\...\Run
/// - Elevated (Administrator) autostart via Windows Task Scheduler XML
///   (supports Cyrillic/Unicode paths, WorkingDirectory, laptops on battery, and no 72h kill limit)
/// </summary>
public sealed class AutostartService
{
    private const string RunRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueAndTaskName = "SoundScrollHub";

    public bool Apply(bool enabled, bool asAdmin)
    {
        var exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath))
        {
            return false;
        }

        if (!enabled)
        {
            RemoveRegistryRun();
            if (ScheduledTaskExists())
            {
                return DeleteScheduledTask();
            }
            return true;
        }

        if (asAdmin)
        {
            // Elevated autostart uses Task Scheduler because Windows ignores elevated apps in HKCU\Run.
            if (!CreateScheduledTask(exePath))
            {
                return false;
            }

            RemoveRegistryRun();
            return true;
        }

        // Standard non-admin autostart via HKCU\Run.
        if (!SetRegistryRun(exePath))
        {
            return false;
        }

        if (ScheduledTaskExists())
        {
            DeleteScheduledTask();
        }
        return true;
    }

    /// <summary>
    /// Repairs a stale/missing autostart entry (e.g. after moving the executable or switching output folder)
    /// without ever showing an unexpected UAC prompt at startup.
    /// </summary>
    public void SyncIfStale(bool enabled, bool asAdmin)
    {
        if (!enabled)
        {
            return;
        }

        var exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
        {
            return;
        }

        if (!asAdmin)
        {
            var expected = $"\"{exePath}\"";
            var current = GetRegistryRunValue();
            if (!string.Equals(current, expected, StringComparison.OrdinalIgnoreCase))
            {
                SetRegistryRun(exePath);
            }
            return;
        }

        // For elevated Task Scheduler entries, only silently repair when already running as Admin
        // so users are never surprised by a UAC prompt on launch.
        if (!IsRunningAsAdministrator())
        {
            return;
        }

        var escapedExe = SecurityElement.Escape(exePath) ?? exePath;
        var xml = QueryScheduledTaskXml();
        if (string.IsNullOrWhiteSpace(xml) ||
            !xml.Contains($"<Command>{escapedExe}</Command>", StringComparison.OrdinalIgnoreCase) ||
            !xml.Contains("<DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>", StringComparison.OrdinalIgnoreCase) ||
            !xml.Contains("<ExecutionTimeLimit>PT0S</ExecutionTimeLimit>", StringComparison.OrdinalIgnoreCase))
        {
            CreateScheduledTask(exePath);
        }
    }

    private static string? GetRegistryRunValue()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: false);
            return key?.GetValue(ValueAndTaskName) as string;
        }
        catch
        {
            return null;
        }
    }

    private static bool SetRegistryRun(string exePath)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: true);
            if (key == null)
            {
                return false;
            }

            key.SetValue(ValueAndTaskName, $"\"{exePath}\"");
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void RemoveRegistryRun()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: true);
            key?.DeleteValue(ValueAndTaskName, throwOnMissingValue: false);
        }
        catch
        {
            // Ignore registry errors gracefully.
        }
    }

    private static bool ScheduledTaskExists()
    {
        return RunSchtasks($"/Query /TN \"{ValueAndTaskName}\"", requireElevation: false);
    }

    private static string? QueryScheduledTaskXml()
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = $"/Query /TN \"{ValueAndTaskName}\" /XML",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using var process = Process.Start(psi);
            if (process == null)
            {
                return null;
            }

            // Read raw bytes because schtasks emits single-byte text (ASCII/OEM/UTF-8)
            // even when the XML declaration header says encoding="UTF-16".
            using var ms = new MemoryStream();
            process.StandardOutput.BaseStream.CopyTo(ms);
            process.WaitForExit(5000);
            if (!process.HasExited || process.ExitCode != 0)
            {
                return null;
            }

            var bytes = ms.ToArray();
            if (bytes.Length == 0)
            {
                return null;
            }

            var isUtf16 = bytes.Length >= 2 &&
                          ((bytes[0] == 0xFF && bytes[1] == 0xFE) || (bytes[0] == 0x3C && bytes[1] == 0x00));
            return isUtf16 ? Encoding.Unicode.GetString(bytes) : Encoding.UTF8.GetString(bytes);
        }
        catch
        {
            return null;
        }
    }

    private static bool CreateScheduledTask(string exePath)
    {
        string? xmlPath = null;
        try
        {
            var workDir = Path.GetDirectoryName(exePath) ?? string.Empty;
            var userSid = WindowsIdentity.GetCurrent().User?.Value;

            var escapedExe = SecurityElement.Escape(exePath) ?? exePath;
            var escapedDir = SecurityElement.Escape(workDir) ?? workDir;
            var userIdBlock = !string.IsNullOrWhiteSpace(userSid)
                ? $"      <UserId>{SecurityElement.Escape(userSid)}</UserId>\r\n"
                : string.Empty;

            var taskXml =
                "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n" +
                "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\r\n" +
                "  <Triggers>\r\n" +
                "    <LogonTrigger>\r\n" +
                "      <Enabled>true</Enabled>\r\n" +
                userIdBlock +
                "    </LogonTrigger>\r\n" +
                "  </Triggers>\r\n" +
                "  <Principals>\r\n" +
                "    <Principal id=\"Author\">\r\n" +
                userIdBlock +
                "      <LogonType>InteractiveToken</LogonType>\r\n" +
                "      <RunLevel>HighestAvailable</RunLevel>\r\n" +
                "    </Principal>\r\n" +
                "  </Principals>\r\n" +
                "  <Settings>\r\n" +
                "    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>\r\n" +
                "    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>\r\n" +
                "    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>\r\n" +
                "    <AllowHardTerminate>true</AllowHardTerminate>\r\n" +
                "    <StartWhenAvailable>true</StartWhenAvailable>\r\n" +
                "    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>\r\n" +
                "    <AllowStartOnDemand>true</AllowStartOnDemand>\r\n" +
                "    <Enabled>true</Enabled>\r\n" +
                "    <Hidden>false</Hidden>\r\n" +
                "    <RunOnlyIfIdle>false</RunOnlyIfIdle>\r\n" +
                "    <WakeToRun>false</WakeToRun>\r\n" +
                "    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>\r\n" +
                "    <Priority>7</Priority>\r\n" +
                "  </Settings>\r\n" +
                "  <Actions Context=\"Author\">\r\n" +
                "    <Exec>\r\n" +
                $"      <Command>{escapedExe}</Command>\r\n" +
                (string.IsNullOrWhiteSpace(escapedDir) ? string.Empty : $"      <WorkingDirectory>{escapedDir}</WorkingDirectory>\r\n") +
                "    </Exec>\r\n" +
                "  </Actions>\r\n" +
                "</Task>\r\n";

            xmlPath = Path.Combine(Path.GetTempPath(), $"SoundScrollHub_task_{Guid.NewGuid():N}.xml");
            File.WriteAllText(xmlPath, taskXml, Encoding.Unicode);

            var args = $"/Create /TN \"{ValueAndTaskName}\" /XML \"{xmlPath}\" /F";
            return RunSchtasks(args, requireElevation: true);
        }
        catch
        {
            return false;
        }
        finally
        {
            if (xmlPath != null)
            {
                try
                {
                    File.Delete(xmlPath);
                }
                catch
                {
                    // Ignore temp cleanup failure.
                }
            }
        }
    }

    private static bool DeleteScheduledTask()
    {
        var args = $"/Delete /TN \"{ValueAndTaskName}\" /F";
        return RunSchtasks(args, requireElevation: true);
    }

    private static bool RunSchtasks(string arguments, bool requireElevation)
    {
        try
        {
            var needsUac = requireElevation && !IsRunningAsAdministrator();
            var psi = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = arguments,
                UseShellExecute = needsUac,
                CreateNoWindow = !needsUac,
                WindowStyle = ProcessWindowStyle.Hidden
            };

            if (needsUac)
            {
                psi.Verb = "runas";
            }

            using var process = Process.Start(psi);
            if (process == null)
            {
                return false;
            }

            var timeoutMs = needsUac ? 25000 : 8000;
            process.WaitForExit(timeoutMs);
            return process.HasExited && process.ExitCode == 0;
        }
        catch (Win32Exception)
        {
            // User cancelled UAC or schtasks failed to start.
            return false;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsRunningAsAdministrator()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }
}
