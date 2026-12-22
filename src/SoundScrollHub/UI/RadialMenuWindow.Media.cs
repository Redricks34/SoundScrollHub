using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using SoundScrollHub.Audio;
using SoundScrollHub.Media;

namespace SoundScrollHub.UI;

public partial class RadialMenuWindow
{
    private static readonly SolidColorBrush MediaArtScrimBrush = CreateFrozenBrush(0x88, 0x0C, 0x0D, 0x12);
    private static readonly SolidColorBrush MediaArtLightScrimBrush = CreateFrozenBrush(0x36, 0x0C, 0x0D, 0x12);

    private void EnterMediaPlayerMode(int focusPetalIndex = 0)
    {
        _returnToMediaAfterVolumeDial = false;
        TransitionToView(() =>
        {
            _mode = MenuViewMode.MediaPlayer;
            _selectedIndex = focusPetalIndex;
        });

        StartMediaTickTimer();
        RefreshMediaSnapshotAsync(rerenderOnChange: true);
    }

    private void StartMediaTickTimer()
    {
        _mediaTickCounter = 0;
        if (!_mediaTickTimer.IsEnabled)
        {
            _mediaTickTimer.Start();
        }
    }

    private void StopMediaTickTimer()
    {
        if (_mediaTickTimer.IsEnabled)
        {
            _mediaTickTimer.Stop();
        }
    }

    private void OnMediaTick()
    {
        if (!IsVisible || _isClosing || (_mode != MenuViewMode.MediaPlayer && _mode != MenuViewMode.MediaSeekAdjust))
        {
            StopMediaTickTimer();
            return;
        }

        _mediaTickCounter++;

        if (_mode == MenuViewMode.MediaPlayer)
        {
            UpdateMediaCenterProgressArc();
            if (_mediaTickCounter % 4 == 0)
            {
                RefreshMediaSnapshotAsync(rerenderOnChange: true);
            }
        }
        else if (_mode == MenuViewMode.MediaSeekAdjust)
        {
            // While user is actively spinning, let their live preview position lead;
            // once idle for >700ms, resume smooth dynamic playback progression.
            var sinceSeek = (DateTime.UtcNow - _lastUserSeekUtc).TotalMilliseconds;
            if (sinceSeek > 700 && _mediaSnapshot.HasSession && _mediaSnapshot.Duration > TimeSpan.Zero)
            {
                var livePos = _mediaSnapshot.GetLivePosition();
                var pct = _mediaSnapshot.GetLivePercent();
                UpdateCircularDialInPlace(pct, FormatDuration(livePos));
            }

            if (_mediaTickCounter % 5 == 0 && sinceSeek > 1000)
            {
                RefreshMediaSnapshotAsync(rerenderOnChange: false);
            }
        }
    }

    private void RefreshMediaSnapshotAsync(bool rerenderOnChange)
    {
        _ = Task.Run(() => _mediaService.GetSnapshotAsync()).ContinueWith(t =>
        {
            if (t.IsFaulted || t.IsCanceled)
            {
                return;
            }

            var snap = t.Result;
            Dispatcher.BeginInvoke(() =>
            {
                var prev = _mediaSnapshot;
                var visualChanged =
                    prev.HasSession != snap.HasSession ||
                    prev.IsPlaying != snap.IsPlaying ||
                    prev.SessionCount != snap.SessionCount ||
                    prev.CanSeek != snap.CanSeek ||
                    !string.Equals(prev.Title, snap.Title, StringComparison.Ordinal) ||
                    !string.Equals(prev.Artist, snap.Artist, StringComparison.Ordinal) ||
                    !ReferenceEquals(prev.Thumbnail, snap.Thumbnail);

                _mediaSnapshot = snap;

                if (!IsVisible || _isClosing || _isSwitchingMenu)
                {
                    return;
                }

                if (_mode == MenuViewMode.MediaPlayer)
                {
                    if (rerenderOnChange && visualChanged)
                    {
                        RenderCurrentView(animateSelection: false);
                    }
                    else
                    {
                        UpdateMediaCenterProgressArc();
                        UpdateCenterText();
                    }
                }
                else if (_mode == MenuViewMode.MediaSeekAdjust)
                {
                    if (visualChanged)
                    {
                        RenderCurrentView(animateSelection: false);
                    }
                    else if ((DateTime.UtcNow - _lastUserSeekUtc).TotalMilliseconds > 700)
                    {
                        UpdateCircularDialInPlace(snap.GetLivePercent(), FormatDuration(snap.GetLivePosition()));
                    }
                }
                else if (_mode == MenuViewMode.MainMenu)
                {
                    UpdateCenterText();
                }
            });
        });
    }

