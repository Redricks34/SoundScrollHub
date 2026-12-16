using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SoundScrollHub.Audio;

public sealed class AudioAppEntry
{
    public string Key { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public bool IsSystemSounds { get; init; }
    public uint ProcessId { get; init; }
    public float Volume { get; set; }
    public bool IsMuted { get; set; }
    public ImageSource? Icon { get; init; }
    public bool IsActive { get; set; }
}

/// <summary>
/// Reads and controls per-application volume sessions from the Windows Volume Mixer (WASAPI).
/// </summary>
public sealed class WindowsAudioMixerService
{
    private const uint ClsCtxAll = 23;
    private static readonly Guid AudioSessionManager2Iid = new("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F");

    public List<AudioAppEntry> GetAppSessions()
    {
        var grouped = new Dictionary<string, AudioAppEntry>(StringComparer.OrdinalIgnoreCase);

        WithSessionEnumerator(enumerator =>
        {
            if (enumerator.GetCount(out var count) != 0)
            {
                return;
            }

            for (var i = 0; i < count; i++)
            {
                if (enumerator.GetSession(i, out var sessionControl) != 0 || sessionControl == null)
                {
                    continue;
                }

                try
                {
                    if (sessionControl.GetState(out var state) != 0 || state == AudioSessionState.Expired)
                    {
                        continue;
                    }

                    if (sessionControl is not IAudioSessionControl2 control2 ||
                        sessionControl is not ISimpleAudioVolume simpleVolume)
                    {
                        continue;
                    }

                    var isSystemSounds = control2.IsSystemSoundsSession() == 0;
                    control2.GetProcessId(out var pid);
                    simpleVolume.GetMasterVolume(out var volume);
                    simpleVolume.GetMute(out var isMuted);

                    string key;
                    string name;
                    ImageSource? icon = null;

                    if (isSystemSounds)
                    {
                        key = "SYSTEM_SOUNDS";
                        name = "System";
                    }
                    else
                    {
                        var (resolvedName, exePath) = ResolveProcessInfo(pid, sessionControl);
                        key = !string.IsNullOrWhiteSpace(exePath)
                            ? $"EXE:{exePath}"
                            : $"PID:{pid}:{resolvedName}";
                        name = resolvedName;
                        icon = ExtractIconSafe(exePath);
                    }

                    if (grouped.TryGetValue(key, out var existing))
                    {
                        existing.IsActive = existing.IsActive || state == AudioSessionState.Active;
                        // Prefer the active session's volume readout if one exists.
                        if (state == AudioSessionState.Active)
                        {
                            existing.Volume = volume;
                            existing.IsMuted = isMuted;
                        }
                    }
                    else
                    {
                        grouped[key] = new AudioAppEntry
                        {
                            Key = key,
                            Name = name,
                            IsSystemSounds = isSystemSounds,
                            ProcessId = pid,
                            Volume = volume,
                            IsMuted = isMuted,
                            Icon = icon,
                            IsActive = state == AudioSessionState.Active
                        };
                    }
                }
                finally
                {
                    Marshal.ReleaseComObject(sessionControl);
                }
            }
        });

        // Sort: active apps first, then alphabetical, keeping System Sounds at the end.
        return grouped.Values
            .OrderBy(a => a.IsSystemSounds ? 1 : 0)
            .ThenByDescending(a => a.IsActive)
            .ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public bool SetAppVolume(AudioAppEntry target, float newVolume, bool unmuteIfIncreasing = true)
    {
        var clamped = Math.Clamp(newVolume, 0f, 1f);
        var updated = false;

        WithSessionEnumerator(enumerator =>
        {
            if (enumerator.GetCount(out var count) != 0)
            {
                return;
            }

            for (var i = 0; i < count; i++)
            {
                if (enumerator.GetSession(i, out var sessionControl) != 0 || sessionControl == null)
                {
                    continue;
                }

                try
                {
                    if (sessionControl.GetState(out var state) != 0 || state == AudioSessionState.Expired)
                    {
                        continue;
                    }

                    if (sessionControl is not IAudioSessionControl2 control2 ||
                        sessionControl is not ISimpleAudioVolume simpleVolume)
                    {
                        continue;
                    }

                    if (!MatchesTarget(target, control2, sessionControl))
                    {
                        continue;
                    }

                    var eventContext = Guid.Empty;
                    simpleVolume.SetMasterVolume(clamped, ref eventContext);

                    if (unmuteIfIncreasing && clamped > 0f && target.IsMuted)
                    {
                        simpleVolume.SetMute(false, ref eventContext);
                        target.IsMuted = false;
                    }

                    target.Volume = clamped;
                    updated = true;
                }
                finally
                {
                    Marshal.ReleaseComObject(sessionControl);
                }
            }
        });

        return updated;
    }

    private static bool MatchesTarget(
        AudioAppEntry target,
        IAudioSessionControl2 control2,
        IAudioSessionControl control)
    {
        var isSystemSounds = control2.IsSystemSoundsSession() == 0;
        if (target.IsSystemSounds)
        {
            return isSystemSounds;
        }

        if (isSystemSounds)
        {
            return false;
        }

        control2.GetProcessId(out var pid);
        var (resolvedName, exePath) = ResolveProcessInfo(pid, control);
        var key = !string.IsNullOrWhiteSpace(exePath)
            ? $"EXE:{exePath}"
            : $"PID:{pid}:{resolvedName}";

        return string.Equals(key, target.Key, StringComparison.OrdinalIgnoreCase);
    }

    private static void WithSessionEnumerator(Action<IAudioSessionEnumerator> action)
    {
        IMMDeviceEnumerator? deviceEnumerator = null;
        IMMDevice? device = null;
        object? managerObj = null;
        IAudioSessionEnumerator? sessionEnumerator = null;

        try
        {
            deviceEnumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            if (deviceEnumerator.GetDefaultAudioEndpoint(EDataFlow.Render, ERole.Multimedia, out device) != 0 ||
                device == null)
            {
                return;
            }

            var iid = AudioSessionManager2Iid;
            if (device.Activate(ref iid, ClsCtxAll, IntPtr.Zero, out managerObj) != 0 ||
                managerObj is not IAudioSessionManager2 manager)
            {
                return;
            }

            if (manager.GetSessionEnumerator(out sessionEnumerator) != 0 || sessionEnumerator == null)
            {
                return;
            }

            action(sessionEnumerator);
        }
        catch
        {
            // Audio endpoint can momentarily be unavailable (e.g. device switch); fail gracefully.
        }
        finally
        {
            if (sessionEnumerator != null) Marshal.ReleaseComObject(sessionEnumerator);
            if (managerObj != null) Marshal.ReleaseComObject(managerObj);
            if (device != null) Marshal.ReleaseComObject(device);
            if (deviceEnumerator != null) Marshal.ReleaseComObject(deviceEnumerator);
        }
    }

    private static (string Name, string? ExePath) ResolveProcessInfo(uint pid, IAudioSessionControl control)
    {
        string? exePath = null;
        string? processName = null;
        string? fileDescription = null;

        if (pid > 0)
        {
            try
            {
                using var proc = Process.GetProcessById((int)pid);
                processName = proc.ProcessName;
                try
                {
                    exePath = proc.MainModule?.FileName;
                    if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
                    {
                        var info = FileVersionInfo.GetVersionInfo(exePath);
                        if (!string.IsNullOrWhiteSpace(info.FileDescription))
                        {
                            fileDescription = info.FileDescription.Trim();
                        }
                    }
                }
                catch
                {
                    // Protected/elevated process: MainModule may not be readable; ProcessName still works.
                }
            }
            catch
            {
                // Process may have exited.
            }
        }

        string? sessionDisplayName = null;
        if (control.GetDisplayName(out var rawDisplayName) == 0 &&
            !string.IsNullOrWhiteSpace(rawDisplayName) &&
            !rawDisplayName.StartsWith("@", StringComparison.Ordinal))
        {
            sessionDisplayName = rawDisplayName.Trim();
        }

        var finalName = !string.IsNullOrWhiteSpace(sessionDisplayName)
            ? sessionDisplayName
            : !string.IsNullOrWhiteSpace(fileDescription)
                ? fileDescription
                : !string.IsNullOrWhiteSpace(processName)
                    ? processName
                    : $"App {pid}";

        return (finalName, exePath);
    }

    private static ImageSource? ExtractIconSafe(string? exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
        {
            return null;
        }

        try
        {
            using var icon = Icon.ExtractAssociatedIcon(exePath);
            if (icon == null)
            {
                return null;
            }

            var source = Imaging.CreateBitmapSourceFromHIcon(
                icon.Handle,
                Int32Rect.Empty,
                BitmapSizeOptions.FromWidthAndHeight(32, 32));
            source.Freeze();
            return source;
        }
        catch
        {
            return null;
        }
    }
}
