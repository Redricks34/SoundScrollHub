using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace SoundScrollHub.Media;

public sealed class MediaSessionSnapshot
{
    public bool HasSession { get; init; }
    public string SourceAppId { get; init; } = string.Empty;
    public string SourceDisplayName { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Artist { get; init; } = string.Empty;
    public bool IsPlaying { get; init; }
    public bool CanSeek { get; init; }
    public TimeSpan StartTime { get; init; }
    public TimeSpan EndTime { get; init; }
    public TimeSpan PositionAtUpdate { get; init; }
    public DateTimeOffset LastUpdatedUtc { get; init; }
    public ImageSource? Thumbnail { get; init; }
    public int SessionCount { get; init; }

    public TimeSpan Duration => EndTime > StartTime ? EndTime - StartTime : TimeSpan.Zero;

    public TimeSpan GetLivePosition()
    {
        if (!HasSession || Duration <= TimeSpan.Zero)
        {
            return TimeSpan.Zero;
        }

        var pos = PositionAtUpdate;
        if (IsPlaying && LastUpdatedUtc != default)
        {
            var elapsed = DateTimeOffset.UtcNow - LastUpdatedUtc;
            if (elapsed > TimeSpan.Zero && elapsed < TimeSpan.FromHours(12))
            {
                pos += elapsed;
            }
        }

        if (pos < StartTime) pos = StartTime;
        if (pos > EndTime) pos = EndTime;
        return pos - StartTime;
    }

    public int GetLivePercent()
    {
        var dur = Duration;
        if (dur.TotalSeconds <= 0.1)
        {
            return 0;
        }

        var pos = GetLivePosition();
        return (int)Math.Clamp(Math.Round((pos.TotalSeconds / dur.TotalSeconds) * 100.0), 0, 100);
    }
}

/// <summary>
/// Controls active Windows media sessions (YouTube in browsers, Spotify, Yandex Music, VLC, etc.)
/// via Windows Global System Media Transport Controls (GSMTC).
/// </summary>
public sealed class MediaControllerService
{
    private readonly SemaphoreSlim _initLock = new(1, 1);
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private string? _userPinnedSessionId;

    // Cache decoded thumbnail by (sourceAppId, title, artist) so we don't re-read streams on every timeline tick.
    private string _cachedThumbKey = string.Empty;
    private ImageSource? _cachedThumbnail;

    // Coalesced background seek writer so rapid knob rotations stay silky smooth.
    private readonly object _seekLock = new();
    private long? _pendingSeekTicks;
    private bool _isSeekScheduled;

    private async Task<GlobalSystemMediaTransportControlsSessionManager?> EnsureManagerAsync()
    {
        if (_manager != null)
        {
            return _manager;
        }

        await _initLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_manager == null)
            {
                _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            }
        }
        catch
        {
            // SMTC unavailable on unsupported environments.
        }
        finally
        {
            _initLock.Release();
        }