    private void HandleMediaPlayerConfirm()
    {
        if (_selectedIndex == BackPetalIndex)
        {
            StopMediaTickTimer();
            TransitionToView(() =>
            {
                _mode = MenuViewMode.MainMenu;
                _selectedIndex = FindMainMenuSlotIndex("media");
            });
            return;
        }

        switch (_selectedIndex)
        {
            case 0: // Play / Pause
                _ = ExecuteMediaCommandAsync(() => _mediaService.TogglePlayPauseAsync());
                break;

            case 1: // Next track
                _ = ExecuteMediaCommandAsync(() => _mediaService.SkipNextAsync());
                break;

            case 7: // Previous track
                _ = ExecuteMediaCommandAsync(() => _mediaService.SkipPreviousAsync());
                break;

            case 2: // Volume for the active media player app
                OpenMediaPlayerVolumeDial();
                break;

            case 3: // Dynamic seek dial
                if (_mediaSnapshot.HasSession && _mediaSnapshot.Duration > TimeSpan.Zero)
                {
                    _mediaSeekPreviewPos = _mediaSnapshot.GetLivePosition();
                    _lastUserSeekUtc = DateTime.MinValue;
                    TransitionToView(() =>
                    {
                        _mode = MenuViewMode.MediaSeekAdjust;
                    }, fanOutNewPetals: false);
                    StartMediaTickTimer();
                }
                break;

            case 4: // Cycle active media player if multiple sessions exist
                if (_mediaSnapshot.SessionCount > 1)
                {
                    _ = ExecuteMediaCommandAsync(async () =>
                    {
                        await _mediaService.CycleSessionAsync().ConfigureAwait(false);
                        return true;
                    });
                }
                break;
        }
    }

    private async Task ExecuteMediaCommandAsync(Func<Task<bool>> command)
    {
        try
        {
            await command().ConfigureAwait(false);
            await Task.Delay(180).ConfigureAwait(false);
            var snap = await _mediaService.GetSnapshotAsync().ConfigureAwait(false);
            await Dispatcher.BeginInvoke(() =>
            {
                _mediaSnapshot = snap;
                if (IsVisible && !_isClosing && !_isSwitchingMenu && _mode == MenuViewMode.MediaPlayer)
                {
                    RenderCurrentView(animateSelection: false);
                }
            });
        }
        catch
        {
            // Ignore transient SMTC errors.
        }
    }

    private void OpenMediaPlayerVolumeDial()
    {
        var sourceHint = MediaControllerService.ExtractProcessHint(_mediaSnapshot.SourceAppId);

        _ = Task.Run(() => _mixerService.GetAppSessions()).ContinueWith(t =>
        {
            if (t.IsFaulted || t.IsCanceled)
            {
                return;
            }

            var sessions = t.Result;
            AudioAppEntry? matched = null;

            if (!string.IsNullOrWhiteSpace(sourceHint))
            {
                matched = sessions
                    .Where(s => !s.IsSystemSounds &&
                                (s.Name.Contains(sourceHint, StringComparison.OrdinalIgnoreCase) ||
                                 s.Key.Contains(sourceHint, StringComparison.OrdinalIgnoreCase)))
                    .OrderByDescending(s => s.IsActive)
                    .FirstOrDefault();
            }

            // Fallback: currently playing non-system audio session (handles UWP/browser PWA edge cases)
            matched ??= sessions.FirstOrDefault(s => !s.IsSystemSounds && s.IsActive)
                     ?? sessions.FirstOrDefault(s => !s.IsSystemSounds);

            Dispatcher.BeginInvoke(() =>
            {
                if (!IsVisible || _isClosing || _mode != MenuViewMode.MediaPlayer || matched == null)
                {
                    return;
                }

                StopMediaTickTimer();
                _returnToMediaAfterVolumeDial = true;
                TransitionToView(() =>
                {
                    _activeApp = matched;
                    _mode = MenuViewMode.AppVolumeAdjust;
                }, fanOutNewPetals: false);
            });
        });
    }

