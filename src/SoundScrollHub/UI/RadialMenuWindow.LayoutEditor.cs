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
    private void HandleLayoutMenuPickerConfirm()
    {
        if (_selectedIndex == BackPetalIndex)
        {
            EnterSettingsMenu("layout");
            return;
        }

        if (_selectedIndex == 0)
        {
            EnterLayoutEditor(EditableMenuTarget.MainMenu);
        }
        else if (_selectedIndex == 1)
        {
            EnterLayoutEditor(EditableMenuTarget.SettingsMenu);
        }
        else if (_selectedIndex == 2 && _settingsService.Current.LauncherApps.Count > 0)
        {
            EnterLayoutEditor(EditableMenuTarget.AppsLauncher);
        }
        else if (_selectedIndex == 3 && _settingsService.Current.QuickFolders.Count > 0)
        {
            EnterLayoutEditor(EditableMenuTarget.FoldersLauncher);
        }
        else if (_selectedIndex == 4 && _settingsService.Current.QuickLinks.Count > 0)
        {
            EnterLayoutEditor(EditableMenuTarget.LinksLauncher);
        }
    }

    private void EnterLayoutEditor(EditableMenuTarget target)
    {
        TransitionToView(() =>
        {
            _editorTarget = target;
            _editorDraftSlots = target switch
            {
                EditableMenuTarget.MainMenu => new List<string>(_settingsService.Current.MainMenuSlots),
                EditableMenuTarget.SettingsMenu => new List<string>(_settingsService.Current.SettingsSlots),
                EditableMenuTarget.AppsLauncher => new List<string>(_settingsService.Current.LauncherAppSlots),
                EditableMenuTarget.FoldersLauncher => new List<string>(_settingsService.Current.QuickFolderSlots),
                EditableMenuTarget.LinksLauncher => new List<string>(_settingsService.Current.QuickLinkSlots),
                _ => new List<string>()
            };
            _editorPage = 0;
            _editorPickedGlobalIndex = -1;
            _editorIsDragging = false;
            _editorDragHoverPetal = -1;
            _selectedIndex = -1;
            _mode = MenuViewMode.LayoutEditor;
            SetMouseInteractive(true);
        });
    }

    private void SaveAndExitLayoutEditor()
    {
        if (_editorTarget == EditableMenuTarget.MainMenu)
        {
            _settingsService.Current.MainMenuSlots = _editorDraftSlots.Take(8).ToArray();
        }
        else if (_editorTarget == EditableMenuTarget.SettingsMenu)
        {
            _settingsService.Current.SettingsSlots = new List<string>(_editorDraftSlots);
        }
        else if (_editorTarget == EditableMenuTarget.AppsLauncher)
        {
            _settingsService.Current.LauncherAppSlots = new List<string>(_editorDraftSlots);
        }
        else if (_editorTarget == EditableMenuTarget.FoldersLauncher)
        {
            _settingsService.Current.QuickFolderSlots = new List<string>(_editorDraftSlots);
        }
        else if (_editorTarget == EditableMenuTarget.LinksLauncher)
        {
            _settingsService.Current.QuickLinkSlots = new List<string>(_editorDraftSlots);
        }

        _settingsService.Save();
        ExitLayoutEditorToPicker();
    }

    private void CancelLayoutEditor()
    {
        ExitLayoutEditorToPicker();
    }

    private void ExitLayoutEditorToPicker()
    {
        SetMouseInteractive(false);
        _editorPickedGlobalIndex = -1;
        _editorIsDragging = false;
        _editorDragHoverPetal = -1;

        var focusIdx = _editorTarget switch
        {
            EditableMenuTarget.MainMenu => 0,
            EditableMenuTarget.SettingsMenu => 1,
            EditableMenuTarget.AppsLauncher => 2,
            EditableMenuTarget.FoldersLauncher => 3,
            EditableMenuTarget.LinksLauncher => 4,
            _ => 0
        };
        TransitionToView(() =>
        {
            _mode = MenuViewMode.LayoutMenuPicker;
            _selectedIndex = focusIdx;
            SyncMouseInteractiveState();
        });
    }


    private int GetEditorPageCount()
    {
        if (_editorTarget == EditableMenuTarget.MainMenu)
        {
            return 1;
        }

        return GetPageCount(_editorDraftSlots.Count);
    }

    private int MapEditorPetalToGlobalSlot(int petalIndex)
    {
        if (petalIndex < 0 || petalIndex >= PetalCount)
        {
            return -1;
        }

        if (_editorTarget == EditableMenuTarget.MainMenu)
        {
            return petalIndex;
        }

        if (petalIndex == BackPetalIndex || (NeedsPaging(_editorDraftSlots.Count) && petalIndex == PageScrollPetalIndex))
        {
            return -1;
        }

        return GetItemIndexForPetal(_editorDraftSlots.Count, _editorPage, petalIndex);
    }

    private int HitTestEditorPetal(System.Windows.Point pos)
    {
        var dx = pos.X - Center;
        var dy = pos.Y - Center;
        var dist = Math.Sqrt((dx * dx) + (dy * dy));
        var cfg = _theme.Config;
        if (dist < cfg.CenterCircleRadius * 0.75 || dist > cfg.PetalOuterRadius + 24.0)
        {
            return -1;
        }

        var angle = Math.Atan2(dy, dx) * 180.0 / Math.PI;
        var shifted = ((angle + 90.0 + 22.5) % 360.0 + 360.0) % 360.0;
        return (int)(shifted / 45.0) % 8;
    }


    private void SwapEditorSlots(int idxA, int idxB)
    {
        if (idxA < 0 || idxA >= _editorDraftSlots.Count || idxB < 0 || idxB >= _editorDraftSlots.Count)
        {
            return;
        }

        (_editorDraftSlots[idxA], _editorDraftSlots[idxB]) = (_editorDraftSlots[idxB], _editorDraftSlots[idxA]);
    }

    private void CreateEditorDragGhost(string itemId, System.Windows.Point pos)
    {
        RemoveEditorDragGhost();

        FrameworkElement ghostVisual;
        if (_editorTarget == EditableMenuTarget.AppsLauncher)
        {
            var app = FindLauncherAppById(itemId);
            ghostVisual = CreateLauncherAppVisual(app, _theme.ActiveTextBrush, 20.0);
        }
        else if (_editorTarget == EditableMenuTarget.FoldersLauncher)
        {
            ghostVisual = _icons.GetIcon("folder", _theme.ActiveTextBrush, 18.0);
        }
        else if (_editorTarget == EditableMenuTarget.LinksLauncher)
        {
            var link = FindQuickLinkById(itemId);
            ghostVisual = CreateQuickLinkVisual(link, _theme.ActiveTextBrush, 20.0);
        }
        else
        {
            var iconName = ResolveEditorItemIconName(itemId);
            ghostVisual = _icons.GetIcon(iconName, _theme.ActiveTextBrush, 18.0);
        }

        var ghost = new Border
        {
            Width = 34,
            Height = 34,
            CornerRadius = new CornerRadius(17),
            Background = _theme.ActiveSurfaceBrush,
            BorderBrush = _theme.ActiveBorderBrush,
            BorderThickness = new Thickness(2),
            IsHitTestVisible = false,
            Child = ghostVisual
        };
        System.Windows.Controls.Panel.SetZIndex(ghost, 20);
        Canvas.SetLeft(ghost, pos.X - 17);
        Canvas.SetTop(ghost, pos.Y - 17);
        MenuCanvas.Children.Add(ghost);
        _editorDragGhost = ghost;
    }

    private void UpdateEditorDragGhost(System.Windows.Point pos)
    {
        if (_editorDragGhost == null)
        {
            return;
        }

        Canvas.SetLeft(_editorDragGhost, pos.X - 17);
        Canvas.SetTop(_editorDragGhost, pos.Y - 17);
    }

    private void RemoveEditorDragGhost()
    {
        if (_editorDragGhost != null)
        {
            MenuCanvas.Children.Remove(_editorDragGhost);
            _editorDragGhost = null;
        }
    }

    private void UpdateEditorDropHighlight()
    {
        if (_editorDropHighlightPath == null)
        {
            return;
        }

        if (_editorDragHoverPetal < 0)
        {
            _editorDropHighlightPath.Visibility = Visibility.Collapsed;
            return;
        }

        var cfg = _theme.Config;
        var sectorAngle = 360.0 / PetalCount;
        var sweepAngle = sectorAngle - cfg.PetalGapDegrees;
        var midAngle = -90.0 + (_editorDragHoverPetal * sectorAngle);
        var startAngle = midAngle - (sweepAngle / 2.0);
        var endAngle = midAngle + (sweepAngle / 2.0);

        _editorDropHighlightPath.Data = RadialGeometry.CreateAnnularSector(
            Center,
            cfg.PetalInnerRadius,
            cfg.PetalOuterRadius,
            startAngle,
            endAngle,
            cfg.PetalCornerRadius);
        _editorDropHighlightPath.Visibility = Visibility.Visible;
    }

    private static string ResolveEditorItemIconName(string itemId)
    {
        if (SettingsCatalog.TryGetValue(itemId, out var entry))
        {
            return entry.IconName;
        }

        return itemId;
    }


    private void BuildLayoutMenuPicker()
    {
        var hasApps = _settingsService.Current.LauncherApps.Count > 0;
        var hasFolders = _settingsService.Current.QuickFolders.Count > 0;
        var hasLinks = _settingsService.Current.QuickLinks.Count > 0;

        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var iconName = index switch
            {
                0 => "home",
                1 => "settings",
                2 when hasApps => "apps",
                3 when hasFolders => "folder",
                4 when hasLinks => "links",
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
    }

    private void BuildLayoutEditor()
    {
        var isSubmenu = _editorTarget != EditableMenuTarget.MainMenu;
        var hasPaging = isSubmenu && NeedsPaging(_editorDraftSlots.Count);
        var totalPages = GetEditorPageCount();

        // Highlight currently picked-up petal if it lives on the visible page.
        _selectedIndex = -1;

        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var isLockedPagePetal = hasPaging && index == PageScrollPetalIndex;
            var isLockedBackPetal = isSubmenu && index == BackPetalIndex;
            var globalIdx = MapEditorPetalToGlobalSlot(index);
            var itemId = globalIdx >= 0 ? _editorDraftSlots[globalIdx] : string.Empty;

            if (globalIdx >= 0 && globalIdx == _editorPickedGlobalIndex)
            {
                _selectedIndex = index;
            }

            var isEmpty = !isLockedPagePetal && !isLockedBackPetal && string.IsNullOrEmpty(itemId);

            AttachPetalSlotContent(index, isEmpty || isLockedBackPetal || isLockedPagePetal, (container, center, registerStyle) =>
            {
                if (isLockedPagePetal)
                {
                    var pageText = CreateCenteredText($"{_editorPage + 1}/{totalPages}", _theme.MutedTextBrush, 11, FontWeights.Bold, 36);
                    PlaceCenteredIn(container, pageText, center, 36, 18);
                }
                else if (isLockedBackPetal)
                {
                    AttachIconSlot(container, center, "back", 18.0, registerStyle);
                }
                else if (!string.IsNullOrEmpty(itemId))
                {
                    if (_editorTarget == EditableMenuTarget.AppsLauncher)
                    {
                        var app = FindLauncherAppById(itemId);
                        var host = new ContentControl { IsHitTestVisible = false };
                        PlaceCenteredIn(container, host, center, 26.0, 26.0);
                        registerStyle((_, fg) => host.Content = CreateLauncherAppVisual(app, fg, 24.0));
                    }
                    else if (_editorTarget == EditableMenuTarget.FoldersLauncher)
                    {
                        var folder = FindQuickFolderById(itemId);
                        AttachFolderPetalVisual(container, center, folder?.Name ?? "Папка", registerStyle);
                    }
                    else if (_editorTarget == EditableMenuTarget.LinksLauncher)
                    {
                        var link = FindQuickLinkById(itemId);
                        var linkIcon = WebLinkService.GetLinkIcon(link);
                        if (linkIcon != null)
                        {
                            var host = new ContentControl { IsHitTestVisible = false };
                            PlaceCenteredIn(container, host, center, 26.0, 26.0);
                            registerStyle((_, fg) => host.Content = CreateQuickLinkVisual(link, fg, 22.0));
                        }
                        else
                        {
                            AttachIconSlot(container, center, "links", 22.0, registerStyle);
                        }
                    }
                    else
                    {
                        var iconName = ResolveEditorItemIconName(itemId);
                        AttachIconSlot(container, center, iconName, 22.0, registerStyle);
                    }
                }
                else
                {
                    var slotNum = CreateCenteredText((index + 1).ToString(), _theme.MutedTextBrush, 12, FontWeights.SemiBold, 24);
                    PlaceCenteredIn(container, slotNum, center, 24, 18);
                }
            });
        }

        // Non-destructive green drop highlight overlay (ZIndex = 4)
        var confirmColor = _theme.ConfirmBrush.Color;
        _editorDropHighlightPath = new Path
        {
            Fill = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x88, confirmColor.R, confirmColor.G, confirmColor.B)),
            Stroke = _theme.ConfirmBrush,
            StrokeThickness = 2.5,
            StrokeLineJoin = PenLineJoin.Round,
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed
        };
        System.Windows.Controls.Panel.SetZIndex(_editorDropHighlightPath, 4);
        MenuCanvas.Children.Add(_editorDropHighlightPath);

        BuildCenterCircle();

        // Keep the floating dragged icon & target highlight visible across page flips.
        if (_editorIsDragging && _editorPickedGlobalIndex >= 0 && _editorPickedGlobalIndex < _editorDraftSlots.Count)
        {
            CreateEditorDragGhost(_editorDraftSlots[_editorPickedGlobalIndex], _editorLastMousePos);
            UpdateEditorDropHighlight();
        }
    }
}
