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
    public void HandleRotate(int delta)
    {
        if (!IsVisible || _isClosing || _isSwitchingMenu)
        {
            return;
        }

        if (_mode == MenuViewMode.AppVolumeAdjust)
        {
            AdjustActiveAppVolume(delta);
            return;
        }

        if (_mode == MenuViewMode.VolumeStepAdjust)
        {
            _pendingVolumeStep = Math.Clamp(_pendingVolumeStep + delta, 1, 100);
            UpdateCircularDialInPlace(_pendingVolumeStep, $"±{_pendingVolumeStep}%");
            return;
        }

        if (_mode == MenuViewMode.MediaSeekAdjust)
        {
            AdjustMediaSeek(delta);
            return;
        }

        if (_mode == MenuViewMode.LayoutEditor)
        {
            var totalPages = GetEditorPageCount();
            if (totalPages > 1)
            {
                _editorPage = (_editorPage + delta) % totalPages;
                if (_editorPage < 0)
                {
                    _editorPage += totalPages;
                }
                RenderCurrentView();
            }
            return;
        }

        if (_mode == MenuViewMode.PinPositionPicker)
        {
            if (!_isPlacingPinned)
            {
                _selectedIndex = _selectedIndex == 0 ? 1 : 0;
                UpdatePetalSelectionVisuals(animate: true);
            }
            return;
        }

        var prevIndex = _selectedIndex;
        int nextIndex;

        if (_selectedIndex < 0)
        {
            nextIndex = delta >= 0 ? 0 : PetalCount - 1;
        }
        else
        {
            nextIndex = (_selectedIndex + delta) % PetalCount;
            if (nextIndex < 0)
            {
                nextIndex += PetalCount;
            }
        }

        if (nextIndex != BackPetalIndex)
        {
            DisarmBackConfirmation();
        }

        var pageFlipped = false;
        if (_mode == MenuViewMode.MixerApps)
        {
            pageFlipped = TryHandleSmartPaging(_audioApps.Count, ref _currentPage, prevIndex, nextIndex, delta);
        }
        else if (_mode == MenuViewMode.SettingsMenu)
        {
            pageFlipped = TryHandleSmartPaging(_settingsService.Current.SettingsSlots.Count, ref _settingsPage, prevIndex, nextIndex, delta);
        }
        else if (_mode == MenuViewMode.ThemeSettings)
        {
            pageFlipped = TryHandleSmartPaging(_themePacks.Count, ref _themePage, prevIndex, nextIndex, delta);
        }
        else if (_mode == MenuViewMode.AppsLauncher)
        {
            var info = GetAppsLauncherLayoutInfo();
            pageFlipped = TryHandleSmartPagingCore(info.HasPaging, info.TotalPages, ref _appsLauncherPage, prevIndex, nextIndex, delta);
        }
        else if (_mode == MenuViewMode.AppsConfigMenu)
        {
            var totalConfigItems = 1 + _settingsService.Current.LauncherApps.Count;
            pageFlipped = TryHandleSmartPaging(totalConfigItems, ref _appsConfigPage, prevIndex, nextIndex, delta);
        }
        else if (_mode == MenuViewMode.FoldersLauncher)
        {
            pageFlipped = TryHandleSmartPaging(_settingsService.Current.QuickFolderSlots.Count, ref _foldersLauncherPage, prevIndex, nextIndex, delta);
        }
        else if (_mode == MenuViewMode.FoldersConfigMenu)
        {
            var totalFolderItems = 1 + _settingsService.Current.QuickFolders.Count;
            pageFlipped = TryHandleSmartPaging(totalFolderItems, ref _foldersConfigPage, prevIndex, nextIndex, delta);
        }
        else if (_mode == MenuViewMode.LinksLauncher)
        {
            pageFlipped = TryHandleSmartPaging(_settingsService.Current.QuickLinkSlots.Count, ref _linksLauncherPage, prevIndex, nextIndex, delta);
        }
        else if (_mode == MenuViewMode.LinksConfigMenu)
        {
            var totalLinkItems = 1 + _settingsService.Current.QuickLinks.Count;
            pageFlipped = TryHandleSmartPaging(totalLinkItems, ref _linksConfigPage, prevIndex, nextIndex, delta);
        }

        _selectedIndex = nextIndex;

        if (pageFlipped)
        {
            RenderCurrentView(animateSelection: true);
        }
        else
        {
            UpdatePetalSelectionVisuals(animate: true);
        }
    }

    public void HandleConfirmPress()
    {
        if (!IsVisible || _isClosing || _isSwitchingMenu)
        {
            return;
        }

        switch (_mode)
        {
            case MenuViewMode.MainMenu:
                if (_selectedIndex < 0)
                {
                    CloseMenu();
                    break;
                }

                switch (GetMainMenuSlotAction(_selectedIndex))
                {
                    case "mixer":
                        EnterMixerAppsMode();
                        break;

                    case "apps":
                        EnterAppsLauncherMode();
                        break;

                    case "folder":
                        EnterFoldersLauncherMode();
                        break;

                    case "links":
                        EnterLinksLauncherMode();
                        break;

                    case "media":
                        EnterMediaPlayerMode();
                        break;

                    case "settings":
                        EnterSettingsMenu();
                        break;

                    case "exit":
                        CloseMenu();
                        break;
                }
                break;

            case MenuViewMode.MixerApps:
                HandleMixerConfirmPress();
                break;

            case MenuViewMode.AppVolumeAdjust:
                ReturnToMixerAppsFromDial();
                break;

            case MenuViewMode.SettingsMenu:
                HandleSettingsMenuConfirm();
                break;

            case MenuViewMode.PositionSettings:
                HandlePositionSettingsConfirm();
                break;

            case MenuViewMode.PinPositionPicker:
                HandlePinPickerConfirm();
                break;

            case MenuViewMode.AutostartSettings:
                HandleAutostartSettingsConfirm();
                break;

            case MenuViewMode.VolumeStepAdjust:
                _settingsService.Current.VolumeStepPercent = Math.Clamp(_pendingVolumeStep, 1, 100);
                _settingsService.Save();
                EnterSettingsMenu("step");
                break;

            case MenuViewMode.ThemeSettings:
                HandleThemeSettingsConfirm();
                break;

            case MenuViewMode.AnimationSettings:
                HandleAnimationSettingsConfirm();
                break;

            case MenuViewMode.TriggerModeSettings:
                HandleTriggerModeSettingsConfirm();
                break;

            case MenuViewMode.UpdateSettings:
                HandleUpdateSettingsConfirm();
                break;

            case MenuViewMode.LayoutMenuPicker:
                HandleLayoutMenuPickerConfirm();
                break;

            case MenuViewMode.LayoutEditor:
                SaveAndExitLayoutEditor();
                break;

            case MenuViewMode.AppsLauncher:
                HandleAppsLauncherConfirm();
                break;

            case MenuViewMode.AppsConfigMenu:
                HandleAppsConfigConfirm();
                break;

            case MenuViewMode.AppEntrySettings:
                HandleAppEntrySettingsConfirm();
                break;

            case MenuViewMode.FoldersLauncher:
                HandleFoldersLauncherConfirm();
                break;

            case MenuViewMode.FoldersConfigMenu:
                HandleFoldersConfigConfirm();
                break;

            case MenuViewMode.FolderEntrySettings:
                HandleFolderEntrySettingsConfirm();
                break;

            case MenuViewMode.LinksLauncher:
                HandleLinksLauncherConfirm();
                break;

            case MenuViewMode.LinksConfigMenu:
                HandleLinksConfigConfirm();
                break;

            case MenuViewMode.LinkEntrySettings:
                HandleLinkEntrySettingsConfirm();
                break;

            case MenuViewMode.MediaPlayer:
                HandleMediaPlayerConfirm();
                break;

            case MenuViewMode.MediaSeekAdjust:
                EnterMediaPlayerMode(focusPetalIndex: 3);
                break;
        }
    }

    public void HandleEscape()
    {
        if (!IsVisible)
        {
            return;
        }

        switch (_mode)
        {
            case MenuViewMode.AppVolumeAdjust:
                ReturnToMixerAppsFromDial();
                break;

            case MenuViewMode.PinPositionPicker:
                CancelPinPicker();
                break;

            case MenuViewMode.PositionSettings:
                EnterSettingsMenu("position");
                break;

            case MenuViewMode.AutostartSettings:
                EnterSettingsMenu("autostart");
                break;

            case MenuViewMode.VolumeStepAdjust:
                EnterSettingsMenu("step");
                break;

            case MenuViewMode.ThemeSettings:
                EnterSettingsMenu("themes");
                break;

            case MenuViewMode.AnimationSettings:
                EnterSettingsMenu("animations");
                break;

            case MenuViewMode.TriggerModeSettings:
                EnterSettingsMenu("trigger");
                break;

            case MenuViewMode.UpdateSettings:
                EnterSettingsMenu("update");
                break;

            case MenuViewMode.LayoutMenuPicker:
                EnterSettingsMenu("layout");
                break;

            case MenuViewMode.LayoutEditor:
                CancelLayoutEditor();
                break;

            case MenuViewMode.AppsConfigMenu:
                EnterSettingsMenu("apps_config");
                break;

            case MenuViewMode.AppEntrySettings:
                EnterAppsConfigMenu(_editingAppId);
                break;

            case MenuViewMode.AppsLauncher:
                TransitionToView(() =>
                {
                    _mode = MenuViewMode.MainMenu;
                    _selectedIndex = FindMainMenuSlotIndex("apps");
                });
                break;

            case MenuViewMode.FoldersConfigMenu:
                EnterSettingsMenu("folder_config");
                break;

            case MenuViewMode.FolderEntrySettings:
                EnterFoldersConfigMenu(_editingFolderId);
                break;

            case MenuViewMode.FoldersLauncher:
                TransitionToView(() =>
                {
                    _mode = MenuViewMode.MainMenu;
                    _selectedIndex = FindMainMenuSlotIndex("folder");
                });
                break;

            case MenuViewMode.LinksConfigMenu:
                EnterSettingsMenu("links_config");
                break;

            case MenuViewMode.LinkEntrySettings:
                EnterLinksConfigMenu(_editingLinkId);
                break;

            case MenuViewMode.LinksLauncher:
                TransitionToView(() =>
                {
                    _mode = MenuViewMode.MainMenu;
                    _selectedIndex = FindMainMenuSlotIndex("links");
                });
                break;

            case MenuViewMode.MediaPlayer:
                StopMediaTickTimer();
                TransitionToView(() =>
                {
                    _mode = MenuViewMode.MainMenu;
                    _selectedIndex = FindMainMenuSlotIndex("media");
                });
                break;

            case MenuViewMode.MediaSeekAdjust:
                EnterMediaPlayerMode(focusPetalIndex: 3);
                break;

            case MenuViewMode.SettingsMenu:
                TransitionToView(() =>
                {
                    _mode = MenuViewMode.MainMenu;
                    _selectedIndex = FindMainMenuSlotIndex("settings");
                });
                break;

            default:
                CloseMenu();
                break;
        }
    }


    private static bool NeedsPaging(int totalItems) => totalItems > SinglePageSlotIndices.Length;

    private static int[] GetSlotLayout(int totalItems) =>
        NeedsPaging(totalItems) ? MultiPageSlotIndices : SinglePageSlotIndices;

    private static int GetPageCount(int totalItems) =>
        NeedsPaging(totalItems)
            ? Math.Max(1, (int)Math.Ceiling(totalItems / (double)MultiPageSlotIndices.Length))
            : 1;

    private static (int Page, int PetalIndex) GetItemLocation(int totalItems, int itemIndex)
    {
        var layout = GetSlotLayout(totalItems);
        var page = itemIndex / layout.Length;
        var slot = itemIndex % layout.Length;
        return (page, layout[slot]);
    }

    private static int GetItemIndexForPetal(int totalItems, int currentPage, int petalIndex)
    {
        var layout = GetSlotLayout(totalItems);
        var slotPos = Array.IndexOf(layout, petalIndex);
        if (slotPos < 0)
        {
            return -1;
        }

        var idx = (currentPage * layout.Length) + slotPos;
        return idx >= 0 && idx < totalItems ? idx : -1;
    }

    private bool TryHandleSmartPaging(int totalItems, ref int currentPage, int prevIndex, int nextIndex, int delta)
    {
        return TryHandleSmartPagingCore(NeedsPaging(totalItems), GetPageCount(totalItems), ref currentPage, prevIndex, nextIndex, delta);
    }

    private bool TryHandleSmartPagingCore(bool hasPaging, int totalPages, ref int currentPage, int prevIndex, int nextIndex, int delta)
    {
        if (!hasPaging)
        {
            _pageDirection = PageScrollDirection.None;
            return false;
        }

        if (nextIndex == PageScrollPetalIndex && totalPages > 1)
        {
            // Clockwise (right -> bottom): strictly forward, no wrap past last page
            if (prevIndex == 3 || delta > 0)
            {
                if (currentPage < totalPages - 1)
                {
                    _pageDirection = PageScrollDirection.Forward;
                    currentPage++;
                    return true;
                }

                _pageDirection = PageScrollDirection.None;
                return false;
            }

            // Counter-clockwise (left -> bottom): strictly backward, no wrap before first page
            if (prevIndex == 5 || delta < 0)
            {
                if (currentPage > 0)
                {
                    _pageDirection = PageScrollDirection.Backward;
                    currentPage--;
                    return true;
                }

                _pageDirection = PageScrollDirection.None;
                return false;
            }
        }

        _pageDirection = PageScrollDirection.None;
        return false;
    }

    private string FormatPageCenterLabel()
    {
        return _pageDirection switch
        {
            PageScrollDirection.Forward => "Вперёд →",
            PageScrollDirection.Backward => "← Назад",
            _ => "Страница"
        };
    }

    private string FormatPageArrowGlyph(bool isSelected, int currentPage, int totalPages)
    {
        if (totalPages <= 1)
        {
            return "—";
        }

        if (isSelected && _pageDirection == PageScrollDirection.Forward)
        {
            return "»";
        }

        if (isSelected && _pageDirection == PageScrollDirection.Backward)
        {
            return "«";
        }

        if (currentPage <= 0)
        {
            return "»";
        }

        if (currentPage >= totalPages - 1)
        {
            return "«";
        }

        return "« »";
    }


    private void MoveWindowToCursor()
    {
        var (cursorDip, workArea) = Win32Helper.GetCursorAndWorkAreaInDips();
        var targetLeft = Math.Clamp(cursorDip.X - Center, workArea.Left, workArea.Right - CanvasSize);
        var targetTop = Math.Clamp(cursorDip.Y - Center, workArea.Top, workArea.Bottom - CanvasSize);
        Left = targetLeft;
        Top = targetTop;
    }

    private string GetMainMenuSlotAction(int index)
    {
        var slots = _settingsService.Current.MainMenuSlots;
        if (slots == null || index < 0 || index >= slots.Length)
        {
            return string.Empty;
        }
        return slots[index] ?? string.Empty;
    }

    private int FindMainMenuSlotIndex(string actionId)
    {
        var slots = _settingsService.Current.MainMenuSlots;
        if (slots == null)
        {
            return 0;
        }

        for (var i = 0; i < slots.Length; i++)
        {
            if (string.Equals(slots[i], actionId, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }
        return 0;
    }

    private (int Page, int PetalIndex) FindSettingsLocation(string? settingId)
    {
        var slots = _settingsService.Current.SettingsSlots;
        if (!string.IsNullOrEmpty(settingId))
        {
            var idx = slots.FindIndex(s => string.Equals(s, settingId, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
            {
                return GetItemLocation(slots.Count, idx);
            }
        }

        var firstNonEmpty = slots.FindIndex(s => !string.IsNullOrEmpty(s));
        return GetItemLocation(slots.Count, firstNonEmpty >= 0 ? firstNonEmpty : 0);
    }


    private void SyncMouseInteractiveState()
    {
        var shouldBeInteractive =
            _mode == MenuViewMode.LayoutEditor ||
            (IsMouseWheelNavigationActive && !(_mode == MenuViewMode.PinPositionPicker && _isPlacingPinned));
        SetMouseInteractive(shouldBeInteractive);
    }

    private void SetMouseInteractive(bool enabled)
    {
        if (!enabled && MenuCanvas.IsMouseCaptured)
        {
            MenuCanvas.ReleaseMouseCapture();
        }

        if (_lastMouseInteractive == enabled)
        {
            return;
        }

        _lastMouseInteractive = enabled;
        MenuCanvas.Background = enabled
            ? HitTestCaptureBrush
            : System.Windows.Media.Brushes.Transparent;
        Win32Helper.SetOverlayClickThrough(this, clickThrough: !enabled);
    }


    private void MenuCanvas_EditorMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_isClosing || _isSwitchingMenu)
        {
            return;
        }

        if (_mode != MenuViewMode.LayoutEditor)
        {
            if (!IsMouseWheelNavigationActive)
            {
                return;
            }

            if (_mode is MenuViewMode.AppVolumeAdjust or MenuViewMode.VolumeStepAdjust or MenuViewMode.MediaSeekAdjust)
            {
                HandleConfirmPress();
                return;
            }

            var wheelPos = e.GetPosition(MenuCanvas);
            var wheelPetal = HitTestEditorPetal(wheelPos);
            if (wheelPetal < 0)
            {
                return;
            }

            if (_mode == MenuViewMode.PinPositionPicker && !_isPlacingPinned && wheelPetal != 0 && wheelPetal != 1)
            {
                return;
            }

            if (wheelPetal == PageScrollPetalIndex && TryClickPageScrollPetal())
            {
                return;
            }

            _selectedIndex = wheelPetal;
            HandleConfirmPress();
            return;
        }

        var pos = e.GetPosition(MenuCanvas);
        var petal = HitTestEditorPetal(pos);
        var globalIdx = MapEditorPetalToGlobalSlot(petal);
        if (globalIdx < 0)
        {
            return;
        }

        // If an item was already picked up by click (e.g. from another page), drop/swap it here!
        if (_editorPickedGlobalIndex >= 0 && !_editorIsDragging)
        {
            if (_editorPickedGlobalIndex != globalIdx)
            {
                SwapEditorSlots(_editorPickedGlobalIndex, globalIdx);
            }
            _editorPickedGlobalIndex = -1;
            RenderCurrentView();
            return;
        }

        // Only start dragging / picking up if the clicked slot actually has an item.
        if (string.IsNullOrEmpty(_editorDraftSlots[globalIdx]))
        {
            return;
        }

        _editorPickedGlobalIndex = globalIdx;
        _editorDragStart = pos;
        _editorLastMousePos = pos;
        _editorIsDragging = false;
        _editorDragHoverPetal = petal;
        MenuCanvas.CaptureMouse();
        RenderCurrentView();
    }

    private void MenuCanvas_EditorMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (_mode != MenuViewMode.LayoutEditor)
        {
            if (!IsMouseWheelNavigationActive || _isClosing || _isSwitchingMenu)
            {
                return;
            }

            if (_mode is MenuViewMode.AppVolumeAdjust or MenuViewMode.VolumeStepAdjust or MenuViewMode.MediaSeekAdjust ||
                (_mode == MenuViewMode.PinPositionPicker && _isPlacingPinned))
            {
                return;
            }

            var wheelPos = e.GetPosition(MenuCanvas);
            var hoveredPetal = HitTestEditorPetal(wheelPos);
            if (hoveredPetal < 0 || hoveredPetal == _selectedIndex)
            {
                return;
            }

            if (_mode == MenuViewMode.PinPositionPicker && !_isPlacingPinned && hoveredPetal != 0 && hoveredPetal != 1)
            {
                return;
            }

            if (hoveredPetal != BackPetalIndex)
            {
                DisarmBackConfirmation();
            }

            _selectedIndex = hoveredPetal;
            UpdatePetalSelectionVisuals(animate: true);
            return;
        }

        if (_editorPickedGlobalIndex < 0 || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var pos = e.GetPosition(MenuCanvas);
        _editorLastMousePos = pos;
        if (!_editorIsDragging &&
            (Math.Abs(pos.X - _editorDragStart.X) > 4 || Math.Abs(pos.Y - _editorDragStart.Y) > 4))
        {
            _editorIsDragging = true;
            CreateEditorDragGhost(_editorDraftSlots[_editorPickedGlobalIndex], pos);
        }

        if (_editorIsDragging)
        {
            UpdateEditorDragGhost(pos);
            var hovered = HitTestEditorPetal(pos);
            var validTarget = MapEditorPetalToGlobalSlot(hovered) >= 0 ? hovered : -1;
            if (validTarget != _editorDragHoverPetal)
            {
                _editorDragHoverPetal = validTarget;
                UpdateEditorDropHighlight();
            }
        }
    }

    private void MenuCanvas_EditorMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_mode != MenuViewMode.LayoutEditor)
        {
            return;
        }

        if (MenuCanvas.IsMouseCaptured)
        {
            MenuCanvas.ReleaseMouseCapture();
        }

        if (_editorIsDragging && _editorPickedGlobalIndex >= 0)
        {
            var pos = e.GetPosition(MenuCanvas);
            var targetPetal = HitTestEditorPetal(pos);
            var targetGlobal = MapEditorPetalToGlobalSlot(targetPetal);
            if (targetGlobal >= 0 && targetGlobal != _editorPickedGlobalIndex)
            {
                SwapEditorSlots(_editorPickedGlobalIndex, targetGlobal);
            }

            _editorIsDragging = false;
            _editorPickedGlobalIndex = -1;
            _editorDragHoverPetal = -1;
            RemoveEditorDragGhost();
            RenderCurrentView();
        }
    }

    private void MenuCanvas_WheelMouseRightDown(object sender, MouseButtonEventArgs e)
    {
        if (!IsMouseWheelNavigationActive || _isClosing || _isSwitchingMenu || _mode == MenuViewMode.LayoutEditor)
        {
            return;
        }

        HandleEscape();
    }

    private void MenuCanvas_WheelMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!IsMouseWheelNavigationActive || _isClosing || _isSwitchingMenu || e.Delta == 0)
        {
            return;
        }

        if (_mode is MenuViewMode.AppVolumeAdjust or MenuViewMode.VolumeStepAdjust or MenuViewMode.MediaSeekAdjust)
        {
            HandleRotate(e.Delta > 0 ? 1 : -1);
            return;
        }

        if (_mode == MenuViewMode.LayoutEditor)
        {
            HandleRotate(e.Delta < 0 ? 1 : -1);
            return;
        }

        if (TryStepPageByWheel(e.Delta < 0 ? 1 : -1))
        {
            return;
        }

        HandleRotate(e.Delta < 0 ? 1 : -1);
    }

    private bool TryClickPageScrollPetal()
    {
        return _mode switch
        {
            MenuViewMode.MixerApps => StepPageForClick(_audioApps.Count, ref _currentPage),
            MenuViewMode.SettingsMenu => StepPageForClick(_settingsService.Current.SettingsSlots.Count, ref _settingsPage),
            MenuViewMode.ThemeSettings => StepPageForClick(_themePacks.Count, ref _themePage),
            MenuViewMode.AppsLauncher => StepAppsLauncherPageForClick(),
            MenuViewMode.AppsConfigMenu => StepPageForClick(1 + _settingsService.Current.LauncherApps.Count, ref _appsConfigPage),
            MenuViewMode.FoldersLauncher => StepPageForClick(_settingsService.Current.QuickFolderSlots.Count, ref _foldersLauncherPage),
            MenuViewMode.FoldersConfigMenu => StepPageForClick(1 + _settingsService.Current.QuickFolders.Count, ref _foldersConfigPage),
            MenuViewMode.LinksLauncher => StepPageForClick(_settingsService.Current.QuickLinkSlots.Count, ref _linksLauncherPage),
            MenuViewMode.LinksConfigMenu => StepPageForClick(1 + _settingsService.Current.QuickLinks.Count, ref _linksConfigPage),
            _ => false
        };
    }

    private bool StepPageForClick(int totalItems, ref int currentPage)
    {
        return StepPageForClickCore(NeedsPaging(totalItems), GetPageCount(totalItems), ref currentPage);
    }

    private bool StepAppsLauncherPageForClick()
    {
        var info = GetAppsLauncherLayoutInfo();
        return StepPageForClickCore(info.HasPaging, info.TotalPages, ref _appsLauncherPage);
    }

    private bool StepPageForClickCore(bool hasPaging, int totalPages, ref int currentPage)
    {
        if (!hasPaging || totalPages <= 1)
        {
            return false;
        }

        // Advance forward until last page, then step backward when clicking the « indicator.
        if (currentPage < totalPages - 1)
        {
            currentPage++;
            _pageDirection = PageScrollDirection.Forward;
        }
        else
        {
            currentPage--;
            _pageDirection = PageScrollDirection.Backward;
        }

        _selectedIndex = PageScrollPetalIndex;
        RenderCurrentView(animateSelection: false);
        return true;
    }

    private bool TryStepPageByWheel(int step)
    {
        return _mode switch
        {
            MenuViewMode.MixerApps => StepPageClamped(_audioApps.Count, ref _currentPage, step),
            MenuViewMode.SettingsMenu => StepPageClamped(_settingsService.Current.SettingsSlots.Count, ref _settingsPage, step),
            MenuViewMode.ThemeSettings => StepPageClamped(_themePacks.Count, ref _themePage, step),
            MenuViewMode.AppsLauncher => StepAppsLauncherPageClamped(step),
            MenuViewMode.AppsConfigMenu => StepPageClamped(1 + _settingsService.Current.LauncherApps.Count, ref _appsConfigPage, step),
            MenuViewMode.FoldersLauncher => StepPageClamped(_settingsService.Current.QuickFolderSlots.Count, ref _foldersLauncherPage, step),
            MenuViewMode.FoldersConfigMenu => StepPageClamped(1 + _settingsService.Current.QuickFolders.Count, ref _foldersConfigPage, step),
            MenuViewMode.LinksLauncher => StepPageClamped(_settingsService.Current.QuickLinkSlots.Count, ref _linksLauncherPage, step),
            MenuViewMode.LinksConfigMenu => StepPageClamped(1 + _settingsService.Current.QuickLinks.Count, ref _linksConfigPage, step),
            _ => false
        };
    }

    private bool StepPageClamped(int totalItems, ref int currentPage, int step)
    {
        return StepPageClampedCore(NeedsPaging(totalItems), GetPageCount(totalItems), ref currentPage, step);
    }

    private bool StepAppsLauncherPageClamped(int step)
    {
        var info = GetAppsLauncherLayoutInfo();
        return StepPageClampedCore(info.HasPaging, info.TotalPages, ref _appsLauncherPage, step);
    }

    private bool StepPageClampedCore(bool hasPaging, int totalPages, ref int currentPage, int step)
    {
        if (!hasPaging || totalPages <= 1)
        {
            return false;
        }

        var next = Math.Clamp(currentPage + step, 0, totalPages - 1);
        if (next != currentPage)
        {
            currentPage = next;
            _pageDirection = step > 0 ? PageScrollDirection.Forward : PageScrollDirection.Backward;
            RenderCurrentView(animateSelection: false);
        }
        return true;
    }
}