    private void AdjustMediaSeek(int delta)
    {
        if (!_mediaSnapshot.HasSession || _mediaSnapshot.Duration <= TimeSpan.Zero)
        {
            return;
        }

        var duration = _mediaSnapshot.Duration;
        var stepSeconds = duration.TotalMinutes >= 15.0 ? 15.0 : 5.0;

        var sinceLastSeek = (DateTime.UtcNow - _lastUserSeekUtc).TotalMilliseconds;
        var basePos = sinceLastSeek > 1200
            ? _mediaSnapshot.GetLivePosition()
            : _mediaSeekPreviewPos;

        var nextSeconds = Math.Clamp(basePos.TotalSeconds + (delta * stepSeconds), 0.0, duration.TotalSeconds);
        _mediaSeekPreviewPos = TimeSpan.FromSeconds(nextSeconds);
        _lastUserSeekUtc = DateTime.UtcNow;

        var pct = (int)Math.Clamp(Math.Round((nextSeconds / duration.TotalSeconds) * 100.0), 0, 100);
        UpdateCircularDialInPlace(pct, FormatDuration(_mediaSeekPreviewPos));

        // Update local snapshot baseline so dynamic ticking resumes smoothly from the sought point.
        _mediaSnapshot = new MediaSessionSnapshot
        {
            HasSession = _mediaSnapshot.HasSession,
            SourceAppId = _mediaSnapshot.SourceAppId,
            SourceDisplayName = _mediaSnapshot.SourceDisplayName,
            Title = _mediaSnapshot.Title,
            Artist = _mediaSnapshot.Artist,
            IsPlaying = _mediaSnapshot.IsPlaying,
            CanSeek = _mediaSnapshot.CanSeek,
            StartTime = _mediaSnapshot.StartTime,
            EndTime = _mediaSnapshot.EndTime,
            PositionAtUpdate = _mediaSnapshot.StartTime + _mediaSeekPreviewPos,
            LastUpdatedUtc = DateTimeOffset.UtcNow,
            Thumbnail = _mediaSnapshot.Thumbnail,
            SessionCount = _mediaSnapshot.SessionCount
        };

        _mediaService.QueueSeek(_mediaSnapshot.StartTime + _mediaSeekPreviewPos);
    }

    private void BuildMediaPlayer()
    {
        var hasSession = _mediaSnapshot.HasSession;
        var hasMultiple = _mediaSnapshot.SessionCount > 1;
        var canSeek = hasSession && _mediaSnapshot.Duration > TimeSpan.Zero;

        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var iconName = index switch
            {
                0 => _mediaSnapshot.IsPlaying ? "pause" : "play",
                1 => "next",
                2 => "mixer",
                3 when canSeek => "seek",
                4 when hasMultiple => "replace",
                BackPetalIndex => "back",
                7 => "prev",
                _ => null
            };
            var isEmpty = iconName == null;

            AttachPetalSlotContent(index, isEmpty, (container, center, registerStyle) =>
            {
                if (iconName != null)
                {
                    AttachIconSlot(container, center, iconName, 22.0, registerStyle);
                }
                else
                {
                    var dot = new Ellipse { Width = 5, Height = 5, Fill = _theme.DimBorderBrush, IsHitTestVisible = false };
                    PlaceCenteredIn(container, dot, center, 5, 5);
                }
            });
        }

