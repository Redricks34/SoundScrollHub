using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using SoundScrollHub.Audio;
using SoundScrollHub.Launch;
using SoundScrollHub.Native;
using SoundScrollHub.Settings;
using SoundScrollHub.Updates;

namespace SoundScrollHub.UI;

public partial class RadialMenuWindow
{
    private void EnterMixerAppsMode()
    {
        TransitionToView(() =>
        {
            _currentPage = 0;
            _pageDirection = PageScrollDirection.None;
            _activeApp = null;
            DisarmBackConfirmation();

            _mode = MenuViewMode.MixerApps;
            _isLoadingApps = true;
            _selectedIndex = _audioApps.Count > 0 ? 0 : BackPetalIndex;
        });

        RefreshAudioAppsAsync(keepKey: null);
    }

    private void ReturnToMixerAppsFromDial()
    {
        if (_returnToMediaAfterVolumeDial)
        {
            _returnToMediaAfterVolumeDial = false;
            _activeApp = null;
            EnterMediaPlayerMode(focusPetalIndex: 2);
            return;
        }

        var previousKey = _activeApp?.Key;
        TransitionToView(() =>
        {
            _activeApp = null;
            _mode = MenuViewMode.MixerApps;
            DisarmBackConfirmation();
        });

        RefreshAudioAppsAsync(keepKey: previousKey);
    }

    private void RefreshAudioAppsAsync(string? keepKey)
    {
        _ = Task.Run(() => _mixerService.GetAppSessions()).ContinueWith(t =>
        {
            if (t.IsFaulted || t.IsCanceled)
            {
                return;
            }

            var apps = t.Result;
            Dispatcher.BeginInvoke(() =>
            {
                _audioApps = apps;
                _isLoadingApps = false;

                if (_mode != MenuViewMode.MixerApps)
                {
                    return;
                }

                var totalPages = GetPageCount(_audioApps.Count);
                if (_currentPage >= totalPages)
                {
                    _currentPage = Math.Max(0, totalPages - 1);
                }

                if (!string.IsNullOrEmpty(keepKey))
                {
                    var idxInList = _audioApps.FindIndex(a =>
                        string.Equals(a.Key, keepKey, StringComparison.OrdinalIgnoreCase));
                    if (idxInList >= 0)
                    {
                        (_currentPage, _selectedIndex) = GetItemLocation(_audioApps.Count, idxInList);
                    }
                }
                else if (_selectedIndex == BackPetalIndex && _audioApps.Count > 0)
                {
                    _selectedIndex = 0;
                }

                if (IsVisible && !_isClosing && !_isSwitchingMenu)
                {
                    RenderCurrentView();
                }
            });
        });
    }

    private void HandleMixerConfirmPress()
    {
        if (_selectedIndex == BackPetalIndex)
        {
            if (_backArmed)
            {
                DisarmBackConfirmation();
                TransitionToView(() =>
                {
                    _mode = MenuViewMode.MainMenu;
                    _selectedIndex = FindMainMenuSlotIndex("mixer");
                    _pageDirection = PageScrollDirection.None;
                });
            }
            else
            {
                _backArmed = true;
                _backConfirmTimer.Stop();
                _backConfirmTimer.Start();
                UpdatePetalSelectionVisuals(animate: false);
            }
            return;
        }

        DisarmBackConfirmation();

        if (NeedsPaging(_audioApps.Count) && _selectedIndex == PageScrollPetalIndex)
        {
            var totalPages = GetPageCount(_audioApps.Count);
            if (totalPages > 1)
            {
                if (_pageDirection == PageScrollDirection.Backward && _currentPage > 0)
                {
                    _currentPage--;
                    RenderCurrentView();
                }
                else if (_pageDirection == PageScrollDirection.Forward && _currentPage < totalPages - 1)
                {
                    _currentPage++;
                    RenderCurrentView();
                }
            }
            return;
        }

        var app = GetAppAtPetalIndex(_selectedIndex);
        if (app != null)
        {
            TransitionToView(() =>
            {
                _activeApp = app;
                _mode = MenuViewMode.AppVolumeAdjust;
            }, fanOutNewPetals: false);
            return;
        }

        if (_selectedIndex < 0)
        {
            CloseMenu();
        }
    }

