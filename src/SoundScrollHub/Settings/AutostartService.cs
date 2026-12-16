using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;
using Microsoft.Win32;

namespace SoundScrollHub.Settings;

/// <summary>
/// Manages Windows autostart for SoundScrollHub:
/// - Standard user autostart via HKCU\...\Run
/// - Elevated (Administrator) autostart via Windows Task Scheduler (/SC ONLOGON /RL HIGHEST)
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
            // Elevated autostart uses Task Scheduler (/RL HIGHEST) because Windows ignores elevated apps in HKCU\Run.
            if (!CreateScheduledTask(exePath))
            {
                return false;
            }

            RemoveRegistryRun();
            return true;
        }

        // Standard non-admin autostart via HKCU\Run.
        SetRegistryRun(exePath);
        if (ScheduledTaskExists())
        {
            DeleteScheduledTask();
        }
        return true;
    }

    private static void SetRegistryRun(string exePath)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: true);
            key?.SetValue(ValueAndTaskName, $"\"{exePath}\"");
        }
        catch
        {
            // Ignore registry errors gracefully.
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

    private static bool CreateScheduledTask(string exePath)
    {
        var escapedExe = exePath.Replace("\"", "\\\"");
        var args = $"/Create /TN \"{ValueAndTaskName}\" /TR \"\\\"{escapedExe}\\\"\" /SC ONLOGON /RL HIGHEST /F";
        return RunSchtasks(args, requireElevation: true);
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

            process.WaitForExit(8000);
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