        BuildCenterCircle();
    }

    private void RenderMediaSeekDial()
    {
        var duration = _mediaSnapshot.Duration;
        var pos = (DateTime.UtcNow - _lastUserSeekUtc).TotalMilliseconds <= 1200
            ? _mediaSeekPreviewPos
            : _mediaSnapshot.GetLivePosition();
        var percent = duration.TotalSeconds > 0.1
            ? (int)Math.Clamp(Math.Round((pos.TotalSeconds / duration.TotalSeconds) * 100.0), 0, 100)
            : 0;

        RenderCircularDialFrame(percent);

        // Show subtle circular album artwork behind the live timer if available
        if (_mediaSnapshot.Thumbnail != null)
        {
            var artRadius = DialRingRadius - (DialRingThickness / 2.0) - 2.0;
            var artDia = artRadius * 2.0;
            var artCircle = new Ellipse
            {
                Width = artDia,
                Height = artDia,
                Fill = new ImageBrush(_mediaSnapshot.Thumbnail) { Stretch = Stretch.UniformToFill },
                Opacity = 0.28,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(artCircle, Center - artRadius);
            Canvas.SetTop(artCircle, Center - artRadius);
            MenuCanvas.Children.Add(artCircle);
        }

        var trackCaption = !string.IsNullOrWhiteSpace(_mediaSnapshot.Title)
            ? $"{Truncate(_mediaSnapshot.Title, 16)}\n/ {FormatDuration(duration)}"
            : $"/ {FormatDuration(duration)}";

        RenderDialCenteredContent(
            _icons.GetIcon("seek", _theme.TextBrush, 20.0),
            FormatDuration(pos),
            trackCaption);
    }

    private void AttachMediaCoverArtToCenter(double centerR, double diameter)
    {
        if (_centerContainer == null || _mode != MenuViewMode.MediaPlayer || _mediaSnapshot.Thumbnail == null)
        {
            return;
        }

        var innerR = Math.Max(10.0, centerR - 2.0);
        var innerDia = innerR * 2.0;

        var artEllipse = new Ellipse
        {
            Width = innerDia,
            Height = innerDia,
            Fill = new ImageBrush(_mediaSnapshot.Thumbnail) { Stretch = Stretch.UniformToFill },
            IsHitTestVisible = false
        };
        Canvas.SetLeft(artEllipse, Center - innerR);
        Canvas.SetTop(artEllipse, Center - innerR);
        _centerContainer.Children.Add(artEllipse);

        // Translucent dark scrim so white labels stay sharp while album art remains clearly visible
        var scrim = new Ellipse
        {
            Width = innerDia,
            Height = innerDia,
            Fill = _selectedIndex >= 0 ? MediaArtScrimBrush : MediaArtLightScrimBrush,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(scrim, Center - innerR);
        Canvas.SetTop(scrim, Center - innerR);
        _mediaCenterScrim = scrim;
        _centerContainer.Children.Add(scrim);

        // Live thin progress ring around the inner edge of the center circle
        var ringRadius = centerR - 1.5;
        _mediaCenterProgressArc = new Path
        {
            Stroke = _theme.ActiveSurfaceBrush,
            StrokeThickness = 2.5,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            IsHitTestVisible = false
        };
        _centerContainer.Children.Add(_mediaCenterProgressArc);
        UpdateMediaCenterProgressArc();
    }

    private void UpdateMediaCenterProgressArc()
    {
        if (_mediaCenterProgressArc == null)
        {
            return;
        }

        if (_mediaCenterScrim != null)
        {
            _mediaCenterScrim.Fill = _selectedIndex >= 0 ? MediaArtScrimBrush : MediaArtLightScrimBrush;
        }

        var pct = _mediaSnapshot.GetLivePercent();
        if (!_mediaSnapshot.HasSession || pct <= 0)
        {
            _mediaCenterProgressArc.Visibility = Visibility.Collapsed;
            return;
        }

        var ringRadius = _theme.Config.CenterCircleRadius - 1.5;
        var sweep = Math.Min(359.5, (pct / 100.0) * 360.0);
        _mediaCenterProgressArc.Data = RadialGeometry.CreateArc(Center, ringRadius, -90.0, -90.0 + sweep);
        _mediaCenterProgressArc.Visibility = Visibility.Visible;
    }

    private static string FormatDuration(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        return t.TotalHours >= 1.0
            ? $"{(int)t.TotalHours}:{t.Minutes:D2}:{t.Seconds:D2}"
            : $"{t.Minutes:D2}:{t.Seconds:D2}";
    }
}
