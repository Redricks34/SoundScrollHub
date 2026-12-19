using System.Collections.Concurrent;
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
    public HashSet<uint> ProcessIds { get; } = new();
    public float Volume { get; set; }
    public bool IsMuted { get; set; }
    public ImageSource? Icon { get; init; }
    public bool IsActive { get; set; }
}

/// <summary>
/// Reads and controls per-application volume sessions from the Windows Volume Mixer (WASAPI).
/// Caches process metadata and icons in memory and applies volume updates off the UI thread
/// so the low-level keyboard hook never stalls even under heavy disk load.
/// </summary>
public sealed class WindowsAudioMixerService
{
    private const uint ClsCtxAll = 23;
    private static readonly Guid AudioSessionManager2Iid = new("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F");

    private sealed record ProcessMetadata(string Name, string? ExePath);

    private readonly ConcurrentDictionary<uint, ProcessMetadata> _processCache = new();
    private readonly ConcurrentDictionary<string, ImageSource?> _iconCache = new(StringComparer.OrdinalIgnoreCase);

    // Coalesced background volume writer so rapid knob spins never block the UI/hook thread.
    private readonly object _volumeWriteLock = new();
    private (AudioAppEntry Target, float Volume, bool Unmute)? _pendingVolumeWrite;
    private bool _isVolumeWriteScheduled;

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
                        var meta = GetOrResolveProcessMetadata(pid, sessionControl);
                        key = !string.IsNullOrWhiteSpace(meta.ExePath)
                            ? $"EXE:{meta.ExePath}"
                            : $"PID:{pid}:{meta.Name}";
                        name = meta.Name;
                        icon = GetOrExtractIcon(meta.ExePath);
                    }

                    if (grouped.TryGetValue(key, out var existing))
                    {
                        if (pid > 0)
                        {
                            existing.ProcessIds.Add(pid);
                        }

                        existing.IsActive = existing.IsActive || state == AudioSessionState.Active;
                        if (state == AudioSessionState.Active)
                        {
                            existing.Volume = volume;
                            existing.IsMuted = isMuted;
                        }
                    }
                    else
                    {
                        var entry = new AudioAppEntry
                        {
                            Key = key,
                            Name = name,
                            IsSystemSounds = isSystemSounds,
                            Volume = volume,
                            IsMuted = isMuted,
                            Icon = icon,
                            IsActive = state == AudioSessionState.Active
                        };

                        if (pid > 0)
                        {
                            entry.ProcessIds.Add(pid);
                        }

                        grouped[key] = entry;
                    }
                }
                finally
                {
                    Marshal.ReleaseComObject(sessionControl);
                }
            }
        });

        var seenPids = new HashSet<uint>();
        foreach (var entry in grouped.Values)
        {
            foreach (var p in entry.ProcessIds)
            {
                seenPids.Add(p);
            }
        }

        // Prune dead PIDs so recycled Windows process IDs never map to stale app names/icons.
        foreach (var cachedPid in _processCache.Keys)
        {
            if (!seenPids.Contains(cachedPid))
            {
                _processCache.TryRemove(cachedPid, out _);
            }
        }

        return grouped.Values
            .OrderBy(a => a.IsSystemSounds ? 1 : 0)
            .ThenByDescending(a => a.IsActive)
            .ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Immediately updates the entry's local state and queues the WASAPI write on a background thread.
    /// Rapid knob rotations coalesce so only the latest target volume is written with zero UI stall.
    /// </summary>
    public void QueueSetAppVolume(AudioAppEntry target, float newVolume, bool unmuteIfIncreasing = true)
    {
        var clamped = Math.Clamp(newVolume, 0f, 1f);
        target.Volume = clamped;
        if (unmuteIfIncreasing && clamped > 0f && target.IsMuted)
        {
            target.IsMuted = false;
        }

        var shouldStartWorker = false;
        lock (_volumeWriteLock)
        {
            _pendingVolumeWrite = (target, clamped, unmuteIfIncreasing);
            if (!_isVolumeWriteScheduled)
            {
                _isVolumeWriteScheduled = true;
                shouldStartWorker = true;
            }
        }

        if (shouldStartWorker)
        {
            _ = Task.Run(DrainVolumeWrites);
        }
    }

    private void DrainVolumeWrites()
    {
        while (true)
        {
            (AudioAppEntry Target, float Volume, bool Unmute) work;
            lock (_volumeWriteLock)
            {
                if (_pendingVolumeWrite == null)
                {
                    _isVolumeWriteScheduled = false;
                    return;
                }

                work = _pendingVolumeWrite.Value;
                _pendingVolumeWrite = null;
            }

            ApplyAppVolumeFast(work.Target, work.Volume, work.Unmute);
        }
    }

    /// <summary>
    /// Fast in-memory session matching (PID / IsSystemSounds) — zero disk I/O.
    /// </summary>
    private static void ApplyAppVolumeFast(AudioAppEntry target, float clamped, bool unmuteIfIncreasing)
    {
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
                    bool matches;
                    if (target.IsSystemSounds)
                    {
                        matches = isSystemSounds;
                    }
                    else if (isSystemSounds)
                    {
                        matches = false;
                    }
                    else
                    {
                        control2.GetProcessId(out var pid);
                        matches = target.ProcessIds.Contains(pid);
                    }

                    if (!matches)
                    {
                        continue;
                    }

                    var eventContext = Guid.Empty;
                    simpleVolume.SetMasterVolume(clamped, ref eventContext);

                    if (unmuteIfIncreasing && clamped > 0f)
                    {
                        simpleVolume.GetMute(out var isMuted);
                        if (isMuted)
                        {
                            simpleVolume.SetMute(false, ref eventContext);
                        }
                    }
                }
                finally
                {
                    Marshal.ReleaseComObject(sessionControl);
                }
            }
        });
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

    private ProcessMetadata GetOrResolveProcessMetadata(uint pid, IAudioSessionControl control)
    {
        if (pid > 0 && _processCache.TryGetValue(pid, out var cached))
        {
            return cached;
        }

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

        var resolved = new ProcessMetadata(finalName, exePath);
        if (pid > 0)
        {
            _processCache[pid] = resolved;
        }

        return resolved;
    }

    private ImageSource? GetOrExtractIcon(string? exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath))
        {
            return null;
        }

        return _iconCache.GetOrAdd(exePath, static path =>
        {
            if (!File.Exists(path))
            {
                return null;
            }

            try
            {
                using var icon = Icon.ExtractAssociatedIcon(path);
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
        });
    }
}
