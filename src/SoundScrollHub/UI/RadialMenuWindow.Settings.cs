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
    private void EnterSettingsMenu(string? focusSettingId = null)
    {
        StopPinFollowTimer();
        SetMouseInteractive(false);
        TransitionToView(() =>
        {
            _mode = MenuViewMode.SettingsMenu;
            _pageDirection = PageScrollDirection.None;
            (_settingsPage, _selectedIndex) = FindSettingsLocation(focusSettingId);
        });
    }

    private void HandleSettingsMenuConfirm()
    {
        if (_selectedIndex == BackPetalIndex)
        {
            TransitionToView(() =>
            {
                _mode = MenuViewMode.MainMenu;
                _selectedIndex = FindMainMenuSlotIndex("settings");
            });
            return;
        }

        var slots = _settingsService.Current.SettingsSlots;
        var itemIdx = GetItemIndexForPetal(slots.Count, _settingsPage, _selectedIndex);
        if (itemIdx < 0 || string.IsNullOrEmpty(slots[itemIdx]))
        {
            return;
        }

        switch (slots[itemIdx])
        {
            case "position":
                TransitionToView(() =>
                {
                    _mode = MenuViewMode.PositionSettings;
                    _selectedIndex = _settingsService.Current.PositionMode == MenuPositionMode.Pinned ? 0 : 1;
                });
                break;

            case "autostart":
                TransitionToView(() =>
                {
                    _mode = MenuViewMode.AutostartSettings;
                    _selectedIndex = 0;
                });
                break;

            case "step":
                TransitionToView(() =>
                {
                    _pendingVolumeStep = Math.Clamp(_settingsService.Current.VolumeStepPercent, 1, 100);
                    _mode = MenuViewMode.VolumeStepAdjust;
                }, fanOutNewPetals: false);
                break;

            case "themes":
                EnterThemeSettings();
                break;

            case "animations":
                TransitionToView(() =>
                {
                    _mode = MenuViewMode.AnimationSettings;
                    _selectedIndex = 0;
                });
                break;

            case "trigger":
                TransitionToView(() =>
                {
                    _mode = MenuViewMode.TriggerModeSettings;
                    _selectedIndex = _settingsService.Current.OpenTriggerMode switch
                    {
                        OpenTriggerMode.SinglePress => 0,
                        OpenTriggerMode.DoublePress => 1,
                        OpenTriggerMode.Hold => 2,
                        _ => 0
                    };
                });
                break;

            case "update":
                TransitionToView(() =>
                {
                    _mode = MenuViewMode.UpdateSettings;
                    _selectedIndex = 0;
                });
                break;

            case "layout":
                TransitionToView(() =>
                {
                    _mode = MenuViewMode.LayoutMenuPicker;
                    _selectedIndex = 0;
                });
                break;

            case "apps_config":
                EnterAppsConfigMenu();
                break;

            case "folder_config":
                EnterFoldersConfigMenu();
                break;

            case "links_config":
                EnterLinksConfigMenu();
                break;

            case "input":
                OpenInputSettingsDialog(isFirstRun: false, reopenWheelInSettings: true);
                break;
        }
    }

    public void OpenInputSettingsDialog(bool isFirstRun, bool reopenWheelInSettings = false)
    {
        if (IsVisible)
        {
            Hide();
        }

        InputHookSuspendRequested?.Invoke(true);
        try
        {
            var dlg = new InputSettingsWindow(
                _settingsService.Current.InputControlMode,
                _settingsService.Current.KeyboardBindings,
                _settingsService.Current.MouseControlEnabled,
                isFirstRun);

            var accepted = dlg.ShowDialog() == true;
            if (accepted || isFirstRun)
            {
                if (accepted)
                {
                    _settingsService.Current.InputControlMode = dlg.SelectedMode;
                    _settingsService.Current.MouseControlEnabled = dlg.SelectedMouseControlEnabled;
                    _settingsService.Current.KeyboardBindings = dlg.SelectedBindings;
                }
                _settingsService.Current.HasCompletedInputSetup = true;
                _settingsService.Save();
                InputSettingsChanged?.Invoke();
            }
        }
        finally
        {
            InputHookSuspendRequested?.Invoke(false);
        }

        if (reopenWheelInSettings)
        {
            _isClosing = false;
            _isSwitchingMenu = false;
            _mode = MenuViewMode.SettingsMenu;
            _pageDirection = PageScrollDirection.None;
            var slots = _settingsService.Current.SettingsSlots;
            var idx = slots.FindIndex(s => string.Equals(s, "input", StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
            {
                (_settingsPage, _selectedIndex) = GetItemLocation(slots.Count, idx);
            }
            else
            {
                _settingsPage = 0;
                _selectedIndex = 0;
            }
            RenderCurrentView();
            SyncMouseInteractiveState();
            Show();
            Win32Helper.BringToTopMostNoActivate(this);
        }
    }


    private void HandleUpdateSettingsConfirm()
    {
        if (_selectedIndex == BackPetalIndex)
        {
            EnterSettingsMenu("update");
            return;
        }

        if (_selectedIndex == 0)
        {
            if (_updateService.Status == UpdateStatus.UpdateAvailable)
            {
                _ = _updateService.DownloadAndInstallAsync(() => Dispatcher.BeginInvoke(_requestAppShutdown));
            }
            else if (_updateService.Status != UpdateStatus.Checking &&
                     _updateService.Status != UpdateStatus.Downloading &&
                     _updateService.Status != UpdateStatus.Installing)
            {
                _ = _updateService.CheckForUpdatesAsync();
            }
        }
        else if (_selectedIndex == 1)
        {
            _settingsService.Current.AutoUpdateEnabled = !_settingsService.Current.AutoUpdateEnabled;
            _settingsService.Save();
            UpdateCenterText();
        }
    }

    private void HandleTriggerModeSettingsConfirm()
    {
        if (_selectedIndex == BackPetalIndex)
        {
            EnterSettingsMenu("trigger");
            return;
        }

        var nextMode = _selectedIndex switch
        {
            0 => (OpenTriggerMode?)OpenTriggerMode.SinglePress,
            1 => OpenTriggerMode.DoublePress,
            2 => OpenTriggerMode.Hold,
            _ => null
        };

        if (nextMode.HasValue)
        {
            _settingsService.Current.OpenTriggerMode = nextMode.Value;
            _settingsService.Save();
            UpdateCenterText();
        }
    }

    private void HandleAnimationSettingsConfirm()
    {
        if (_selectedIndex == BackPetalIndex)
        {
            EnterSettingsMenu("animations");
            return;
        }

        if (_selectedIndex == 0)
        {
            _settingsService.Current.OpenCloseAnimationEnabled = !_settingsService.Current.OpenCloseAnimationEnabled;
            _settingsService.Save();
            UpdateCenterText();
        }
        else if (_selectedIndex == 1)
        {
            _settingsService.Current.PetalHoverPopAnimationEnabled = !_settingsService.Current.PetalHoverPopAnimationEnabled;
            _settingsService.Save();
            UpdatePetalSelectionVisuals(animate: CanAnimatePetalPop);
        }
    }

    private void EnterThemeSettings()
    {
        TransitionToView(() =>
        {
            _themePacks = _theme.GetAvailableThemePacks();
            _pageDirection = PageScrollDirection.None;
            var activeIdx = _themePacks.FindIndex(p =>
                string.Equals(p.Name, _theme.ActiveThemeName, StringComparison.OrdinalIgnoreCase));
            if (activeIdx >= 0)
            {
                (_themePage, _selectedIndex) = GetItemLocation(_themePacks.Count, activeIdx);
            }
            else
            {
                _themePage = 0;
                _selectedIndex = 0;
            }

            _mode = MenuViewMode.ThemeSettings;
        });
    }

    private void HandleThemeSettingsConfirm()
    {
        if (_selectedIndex == BackPetalIndex)
        {
            EnterSettingsMenu("themes");
            return;
        }

        var pack = GetThemePackAtPetalIndex(_selectedIndex);
        if (pack == null)
        {
            return;
        }

        _theme.ApplyTheme(pack.Name);
        _settingsService.Current.ActiveTheme = _theme.ActiveThemeName;
        _settingsService.Save();
        RenderCurrentView();
    }

    private ThemePackInfo? GetThemePackAtPetalIndex(int petalIndex)
    {
        var idx = GetItemIndexForPetal(_themePacks.Count, _themePage, petalIndex);
        return idx >= 0 ? _themePacks[idx] : null;
    }

    private void HandleAutostartSettingsConfirm()
    {
        if (_selectedIndex == BackPetalIndex)
        {
            EnterSettingsMenu("autostart");
            return;
        }

        if (_isUpdatingAutostart)
        {
            return;
        }

        if (_selectedIndex == 0)
        {
            var nextEnabled = !_settingsService.Current.AutostartEnabled;
            var asAdmin = _settingsService.Current.AutostartAsAdmin;
            ApplyAutostartAsync(nextEnabled, asAdmin);
        }
        else if (_selectedIndex == 1)
        {
            var nextAsAdmin = !_settingsService.Current.AutostartAsAdmin;
            var enabled = _settingsService.Current.AutostartEnabled;

            if (enabled)
            {
                ApplyAutostartAsync(enabled, nextAsAdmin);
            }
            else
            {
                _settingsService.Current.AutostartAsAdmin = nextAsAdmin;
                _settingsService.Save();
                UpdateCenterText();
            }
        }
    }

    private void ApplyAutostartAsync(bool nextEnabled, bool nextAsAdmin)
    {
        _isUpdatingAutostart = true;
        UpdateCenterText();

        _ = Task.Run(() => _autostartService.Apply(nextEnabled, nextAsAdmin)).ContinueWith(t =>
        {
            var success = !t.IsFaulted && !t.IsCanceled && t.Result;
            Dispatcher.BeginInvoke(() =>
            {
                _isUpdatingAutostart = false;
                if (success)
                {
                    _settingsService.Current.AutostartEnabled = nextEnabled;
                    _settingsService.Current.AutostartAsAdmin = nextAsAdmin;
                    _settingsService.Save();
                }

                if (IsVisible)
                {
                    UpdateCenterText();
                }
            });
        });
    }

    private void HandlePositionSettingsConfirm()
    {
        if (_selectedIndex == 0)
        {
            StartPinPositionPicker();
        }
        else if (_selectedIndex == 1)
        {
            _settingsService.Current.PositionMode = MenuPositionMode.FollowCursor;
            _settingsService.Save();
            MoveWindowToCursor();
            EnterSettingsMenu("position");
        }
        else if (_selectedIndex == BackPetalIndex)
        {
            EnterSettingsMenu("position");
        }
    }

    private void StartPinPositionPicker()
    {
        _restoreLeft = Left;
        _restoreTop = Top;
        _mode = MenuViewMode.PinPositionPicker;
        _isPlacingPinned = true;
        _selectedIndex = 0;
        UpdatePinnedPreviewPosition();
        _pinFollowTimer.Start();
        RenderCurrentView();
    }

    private void UpdatePinnedPreviewPosition()
    {
        if (!_isPlacingPinned || !IsVisible)
        {
            return;
        }

        var (cursorDip, workArea) = Win32Helper.GetCursorAndWorkAreaInDips();
        var targetLeft = Math.Clamp(cursorDip.X - Center, workArea.Left, workArea.Right - CanvasSize);
        var targetTop = Math.Clamp(cursorDip.Y - Center, workArea.Top, workArea.Bottom - CanvasSize);

        Left = targetLeft;
        Top = targetTop;
        _pendingPinCenterX = targetLeft + Center;
        _pendingPinCenterY = targetTop + Center;
    }

    private void LockPendingPinPosition()
    {
        if (!_isPlacingPinned)
        {
            return;
        }

        UpdatePinnedPreviewPosition();
        StopPinFollowTimer();
        _selectedIndex = 0;
        RenderCurrentView();
        PlayPetalsFanOutOnly();
    }

    private void HandlePinPickerConfirm()
    {
        if (_isPlacingPinned)
        {
            LockPendingPinPosition();
            return;
        }

        if (_selectedIndex == 0)
        {
            _settingsService.Current.PositionMode = MenuPositionMode.Pinned;
            _settingsService.Current.PinnedCenterX = _pendingPinCenterX;
            _settingsService.Current.PinnedCenterY = _pendingPinCenterY;
            _settingsService.Save();
            EnterSettingsMenu("position");
        }
        else
        {
            CancelPinPicker();
        }
    }

    private void CancelPinPicker()
    {
        StopPinFollowTimer();
        TransitionToView(() =>
        {
            Left = _restoreLeft;
            Top = _restoreTop;
            _mode = MenuViewMode.PositionSettings;
            _selectedIndex = 0;
        });
    }

    private void StopPinFollowTimer()
    {
        _isPlacingPinned = false;
        _pinFollowTimer.Stop();
    }


    private void BuildSettingsMenu()
    {
        var slots = _settingsService.Current.SettingsSlots;
        var hasPaging = NeedsPaging(slots.Count);
        var totalPages = GetPageCount(slots.Count);

        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var isPagePetal = hasPaging && index == PageScrollPetalIndex;
            var isBackPetal = index == BackPetalIndex;
            var itemIdx = (!isPagePetal && !isBackPetal)
                ? GetItemIndexForPetal(slots.Count, _settingsPage, index)
                : -1;
            SettingsEntry? entry = null;
            if (itemIdx >= 0 && SettingsCatalog.TryGetValue(slots[itemIdx], out var found))
            {
                entry = found;
            }
            var isEmpty = !isPagePetal && !isBackPetal && entry == null;

            AttachPetalSlotContent(index, isEmpty, (container, center, registerStyle) =>
            {
                if (isPagePetal)
                {
                    AttachPageScrollPetal(container, center, _settingsPage, totalPages, registerStyle);
                }
                else if (isBackPetal)
                {
                    AttachIconSlot(container, center, "back", 22.0, registerStyle);
                }
                else if (entry != null)
                {
                    AttachIconSlot(container, center, entry.IconName, 22.0, registerStyle);
                }
                else
                {
                    var dot = new Ellipse { Width = 5, Height = 5, Fill = _theme.DimBorderBrush, IsHitTestVisible = false };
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

    private void BuildThemeSettings()
    {
        var hasPaging = NeedsPaging(_themePacks.Count);
        var totalPages = GetPageCount(_themePacks.Count);

        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var isPagePetal = hasPaging && index == PageScrollPetalIndex;
            var isBackPetal = index == BackPetalIndex;
            var pack = (!isPagePetal && !isBackPetal) ? GetThemePackAtPetalIndex(index) : null;
            var isEmpty = !isPagePetal && !isBackPetal && pack == null;

            AttachPetalSlotContent(index, isEmpty, (container, center, registerStyle) =>
            {
                if (isPagePetal)
                {
                    AttachPageScrollPetal(container, center, _themePage, totalPages, registerStyle);
                }
                else if (isBackPetal)
                {
                    AttachIconSlot(container, center, "back", 22.0, registerStyle);
                }
                else if (pack != null)
                {
                    var iconHost = new ContentControl
                    {
                        HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                        IsHitTestVisible = false
                    };
                    PlaceCenteredIn(container, iconHost, center, 28, 28);

                    registerStyle((_, fg) =>
                    {
                        if (pack.IsBuiltIn)
                        {
                            // Unreplaceable built-in badge so Default theme is always recognizable.
                            iconHost.Content = IconProvider.CreateDefaultThemeBadge(fg, 22.0);
                        }
                        else if (pack.PackIcon != null)
                        {
                            var img = new System.Windows.Controls.Image
                            {
                                Source = pack.PackIcon,
                                Width = 24,
                                Height = 24,
                                Stretch = Stretch.Uniform
                            };
                            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                            iconHost.Content = img;
                        }
                        else
                        {
                            var initials = pack.Name.Substring(0, Math.Min(2, pack.Name.Length)).ToUpperInvariant();
                            iconHost.Content = new TextBlock
                            {
                                Text = initials,
                                Foreground = fg,
                                FontFamily = _theme.UiFont,
                                FontSize = 13,
                                FontWeight = FontWeights.Bold,
                                TextAlignment = TextAlignment.Center,
                                VerticalAlignment = VerticalAlignment.Center
                            };
                        }
                    });
                }
                else
                {
                    var dot = new Ellipse { Width = 5, Height = 5, Fill = _theme.DimBorderBrush, IsHitTestVisible = false };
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

    private void BuildAnimationSettings()
    {
        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var iconName = index switch
            {
                0 => "appear",
                1 => "popout",
                BackPetalIndex => "back",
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

        // Keep the floating dragged icon & target highlight visible across page flips.
        if (_editorIsDragging && _editorPickedGlobalIndex >= 0 && _editorPickedGlobalIndex < _editorDraftSlots.Count)
        {
            CreateEditorDragGhost(_editorDraftSlots[_editorPickedGlobalIndex], _editorLastMousePos);
            UpdateEditorDropHighlight();
        }
    }

    private void BuildTriggerModeSettings()
    {
        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var iconName = index switch
            {
                0 => "tap1",
                1 => "tap2",
                2 => "hold",
                BackPetalIndex => "back",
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

        // Keep the floating dragged icon & target highlight visible across page flips.
        if (_editorIsDragging && _editorPickedGlobalIndex >= 0 && _editorPickedGlobalIndex < _editorDraftSlots.Count)
        {
            CreateEditorDragGhost(_editorDraftSlots[_editorPickedGlobalIndex], _editorLastMousePos);
            UpdateEditorDropHighlight();
        }
    }

    private void BuildUpdateSettings()
    {
        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var iconName = index switch
            {
                0 => "update",
                1 => "autoupdate",
                BackPetalIndex => "back",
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

        // Keep the floating dragged icon & target highlight visible across page flips.
        if (_editorIsDragging && _editorPickedGlobalIndex >= 0 && _editorPickedGlobalIndex < _editorDraftSlots.Count)
        {
            CreateEditorDragGhost(_editorDraftSlots[_editorPickedGlobalIndex], _editorLastMousePos);
            UpdateEditorDropHighlight();
        }
    }


    private void BuildPositionSettings()
    {
        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var iconName = index switch
            {
                0 => "pin",
                1 => "cursor",
                BackPetalIndex => "back",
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

        // Keep the floating dragged icon & target highlight visible across page flips.
        if (_editorIsDragging && _editorPickedGlobalIndex >= 0 && _editorPickedGlobalIndex < _editorDraftSlots.Count)
        {
            CreateEditorDragGhost(_editorDraftSlots[_editorPickedGlobalIndex], _editorLastMousePos);
            UpdateEditorDropHighlight();
        }
    }

    private void BuildAutostartSettings()
    {
        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var iconName = index switch
            {
                0 => "power",
                1 => "shield",
                BackPetalIndex => "back",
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

        // Keep the floating dragged icon & target highlight visible across page flips.
        if (_editorIsDragging && _editorPickedGlobalIndex >= 0 && _editorPickedGlobalIndex < _editorDraftSlots.Count)
        {
            CreateEditorDragGhost(_editorDraftSlots[_editorPickedGlobalIndex], _editorLastMousePos);
            UpdateEditorDropHighlight();
        }
    }

    private void RenderPinPlacingOverlay()
    {
        var outerR = _theme.Config.PetalOuterRadius;

        var footprint = new Ellipse
        {
            Width = outerR * 2.0,
            Height = outerR * 2.0,
            Fill = _theme.DimSurfaceBrush,
            Stroke = _theme.ActiveSurfaceBrush,
            StrokeThickness = 2.0,
            StrokeDashArray = new DoubleCollection { 5, 4 },
            IsHitTestVisible = false
        };
        Canvas.SetLeft(footprint, Center - outerR);
        Canvas.SetTop(footprint, Center - outerR);
        MenuCanvas.Children.Add(footprint);

        var innerDisc = new Ellipse
        {
            Width = 152,
            Height = 152,
            Fill = _theme.SurfaceBrush,
            Stroke = _theme.BorderBrush,
            StrokeThickness = 2.0,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(innerDisc, Center - 76);
        Canvas.SetTop(innerDisc, Center - 76);
        MenuCanvas.Children.Add(innerDisc);

        var centerGrid = new Grid
        {
            Width = 136,
            Height = 136,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(centerGrid, Center - 68);
        Canvas.SetTop(centerGrid, Center - 68);

        var stack = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Vertical,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = System.Windows.VerticalAlignment.Center
        };

        var pinIcon = _icons.GetIcon("pin", _theme.ActiveSurfaceBrush, 22.0);
        pinIcon.HorizontalAlignment = System.Windows.HorizontalAlignment.Center;
        pinIcon.Margin = new Thickness(0, 0, 0, 6);
        stack.Children.Add(pinIcon);

        stack.Children.Add(new TextBlock
        {
            Text = "Двигай мышкой",
            Foreground = _theme.TextBrush,
            FontFamily = _theme.UiFont,
            FontSize = 13,
            FontWeight = FontWeights.Bold,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap
        });

        stack.Children.Add(new TextBlock
        {
            Text = "Панель следует\nза курсором",
            Foreground = _theme.MutedTextBrush,
            FontFamily = _theme.UiFont,
            FontSize = 10.5,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 3, 0, 6)
        });

        stack.Children.Add(new TextBlock
        {
            Text = "Нажми крутилку",
            Foreground = _theme.ActiveSurfaceBrush,
            FontFamily = _theme.UiFont,
            FontSize = 10.5,
            FontWeight = FontWeights.Bold,
            TextAlignment = TextAlignment.Center
        });

        centerGrid.Children.Add(stack);
        MenuCanvas.Children.Add(centerGrid);
    }

    private void BuildPinConfirmOverlay()
    {
        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var iconName = index switch
            {
                0 => "check",
                1 => "cross",
                _ => null
            };
            var isEmpty = iconName == null;

            AttachPetalSlotContent(index, isEmpty, (container, center, registerStyle) =>
            {
                if (iconName != null)
                {
                    AttachIconSlot(container, center, iconName, index == 0 ? 22.0 : 20.0, registerStyle);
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
}