    private void AdjustActiveAppVolume(int delta)
    {
        if (_activeApp == null)
        {
            return;
        }

        var stepPercent = Math.Clamp(_settingsService.Current.VolumeStepPercent, 1, 100);
        var currentPercent = (int)Math.Round(_activeApp.Volume * 100f);
        var nextPercent = Math.Clamp(currentPercent + (delta * stepPercent), 0, 100);
        var nextVolume = nextPercent / 100f;

        _mixerService.QueueSetAppVolume(_activeApp, nextVolume, unmuteIfIncreasing: delta > 0);
        UpdateCircularDialInPlace(nextPercent, _activeApp.IsMuted ? "MUTE" : $"{nextPercent}%");
    }

    private void DisarmBackConfirmation()
    {
        _backArmed = false;
        _backConfirmTimer.Stop();
    }


    private AudioAppEntry? GetAppAtPetalIndex(int petalIndex)
    {
        var idx = GetItemIndexForPetal(_audioApps.Count, _currentPage, petalIndex);
        return idx >= 0 ? _audioApps[idx] : null;
    }


    private void BuildMixerApps()
    {
        var hasPaging = NeedsPaging(_audioApps.Count);
        var totalPages = GetPageCount(_audioApps.Count);

        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var isPagePetal = hasPaging && index == PageScrollPetalIndex;
            var isBackPetal = index == BackPetalIndex;
            var app = (!isPagePetal && !isBackPetal) ? GetAppAtPetalIndex(index) : null;
            var isEmpty = !isPagePetal && !isBackPetal && app == null;

            AttachPetalSlotContent(index, isEmpty, (container, center, registerStyle) =>
            {
                if (isPagePetal)
                {
                    var arrowBlock = new TextBlock
                    {
                        FontFamily = _theme.UiFont,
                        FontSize = 15,
                        FontWeight = FontWeights.Bold,
                        TextAlignment = TextAlignment.Center,
                        LineHeight = 16
                    };
                    var pageBlock = new TextBlock
                    {
                        Text = $"{_currentPage + 1}/{totalPages}",
                        FontFamily = _theme.UiFont,
                        FontSize = 10,
                        FontWeight = FontWeights.SemiBold,
                        TextAlignment = TextAlignment.Center
                    };
                    Typography.SetNumeralAlignment(pageBlock, FontNumeralAlignment.Tabular);

                    var panel = CreateCenteredStack(arrowBlock, pageBlock);
                    PlaceCenteredIn(container, panel, center, 44, 34);

                    registerStyle((isSelected, fg) =>
                    {
                        arrowBlock.Text = FormatPageArrowGlyph(isSelected, _currentPage, totalPages);
                        arrowBlock.Foreground = fg;
                        pageBlock.Foreground = fg;
                    });
                }
                else if (isBackPetal)
                {
                    var iconHost = new ContentControl
                    {
                        HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                        IsHitTestVisible = false
                    };
                    var hintBlock = new TextBlock
                    {
                        FontFamily = _theme.UiFont,
                        FontSize = 10,
                        FontWeight = FontWeights.Bold,
                        TextAlignment = TextAlignment.Center
                    };

                    var panel = CreateCenteredStack(iconHost, hintBlock);
                    PlaceCenteredIn(container, panel, center, 40, 34);

                    registerStyle((_, fg) =>
                    {
                        iconHost.Content = _icons.GetIcon("back", fg, 18.0);
                        hintBlock.Text = _backArmed ? "×2!" : "×2";
                        hintBlock.Foreground = fg;
                    });
                }
                else if (app != null)
                {
                    var iconHost = new ContentControl
                    {
                        HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                        Margin = new Thickness(0, 0, 0, 2),
                        IsHitTestVisible = false
                    };
                    var volBlock = new TextBlock
                    {
                        Text = app.IsMuted ? "MUTE" : $"{(int)Math.Round(app.Volume * 100)}%",
                        FontFamily = _theme.UiFont,
                        FontSize = 10,
                        TextAlignment = TextAlignment.Center
                    };
                    Typography.SetNumeralAlignment(volBlock, FontNumeralAlignment.Tabular);

                    if (app.Icon != null)
                    {
                        iconHost.Content = new System.Windows.Controls.Image
                        {
                            Source = app.Icon,
                            Width = 22,
                            Height = 22
                        };
                    }

                    var panel = CreateCenteredStack(iconHost, volBlock);
                    PlaceCenteredIn(container, panel, center, 44, 38);

                    registerStyle((isSelected, fg) =>
                    {
                        if (app.Icon == null)
                        {
                            if (app.IsSystemSounds)
                            {
                                iconHost.Content = _icons.GetIcon("mixer", fg, 20.0);
                            }
                            else
                            {
                                var initials = string.IsNullOrWhiteSpace(app.Name)
                                    ? "?"
                                    : app.Name.Substring(0, Math.Min(2, app.Name.Length)).ToUpperInvariant();
                                iconHost.Content = new TextBlock
                                {
                                    Text = initials,
                                    Foreground = fg,
                                    FontFamily = _theme.UiFont,
                                    FontSize = 13,
                                    FontWeight = FontWeights.Bold,
                                    TextAlignment = TextAlignment.Center
                                };
                            }
                        }

                        volBlock.Foreground = fg;
                        volBlock.FontWeight = isSelected ? FontWeights.Bold : FontWeights.SemiBold;
                    });
                }
                else
                {
                    var dot = new Ellipse
                    {
                        Width = 5,
                        Height = 5,
                        Fill = _theme.DimBorderBrush,
                        IsHitTestVisible = false
                    };
                    PlaceCenteredIn(container, dot, center, 5, 5);
                }
            });
        }