        return _manager;
    }

    private GlobalSystemMediaTransportControlsSession? ResolveActiveSession(
        GlobalSystemMediaTransportControlsSessionManager manager,
        out int sessionCount)
    {
        var sessions = manager.GetSessions();
        sessionCount = sessions?.Count ?? 0;
        if (sessionCount == 0 || sessions == null)
        {
            _userPinnedSessionId = null;
            return null;
        }

        // 1. If the user explicitly cycled to a specific player via "Switch player", honor it while alive.
        if (!string.IsNullOrWhiteSpace(_userPinnedSessionId))
        {
            var pinned = sessions.FirstOrDefault(s =>
                string.Equals(s.SourceAppUserModelId, _userPinnedSessionId, StringComparison.OrdinalIgnoreCase));
            if (pinned != null)
            {
                return pinned;
            }
            _userPinnedSessionId = null;
        }

        // 2. Always prefer a currently PLAYING session (preferring Windows' current session if it is playing).
        var current = manager.GetCurrentSession();
        if (current != null && IsSessionPlaying(current))
        {
            return current;
        }

        foreach (var s in sessions)
        {
            if (IsSessionPlaying(s))
            {
                return s;
            }
        }

        // 3. Otherwise fall back to Windows' current session (last interacted), then first available.
        return current ?? sessions[0];
    }

    private static bool IsSessionPlaying(GlobalSystemMediaTransportControlsSession session)
    {
        try
        {
            return session.GetPlaybackInfo()?.PlaybackStatus ==
                   GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        }
        catch
        {
            return false;
        }
    }

    public async Task<MediaSessionSnapshot> GetSnapshotAsync()
    {
        try
        {
            var manager = await EnsureManagerAsync().ConfigureAwait(false);
            if (manager == null)
            {
                return new MediaSessionSnapshot();
            }

            var session = ResolveActiveSession(manager, out var sessionCount);
            if (session == null)
            {
                return new MediaSessionSnapshot();
            }

            var sourceId = session.SourceAppUserModelId ?? string.Empty;
            var playbackInfo = session.GetPlaybackInfo();
            var isPlaying = playbackInfo?.PlaybackStatus ==
                            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            var controls = playbackInfo?.Controls;

            var timeline = session.GetTimelineProperties();
            var start = timeline?.StartTime ?? TimeSpan.Zero;
            var end = timeline?.EndTime ?? TimeSpan.Zero;
            var pos = timeline?.Position ?? TimeSpan.Zero;
            var lastUpdated = timeline?.LastUpdatedTime ?? DateTimeOffset.UtcNow;
            var hasValidDuration = end > start && (end - start).TotalSeconds >= 1.0;
            var canSeek = hasValidDuration && (controls?.IsPlaybackPositionEnabled ?? true);

            string title = string.Empty;
            string artist = string.Empty;
            ImageSource? thumb = null;

            try
            {
                var props = await session.TryGetMediaPropertiesAsync();
                if (props != null)
                {
                    title = (props.Title ?? string.Empty).Trim();
                    artist = (props.Artist ?? string.Empty).Trim();

                    var thumbKey = $"{sourceId}|{title}|{artist}";
                    if (string.Equals(thumbKey, _cachedThumbKey, StringComparison.Ordinal) && _cachedThumbnail != null)
                    {
                        thumb = _cachedThumbnail;
                    }
                    else if (props.Thumbnail != null)
                    {
                        thumb = await DecodeThumbnailAsync(props.Thumbnail).ConfigureAwait(false);
                        _cachedThumbKey = thumbKey;
                        _cachedThumbnail = thumb;
                    }
                    else
                    {
                        _cachedThumbKey = thumbKey;
                        _cachedThumbnail = null;
                    }
                }
            }
            catch
            {
                // Some sessions briefly reject media properties during track transitions.
            }

            return new MediaSessionSnapshot
            {
                HasSession = true,
                SourceAppId = sourceId,
                SourceDisplayName = FormatSourceAppName(sourceId),
                Title = title,
                Artist = artist,
                IsPlaying = isPlaying,
                CanSeek = canSeek,
                StartTime = start,
                EndTime = end,
                PositionAtUpdate = pos,
                LastUpdatedUtc = lastUpdated,
                Thumbnail = thumb,
                SessionCount = sessionCount
            };
        }
        catch
        {
            return new MediaSessionSnapshot();
        }
    }

    public async Task<bool> TogglePlayPauseAsync()
    {
        var manager = await EnsureManagerAsync().ConfigureAwait(false);
        if (manager == null) return false;
        var session = ResolveActiveSession(manager, out _);
        if (session == null) return false;
        try
        {
            return await session.TryTogglePlayPauseAsync();
        }
        catch
        {
            return false;
        }
    }

    public async Task<bool> SkipNextAsync()
    {
        var manager = await EnsureManagerAsync().ConfigureAwait(false);
        if (manager == null) return false;
        var session = ResolveActiveSession(manager, out _);
        if (session == null) return false;
        try
        {
            return await session.TrySkipNextAsync();
        }
        catch
        {
            return false;
        }
    }

    public async Task<bool> SkipPreviousAsync()
    {
        var manager = await EnsureManagerAsync().ConfigureAwait(false);
        if (manager == null) return false;
        var session = ResolveActiveSession(manager, out _);
        if (session == null) return false;
        try
        {
            return await session.TrySkipPreviousAsync();
        }
        catch
        {
            return false;
        }
    }

    public async Task CycleSessionAsync()
    {
        var manager = await EnsureManagerAsync().ConfigureAwait(false);
        if (manager == null) return;
        var sessions = manager.GetSessions();
        if (sessions == null || sessions.Count <= 1) return;

        var active = ResolveActiveSession(manager, out _);
        var currentIdx = -1;
        if (active != null)
        {
            for (var i = 0; i < sessions.Count; i++)
            {
                if (string.Equals(sessions[i].SourceAppUserModelId, active.SourceAppUserModelId, StringComparison.OrdinalIgnoreCase))
                {
                    currentIdx = i;
                    break;
                }
            }
        }

        var nextSession = sessions[(currentIdx + 1) % sessions.Count];
        _userPinnedSessionId = nextSession.SourceAppUserModelId;
        _cachedThumbKey = string.Empty;
        _cachedThumbnail = null;
    }

    /// <summary>
    /// Queues a coalesced playback seek so rapid rotary knob turns never flood the media player.
    /// </summary>
    public void QueueSeek(TimeSpan targetAbsolutePosition)
    {
        var ticks = Math.Max(0L, targetAbsolutePosition.Ticks);
        var shouldStart = false;
        lock (_seekLock)
        {
            _pendingSeekTicks = ticks;
            if (!_isSeekScheduled)
            {
                _isSeekScheduled = true;
                shouldStart = true;
            }
        }

        if (shouldStart)
        {
            _ = Task.Run(DrainSeeksAsync);
        }
    }

    private async Task DrainSeeksAsync()
    {
        while (true)
        {
            long targetTicks;
            lock (_seekLock)
            {
                if (_pendingSeekTicks == null)
                {
                    _isSeekScheduled = false;
                    return;
                }

                targetTicks = _pendingSeekTicks.Value;
                _pendingSeekTicks = null;
            }

            try
            {
                var manager = await EnsureManagerAsync().ConfigureAwait(false);
                var session = manager != null ? ResolveActiveSession(manager, out _) : null;
                if (session != null)
                {
                    await session.TryChangePlaybackPositionAsync(targetTicks);
                }
            }
            catch
            {
                // Ignore seek rejections gracefully.
            }

            // Tiny coalesce delay so fast spins batch into crisp seeks
            await Task.Delay(75).ConfigureAwait(false);
        }
    }

    private static async Task<ImageSource?> DecodeThumbnailAsync(IRandomAccessStreamReference thumbRef)
    {
        try
        {
            using var winrtStream = await thumbRef.OpenReadAsync();
            using var netStream = winrtStream.AsStreamForRead();
            using var ms = new MemoryStream();
            await netStream.CopyToAsync(ms).ConfigureAwait(false);
            ms.Position = 0;

            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 160;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    public static string FormatSourceAppName(string sourceAppId)
    {
        if (string.IsNullOrWhiteSpace(sourceAppId))
        {
            return "Плеер";
        }

        var cleaned = sourceAppId.Trim();
        var bang = cleaned.IndexOf('!');
        if (bang > 0)
        {
            cleaned = cleaned.Substring(0, bang);
        }

        if (cleaned.Contains("spotify", StringComparison.OrdinalIgnoreCase)) return "Spotify";
        if (cleaned.Contains("yandex", StringComparison.OrdinalIgnoreCase) && cleaned.Contains("music", StringComparison.OrdinalIgnoreCase)) return "Яндекс Музыка";
        if (cleaned.Contains("yandex", StringComparison.OrdinalIgnoreCase) || cleaned.Equals("browser.exe", StringComparison.OrdinalIgnoreCase)) return "Яндекс Браузер";
        if (cleaned.Contains("chrome", StringComparison.OrdinalIgnoreCase)) return "Chrome";
        if (cleaned.Contains("msedge", StringComparison.OrdinalIgnoreCase) || cleaned.Contains("edge", StringComparison.OrdinalIgnoreCase)) return "Edge";
        if (cleaned.Contains("firefox", StringComparison.OrdinalIgnoreCase) || cleaned.StartsWith("308046B0AF4A39CB", StringComparison.OrdinalIgnoreCase)) return "Firefox";
        if (cleaned.Contains("brave", StringComparison.OrdinalIgnoreCase)) return "Brave";
        if (cleaned.Contains("vivaldi", StringComparison.OrdinalIgnoreCase)) return "Vivaldi";
        if (cleaned.Contains("opera", StringComparison.OrdinalIgnoreCase)) return "Opera";
        if (cleaned.Contains("browser", StringComparison.OrdinalIgnoreCase)) return "Браузер";
        if (cleaned.Contains("vlc", StringComparison.OrdinalIgnoreCase)) return "VLC";
        if (cleaned.Contains("telegram", StringComparison.OrdinalIgnoreCase)) return "Telegram";

        var fileName = Path.GetFileNameWithoutExtension(cleaned);
        return string.IsNullOrWhiteSpace(fileName) ? cleaned : fileName;
    }

    /// <summary>
    /// Extracts a matching process/executable token from SMTC SourceAppUserModelId to link with WASAPI audio sessions.
    /// </summary>
    public static string ExtractProcessHint(string sourceAppId)
    {
        if (string.IsNullOrWhiteSpace(sourceAppId))
        {
            return string.Empty;
        }

        var cleaned = sourceAppId.Trim();
        var bang = cleaned.IndexOf('!');
        if (bang > 0)
        {
            cleaned = cleaned.Substring(0, bang);
        }

        if (cleaned.StartsWith("308046B0AF4A39CB", StringComparison.OrdinalIgnoreCase)) return "firefox";
        if (cleaned.Contains("yandex", StringComparison.OrdinalIgnoreCase) && !cleaned.Contains("music", StringComparison.OrdinalIgnoreCase)) return "browser";
        if (cleaned.Contains("chrome", StringComparison.OrdinalIgnoreCase)) return "chrome";
        if (cleaned.Contains("msedge", StringComparison.OrdinalIgnoreCase)) return "msedge";
        if (cleaned.Contains("opera", StringComparison.OrdinalIgnoreCase)) return "opera";
        if (cleaned.Contains("brave", StringComparison.OrdinalIgnoreCase)) return "brave";
        if (cleaned.Contains("vivaldi", StringComparison.OrdinalIgnoreCase)) return "vivaldi";
        if (cleaned.Contains("spotify", StringComparison.OrdinalIgnoreCase)) return "spotify";

        var file = Path.GetFileNameWithoutExtension(cleaned);
        if (!string.IsNullOrWhiteSpace(file))
        {
            // Strip UWP package suffix (e.g. "SpotifyAB.SpotifyMusic_zpdnekdrzrea0" -> "spotify")
            var underscore = file.IndexOf('_');
            if (underscore > 0)
            {
                file = file.Substring(0, underscore);
            }

            var dot = file.LastIndexOf('.');
            if (dot >= 0 && dot + 1 < file.Length)
            {
                file = file.Substring(dot + 1);
            }
        }

        return file.Trim();
    }
}