        BuildCenterCircle();

        // Keep the floating dragged icon & target highlight visible across page flips.
        if (_editorIsDragging && _editorPickedGlobalIndex >= 0 && _editorPickedGlobalIndex < _editorDraftSlots.Count)
        {
            CreateEditorDragGhost(_editorDraftSlots[_editorPickedGlobalIndex], _editorLastMousePos);
            UpdateEditorDropHighlight();
        }
    }


    private void RenderAppVolumeDial()
    {
        if (_activeApp == null)
        {
            return;
        }

        var volume = Math.Clamp(_activeApp.Volume, 0f, 1f);
        var percent = (int)Math.Round(volume * 100f);

        RenderCircularDialFrame(percent);

        FrameworkElement topIcon = _activeApp.Icon != null
            ? new System.Windows.Controls.Image
            {
                Source = _activeApp.Icon,
                Width = 24,
                Height = 24,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center
            }
            : _icons.GetIcon("mixer", _theme.TextBrush, 22.0);

        RenderDialCenteredContent(
            topIcon,
            _activeApp.IsMuted ? "MUTE" : $"{percent}%",
            Truncate(_activeApp.Name, 22));
    }

    private void RenderVolumeStepDial()
    {
        var step = Math.Clamp(_pendingVolumeStep, 1, 100);
        RenderCircularDialFrame(step);

        RenderDialCenteredContent(
            _icons.GetIcon("step", _theme.TextBrush, 22.0),
            $"±{step}%",
            "Шаг звука");
    }

    private void RenderCircularDialFrame(int percent)
    {
        var outerDisc = new Ellipse
        {
            Width = DialOuterRadius * 2.0,
            Height = DialOuterRadius * 2.0,
            Fill = _theme.CenterSurfaceBrush,
            Stroke = _theme.BorderBrush,
            StrokeThickness = _theme.Config.BorderThickness,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(outerDisc, Center - DialOuterRadius);
        Canvas.SetTop(outerDisc, Center - DialOuterRadius);
        MenuCanvas.Children.Add(outerDisc);

        // Subtle hardware encoder tick marks around the perimeter
        const int tickCount = 24;
        for (var t = 0; t < tickCount; t++)
        {
            var angleDeg = -90.0 + (t * (360.0 / tickCount));
            var isMajor = t % 6 == 0;
            var rInner = isMajor ? DialOuterRadius - 9.0 : DialOuterRadius - 6.5;
            var rOuter = DialOuterRadius - 3.5;

            var p1 = RadialGeometry.PolarToCartesian(Center, rInner, angleDeg);
            var p2 = RadialGeometry.PolarToCartesian(Center, rOuter, angleDeg);

            MenuCanvas.Children.Add(new Line
            {
                X1 = p1.X,
                Y1 = p1.Y,
                X2 = p2.X,
                Y2 = p2.Y,
                Stroke = isMajor ? DialMajorTickBrush : DialMinorTickBrush,
                StrokeThickness = isMajor ? 1.5 : 1.0,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                IsHitTestVisible = false
            });
        }

        var ringEllipseSize = (DialRingRadius * 2.0) + DialRingThickness;
        var ringEllipseOffset = Center - (ringEllipseSize / 2.0);

        var trackRing = new Ellipse
        {
            Width = ringEllipseSize,
            Height = ringEllipseSize,
            Fill = System.Windows.Media.Brushes.Transparent,
            Stroke = _theme.DialTrackBrush,
            StrokeThickness = DialRingThickness,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(trackRing, ringEllipseOffset);
        Canvas.SetTop(trackRing, ringEllipseOffset);
        MenuCanvas.Children.Add(trackRing);

        _dialFullRing = new Ellipse
        {
            Width = ringEllipseSize,
            Height = ringEllipseSize,
            Fill = System.Windows.Media.Brushes.Transparent,
            Stroke = _theme.ActiveSurfaceBrush,
            StrokeThickness = DialRingThickness,
            Visibility = percent >= 100 ? Visibility.Visible : Visibility.Collapsed,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(_dialFullRing, ringEllipseOffset);
        Canvas.SetTop(_dialFullRing, ringEllipseOffset);
        MenuCanvas.Children.Add(_dialFullRing);

        _dialArcPath = new Path
        {
            Stroke = _theme.ActiveSurfaceBrush,
            StrokeThickness = DialRingThickness,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Visibility = percent is > 0 and < 100 ? Visibility.Visible : Visibility.Collapsed,
            IsHitTestVisible = false
        };
        if (percent is > 0 and < 100)
        {
            var sweepDegrees = (percent / 100.0) * 360.0;
            _dialArcPath.Data = RadialGeometry.CreateArc(Center, DialRingRadius, -90.0, -90.0 + sweepDegrees);
        }
        MenuCanvas.Children.Add(_dialArcPath);
    }

    private void UpdateCircularDialInPlace(int percent, string primaryValue)
    {
        if (_dialArcPath == null || _dialFullRing == null || _dialValueBlock == null)
        {
            RenderCurrentView();
            return;
        }

        _dialValueBlock.Text = primaryValue;

        if (percent >= 100)
        {
            _dialFullRing.Visibility = Visibility.Visible;
            _dialArcPath.Visibility = Visibility.Collapsed;
        }
        else if (percent > 0)
        {
            _dialFullRing.Visibility = Visibility.Collapsed;
            var sweepDegrees = (percent / 100.0) * 360.0;
            _dialArcPath.Data = RadialGeometry.CreateArc(Center, DialRingRadius, -90.0, -90.0 + sweepDegrees);
            _dialArcPath.Visibility = Visibility.Visible;
        }
        else
        {
            _dialFullRing.Visibility = Visibility.Collapsed;
            _dialArcPath.Visibility = Visibility.Collapsed;
        }
    }

    private void RenderDialCenteredContent(FrameworkElement icon, string primaryValue, string label)
    {
        var innerBoxSize = (DialRingRadius - DialRingThickness) * 1.85;
        var grid = new Grid
        {
            Width = innerBoxSize,
            Height = innerBoxSize,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(grid, Center - (innerBoxSize / 2.0));
        Canvas.SetTop(grid, Center - (innerBoxSize / 2.0));

        var stack = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Vertical,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = System.Windows.VerticalAlignment.Center
        };

        icon.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
        icon.Margin = new Thickness(0, 0, 0, 4);
        stack.Children.Add(icon);

        var valueBlock = new TextBlock
        {
            Text = primaryValue,
            Foreground = _theme.TextBrush,
            FontFamily = _theme.UiFont,
            FontSize = _theme.Config.DialValueFontSize,
            FontWeight = FontWeights.SemiBold,
            TextAlignment = TextAlignment.Center,
            LineHeight = _theme.Config.DialValueFontSize + 2
        };
        Typography.SetNumeralAlignment(valueBlock, FontNumeralAlignment.Tabular);
        _dialValueBlock = valueBlock;
        stack.Children.Add(valueBlock);

        stack.Children.Add(new TextBlock
        {
            Text = label,
            Foreground = _theme.MutedTextBrush,
            FontFamily = _theme.UiFont,
            FontSize = 11.5,
            FontWeight = FontWeights.Normal,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = innerBoxSize - 8,
            Margin = new Thickness(0, 4, 0, 0)
        });

        grid.Children.Add(stack);
        MenuCanvas.Children.Add(grid);
    }
}
