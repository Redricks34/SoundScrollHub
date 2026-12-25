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
    private QuickFolderEntry? FindQuickFolderById(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        return _settingsService.Current.QuickFolders.FirstOrDefault(f =>
            string.Equals(f.Id, id, StringComparison.OrdinalIgnoreCase));
    }

    private void EnterFoldersLauncherMode()
    {
        TransitionToView(() =>
        {
            _foldersLauncherPage = 0;
            _pageDirection = PageScrollDirection.None;
            _mode = MenuViewMode.FoldersLauncher;
            var slots = _settingsService.Current.QuickFolderSlots;
            var firstNonEmpty = slots.FindIndex(s => !string.IsNullOrEmpty(s));
            if (firstNonEmpty >= 0)
            {
                (_foldersLauncherPage, _selectedIndex) = GetItemLocation(slots.Count, firstNonEmpty);
            }
            else
            {
                _selectedIndex = BackPetalIndex;
            }
        });
    }

    private void HandleFoldersLauncherConfirm()
    {
        if (_selectedIndex == BackPetalIndex)
        {
            TransitionToView(() =>
            {
                _mode = MenuViewMode.MainMenu;
                _selectedIndex = FindMainMenuSlotIndex("folder");
            });
            return;
        }

        var slots = _settingsService.Current.QuickFolderSlots;
        if (NeedsPaging(slots.Count) && _selectedIndex == PageScrollPetalIndex)
        {
            return;
        }

        var slotIdx = GetItemIndexForPetal(slots.Count, _foldersLauncherPage, _selectedIndex);
        if (slotIdx >= 0)
        {
            var folder = FindQuickFolderById(slots[slotIdx]);
            if (folder != null)
            {
                CloseMenu();
                LaunchFolderInExplorer(folder.FolderPath);
            }
        }
    }

    private void EnterFoldersConfigMenu(string? focusFolderId = null)
    {
        TransitionToView(() =>
        {
            _foldersConfigPage = 0;
            _pageDirection = PageScrollDirection.None;
            _mode = MenuViewMode.FoldersConfigMenu;
            _editingFolderId = null;

            var folders = _settingsService.Current.QuickFolders;
            var totalItems = 1 + folders.Count;
            if (!string.IsNullOrWhiteSpace(focusFolderId))
            {
                var folderIdx = folders.FindIndex(f => string.Equals(f.Id, focusFolderId, StringComparison.OrdinalIgnoreCase));
                if (folderIdx >= 0)
                {
                    (_foldersConfigPage, _selectedIndex) = GetItemLocation(totalItems, folderIdx + 1);
                    return;
                }
            }

            _selectedIndex = 0;
        });
    }

    private void HandleFoldersConfigConfirm()
    {
        if (_selectedIndex == BackPetalIndex)
        {
            EnterSettingsMenu("folder_config");
            return;
        }

        var folders = _settingsService.Current.QuickFolders;
        var totalItems = 1 + folders.Count;
        if (NeedsPaging(totalItems) && _selectedIndex == PageScrollPetalIndex)
        {
            return;
        }

        var itemIdx = GetItemIndexForPetal(totalItems, _foldersConfigPage, _selectedIndex);
        if (itemIdx == 0)
        {
            var selectedPath = ShowFolderBrowserDialog("Добавить папку в колесо");
            string? addedId = null;
            if (!string.IsNullOrWhiteSpace(selectedPath))
            {
                var entry = new QuickFolderEntry
                {
                    Name = SettingsService.ExtractFolderName(selectedPath),
                    FolderPath = selectedPath
                };
                _settingsService.Current.QuickFolders.Add(entry);
                _settingsService.Save();
                addedId = entry.Id;
            }
            ReopenWheelIntoFoldersConfig(addedId);
            return;
        }

        if (itemIdx > 0 && itemIdx - 1 < folders.Count)
        {
            var target = folders[itemIdx - 1];
            TransitionToView(() =>
            {
                _editingFolderId = target.Id;
                _mode = MenuViewMode.FolderEntrySettings;
                _selectedIndex = 0;
            });
        }
    }

    private void HandleFolderEntrySettingsConfirm()
    {
        if (_selectedIndex == BackPetalIndex)
        {
            EnterFoldersConfigMenu(_editingFolderId);
            return;
        }

        var folder = FindQuickFolderById(_editingFolderId);
        if (folder == null)
        {
            EnterFoldersConfigMenu();
            return;
        }

        if (_selectedIndex == 0)
        {
            var selectedPath = ShowFolderBrowserDialog("Заменить папку", folder.FolderPath);
            if (!string.IsNullOrWhiteSpace(selectedPath))
            {
                folder.FolderPath = selectedPath;
                folder.Name = SettingsService.ExtractFolderName(selectedPath);
                _settingsService.Save();
            }

            _isClosing = false;
            _isSwitchingMenu = false;
            _mode = MenuViewMode.FolderEntrySettings;
            _editingFolderId = folder.Id;
            _selectedIndex = 0;
            RenderCurrentView();
            SyncMouseInteractiveState();
            Show();
            Win32Helper.BringToTopMostNoActivate(this);
        }
        else if (_selectedIndex == 1)
        {
            _settingsService.Current.QuickFolders.Remove(folder);
            _settingsService.Save();
            EnterFoldersConfigMenu();
        }
    }

    private void ReopenWheelIntoFoldersConfig(string? focusFolderId)
    {
        _isClosing = false;
        _isSwitchingMenu = false;
        _mode = MenuViewMode.FoldersConfigMenu;
        _pageDirection = PageScrollDirection.None;
        var totalItems = 1 + _settingsService.Current.QuickFolders.Count;

        if (!string.IsNullOrEmpty(focusFolderId))
        {
            var idx = _settingsService.Current.QuickFolders.FindIndex(f =>
                string.Equals(f.Id, focusFolderId, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
            {
                (_foldersConfigPage, _selectedIndex) = GetItemLocation(totalItems, idx + 1);
            }
            else
            {
                _foldersConfigPage = 0;
                _selectedIndex = 0;
            }
        }
        else
        {
            _foldersConfigPage = 0;
            _selectedIndex = 0;
        }

        RenderCurrentView();
        Show();
        Win32Helper.BringToTopMostNoActivate(this);
    }

    private string? ShowFolderBrowserDialog(string title, string? initialPath = null)
    {
        Hide();
        return NativeFolderDialog.PickFolder(title, initialPath);
    }

    private static void LaunchFolderInExplorer(string path)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{path}\"",
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore explorer launch errors gracefully.
        }
    }

    private LauncherAppEntry? FindLauncherAppById(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        return _settingsService.Current.LauncherApps.FirstOrDefault(a =>
            string.Equals(a.Id, id, StringComparison.OrdinalIgnoreCase));
    }

    private readonly record struct AppsLauncherLayoutInfo(
        bool HasPaging,
        int TotalPages,
        int AddPage,
        int AddPetalIndex);

    private AppsLauncherLayoutInfo GetAppsLauncherLayoutInfo()
    {
        var slots = _settingsService.Current.LauncherAppSlots;

        bool IsOccupied(int idx) =>
            idx >= 0 && idx < slots.Count &&
            !string.IsNullOrEmpty(slots[idx]) &&
            FindLauncherAppById(slots[idx]) != null;

        var maxFilledIdx = -1;
        for (var i = slots.Count - 1; i >= 0; i--)
        {
            if (IsOccupied(i))
            {
                maxFilledIdx = i;
                break;
            }
        }

        if (maxFilledIdx < 0)
        {
            return new AppsLauncherLayoutInfo(HasPaging: false, TotalPages: 1, AddPage: 0, AddPetalIndex: 0);
        }

        // Single-page mode: if <= 6 apps fit inside the 7 non-Back slots (including Cell 5),
        // place '+' in the first empty slot right on page 1 without triggering paging!
        if (maxFilledIdx < SinglePageSlotIndices.Length)
        {
            for (var pos = 0; pos < SinglePageSlotIndices.Length; pos++)
            {
                if (!IsOccupied(pos))
                {
                    return new AppsLauncherLayoutInfo(
                        HasPaging: false,
                        TotalPages: 1,
                        AddPage: 0,
                        AddPetalIndex: SinglePageSlotIndices[pos]);
                }
            }
        }

        // Multi-page mode (all 7 slots on page 1 are filled, or multiple pages already exist):
        // 6 slots/page (Cells 1,2,3,4,7,8; Cell 5 = Page Scroll). Place '+' in the first free slot,
        // or open a new page on Cell 1 when every existing page is completely full.
        var perPage = MultiPageSlotIndices.Length;
        var basePages = (maxFilledIdx / perPage) + 1;

        for (var p = 0; p < basePages; p++)
        {
            for (var pos = 0; pos < perPage; pos++)
            {
                var linearIdx = (p * perPage) + pos;
                if (!IsOccupied(linearIdx))
                {
                    return new AppsLauncherLayoutInfo(
                        HasPaging: true,
                        TotalPages: Math.Max(2, basePages),
                        AddPage: p,
                        AddPetalIndex: MultiPageSlotIndices[pos]);
                }
            }
        }

        return new AppsLauncherLayoutInfo(
            HasPaging: true,
            TotalPages: basePages + 1,
            AddPage: basePages,
            AddPetalIndex: MultiPageSlotIndices[0]);
    }

    private static int GetAppsLauncherSlotIndex(AppsLauncherLayoutInfo info, int page, int petalIndex)
    {
        var layout = info.HasPaging ? MultiPageSlotIndices : SinglePageSlotIndices;
        var slotPos = Array.IndexOf(layout, petalIndex);
        if (slotPos < 0)
        {
            return -1;
        }

        return (page * layout.Length) + slotPos;
    }

    private void EnterAppsLauncherMode()
    {
        TransitionToView(() =>
        {
            _appsLauncherPage = 0;
            _pageDirection = PageScrollDirection.None;
            _mode = MenuViewMode.AppsLauncher;
            var info = GetAppsLauncherLayoutInfo();
            var slots = _settingsService.Current.LauncherAppSlots;
            var firstNonEmpty = slots.FindIndex(s => !string.IsNullOrEmpty(s) && FindLauncherAppById(s) != null);
            if (firstNonEmpty >= 0)
            {
                var layout = info.HasPaging ? MultiPageSlotIndices : SinglePageSlotIndices;
                _appsLauncherPage = firstNonEmpty / layout.Length;
                _selectedIndex = layout[firstNonEmpty % layout.Length];
            }
            else
            {
                _appsLauncherPage = info.AddPage;
                _selectedIndex = info.AddPetalIndex;
            }
        });
    }

    private void HandleAppsLauncherConfirm()
    {
        if (_selectedIndex == BackPetalIndex)
        {
            TransitionToView(() =>
            {
                _mode = MenuViewMode.MainMenu;
                _selectedIndex = FindMainMenuSlotIndex("apps");
            });
            return;
        }

        var info = GetAppsLauncherLayoutInfo();
        if (info.HasPaging && _selectedIndex == PageScrollPetalIndex)
        {
            return;
        }

        if (_appsLauncherPage == info.AddPage && _selectedIndex == info.AddPetalIndex)
        {
            OpenAppPickerToAddFromLauncher(info);
            return;
        }

        var slots = _settingsService.Current.LauncherAppSlots;
        var slotIdx = GetAppsLauncherSlotIndex(info, _appsLauncherPage, _selectedIndex);
        if (slotIdx < 0 || slotIdx >= slots.Count)
        {
            return;
        }

        var app = FindLauncherAppById(slots[slotIdx]);
        if (app != null)
        {
            CloseMenu();
            AppLauncherService.Launch(app);
        }
    }

    private void EnterAppsConfigMenu(string? focusAppId = null)
    {
        TransitionToView(() =>
        {
            _pageDirection = PageScrollDirection.None;
            _mode = MenuViewMode.AppsConfigMenu;
            var totalItems = 1 + _settingsService.Current.LauncherApps.Count;

            if (!string.IsNullOrEmpty(focusAppId))
            {
                var appIdx = _settingsService.Current.LauncherApps.FindIndex(a =>
                    string.Equals(a.Id, focusAppId, StringComparison.OrdinalIgnoreCase));
                if (appIdx >= 0)
                {
                    (_appsConfigPage, _selectedIndex) = GetItemLocation(totalItems, appIdx + 1);
                    return;
                }
            }

            _appsConfigPage = 0;
            _selectedIndex = 0;
        });
    }

    private void HandleAppsConfigConfirm()
    {
        if (_selectedIndex == BackPetalIndex)
        {
            EnterSettingsMenu("apps_config");
            return;
        }

        var totalItems = 1 + _settingsService.Current.LauncherApps.Count;
        var itemIdx = GetItemIndexForPetal(totalItems, _appsConfigPage, _selectedIndex);
        if (itemIdx < 0)
        {
            return;
        }

        if (itemIdx == 0)
        {
            OpenAppPickerToAdd();
            return;
        }

        var appIndex = itemIdx - 1;
        if (appIndex >= 0 && appIndex < _settingsService.Current.LauncherApps.Count)
        {
            var app = _settingsService.Current.LauncherApps[appIndex];
            TransitionToView(() =>
            {
                _editingAppId = app.Id;
                _mode = MenuViewMode.AppEntrySettings;
                _selectedIndex = 0;
            });
        }
    }

    private void OpenAppPickerToAdd()
    {
        Hide();
        var picker = new AppPickerWindow("Добавить приложение в колесо");
        var picked = picker.ShowDialog() == true && !string.IsNullOrWhiteSpace(picker.SelectedTargetPath);

        string? addedId = null;
        if (picked)
        {
            var entry = new LauncherAppEntry
            {
                Name = picker.SelectedName ?? System.IO.Path.GetFileNameWithoutExtension(picker.SelectedTargetPath!),
                TargetPath = picker.SelectedTargetPath!,
                IconPath = picker.SelectedIconPath,
                RunAsAdmin = false
            };
            _settingsService.Current.LauncherApps.Add(entry);
            _settingsService.Save();
            addedId = entry.Id;
        }

        ReopenWheelIntoAppsConfig(addedId);
    }

    private void OpenAppPickerToAddFromLauncher(AppsLauncherLayoutInfo addInfo)
    {
        Hide();
        var picker = new AppPickerWindow("Добавить приложение в колесо");
        var picked = picker.ShowDialog() == true && !string.IsNullOrWhiteSpace(picker.SelectedTargetPath);

        string? addedId = null;
        if (picked)
        {
            var entry = new LauncherAppEntry
            {
                Name = picker.SelectedName ?? System.IO.Path.GetFileNameWithoutExtension(picker.SelectedTargetPath!),
                TargetPath = picker.SelectedTargetPath!,
                IconPath = picker.SelectedIconPath,
                RunAsAdmin = false
            };

            var targetIdx = GetAppsLauncherSlotIndex(addInfo, addInfo.AddPage, addInfo.AddPetalIndex);
            var slots = _settingsService.Current.LauncherAppSlots;
            if (targetIdx >= 0)
            {
                while (slots.Count <= targetIdx)
                {
                    slots.Add(string.Empty);
                }
                if (string.IsNullOrEmpty(slots[targetIdx]))
                {
                    slots[targetIdx] = entry.Id;
                }
            }

            _settingsService.Current.LauncherApps.Add(entry);
            _settingsService.Save();
            addedId = entry.Id;
        }

        _isClosing = false;
        _isSwitchingMenu = false;
        _mode = MenuViewMode.AppsLauncher;
        _pageDirection = PageScrollDirection.None;

        var updatedInfo = GetAppsLauncherLayoutInfo();
        if (!string.IsNullOrEmpty(addedId))
        {
            var idx = _settingsService.Current.LauncherAppSlots.FindIndex(s =>
                string.Equals(s, addedId, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
            {
                var layout = updatedInfo.HasPaging ? MultiPageSlotIndices : SinglePageSlotIndices;
                _appsLauncherPage = idx / layout.Length;
                _selectedIndex = layout[idx % layout.Length];
            }
            else
            {
                _appsLauncherPage = updatedInfo.AddPage;
                _selectedIndex = updatedInfo.AddPetalIndex;
            }
        }
        else
        {
            _appsLauncherPage = updatedInfo.AddPage;
            _selectedIndex = updatedInfo.AddPetalIndex;
        }

        RenderCurrentView();
        SyncMouseInteractiveState();
        Show();
        Win32Helper.BringToTopMostNoActivate(this);
    }

    private void OpenAppPickerToReplace(LauncherAppEntry target)
    {
        Hide();
        var picker = new AppPickerWindow($"Заменить «{target.Name}»");
        if (picker.ShowDialog() == true && !string.IsNullOrWhiteSpace(picker.SelectedTargetPath))
        {
            target.Name = picker.SelectedName ?? System.IO.Path.GetFileNameWithoutExtension(picker.SelectedTargetPath);
            target.TargetPath = picker.SelectedTargetPath;
            target.IconPath = picker.SelectedIconPath;
            _settingsService.Save();
        }

        _isClosing = false;
        _isSwitchingMenu = false;
        _mode = MenuViewMode.AppEntrySettings;
        _editingAppId = target.Id;
        _selectedIndex = 0;
        RenderCurrentView();
        Show();
        Win32Helper.BringToTopMostNoActivate(this);
    }

    private void ReopenWheelIntoAppsConfig(string? focusAppId)
    {
        _isClosing = false;
        _isSwitchingMenu = false;
        _mode = MenuViewMode.AppsConfigMenu;
        _pageDirection = PageScrollDirection.None;
        var totalItems = 1 + _settingsService.Current.LauncherApps.Count;

        if (!string.IsNullOrEmpty(focusAppId))
        {
            var idx = _settingsService.Current.LauncherApps.FindIndex(a =>
                string.Equals(a.Id, focusAppId, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
            {
                (_appsConfigPage, _selectedIndex) = GetItemLocation(totalItems, idx + 1);
            }
            else
            {
                _appsConfigPage = 0;
                _selectedIndex = 0;
            }
        }
        else
        {
            _appsConfigPage = 0;
            _selectedIndex = 0;
        }

        RenderCurrentView();
        Show();
        Win32Helper.BringToTopMostNoActivate(this);
    }

    private void HandleAppEntrySettingsConfirm()
    {
        if (_selectedIndex == BackPetalIndex)
        {
            EnterAppsConfigMenu(_editingAppId);
            return;
        }

        var app = FindLauncherAppById(_editingAppId);
        if (app == null)
        {
            EnterAppsConfigMenu();
            return;
        }

        if (_selectedIndex == 0)
        {
            app.RunAsAdmin = !app.RunAsAdmin;
            _settingsService.Save();
            UpdateCenterText();
        }
        else if (_selectedIndex == 1)
        {
            OpenAppPickerToReplace(app);
        }
        else if (_selectedIndex == 2)
        {
            _settingsService.Current.LauncherApps.RemoveAll(a =>
                string.Equals(a.Id, app.Id, StringComparison.OrdinalIgnoreCase));
            _settingsService.Save();
            _editingAppId = null;
            EnterAppsConfigMenu();
        }
    }


    private void BuildAppsLauncher()
    {
        var slots = _settingsService.Current.LauncherAppSlots;
        var info = GetAppsLauncherLayoutInfo();
        var hasPaging = info.HasPaging;
        var totalPages = info.TotalPages;

        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var isPagePetal = hasPaging && index == PageScrollPetalIndex;
            var isBackPetal = index == BackPetalIndex;
            var isAddPetal = !isPagePetal && !isBackPetal &&
                             _appsLauncherPage == info.AddPage &&
                             index == info.AddPetalIndex;
            var slotIdx = (!isPagePetal && !isBackPetal && !isAddPetal)
                ? GetAppsLauncherSlotIndex(info, _appsLauncherPage, index)
                : -1;
            var app = (slotIdx >= 0 && slotIdx < slots.Count) ? FindLauncherAppById(slots[slotIdx]) : null;
            var isEmpty = !isPagePetal && !isBackPetal && !isAddPetal && app == null;

            AttachPetalSlotContent(index, isEmpty, (container, center, registerStyle) =>
            {
                if (isPagePetal)
                {
                    AttachPageScrollPetal(container, center, _appsLauncherPage, totalPages, registerStyle);
                }
                else if (isBackPetal)
                {
                    AttachIconSlot(container, center, "back", 22.0, registerStyle);
                }
                else if (isAddPetal)
                {
                    AttachIconSlot(container, center, "add", 22.0, registerStyle);
                }
                else if (app != null)
                {
                    var host = new ContentControl { IsHitTestVisible = false };
                    PlaceCenteredIn(container, host, center, 28.0, 28.0);
                    registerStyle((_, fg) => host.Content = CreateLauncherAppVisual(app, fg, 26.0));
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

    private void BuildAppsConfigMenu()
    {
        var apps = _settingsService.Current.LauncherApps;
        var totalItems = 1 + apps.Count;
        var hasPaging = NeedsPaging(totalItems);
        var totalPages = GetPageCount(totalItems);

        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var isPagePetal = hasPaging && index == PageScrollPetalIndex;
            var isBackPetal = index == BackPetalIndex;
            var itemIdx = (!isPagePetal && !isBackPetal)
                ? GetItemIndexForPetal(totalItems, _appsConfigPage, index)
                : -1;
            var isAdd = itemIdx == 0;
            var app = (itemIdx > 0 && itemIdx - 1 < apps.Count) ? apps[itemIdx - 1] : null;
            var isEmpty = !isPagePetal && !isBackPetal && !isAdd && app == null;

            AttachPetalSlotContent(index, isEmpty, (container, center, registerStyle) =>
            {
                if (isPagePetal)
                {
                    AttachPageScrollPetal(container, center, _appsConfigPage, totalPages, registerStyle);
                }
                else if (isBackPetal)
                {
                    AttachIconSlot(container, center, "back", 22.0, registerStyle);
                }
                else if (isAdd)
                {
                    AttachIconSlot(container, center, "add", 22.0, registerStyle);
                }
                else if (app != null)
                {
                    var host = new ContentControl { IsHitTestVisible = false };
                    PlaceCenteredIn(container, host, center, 28.0, 28.0);
                    registerStyle((_, fg) => host.Content = CreateLauncherAppVisual(app, fg, 24.0));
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

    private void BuildAppEntrySettings()
    {
        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var iconName = index switch
            {
                0 => "shield",
                1 => "replace",
                2 => "trash",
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

    private void BuildFoldersLauncher()
    {
        var slots = _settingsService.Current.QuickFolderSlots;
        var hasPaging = NeedsPaging(slots.Count);
        var totalPages = GetPageCount(slots.Count);

        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var isPagePetal = hasPaging && index == PageScrollPetalIndex;
            var isBackPetal = index == BackPetalIndex;
            var slotIdx = (!isPagePetal && !isBackPetal)
                ? GetItemIndexForPetal(slots.Count, _foldersLauncherPage, index)
                : -1;
            var folder = slotIdx >= 0 ? FindQuickFolderById(slots[slotIdx]) : null;
            var isEmpty = !isPagePetal && !isBackPetal && folder == null;

            AttachPetalSlotContent(index, isEmpty, (container, center, registerStyle) =>
            {
                if (isPagePetal)
                {
                    AttachPageScrollPetal(container, center, _foldersLauncherPage, totalPages, registerStyle);
                }
                else if (isBackPetal)
                {
                    AttachIconSlot(container, center, "back", 22.0, registerStyle);
                }
                else if (folder != null)
                {
                    AttachFolderPetalVisual(container, center, folder.Name, registerStyle);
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

    private void BuildFoldersConfigMenu()
    {
        var folders = _settingsService.Current.QuickFolders;
        var totalItems = 1 + folders.Count;
        var hasPaging = NeedsPaging(totalItems);
        var totalPages = GetPageCount(totalItems);

        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var isPagePetal = hasPaging && index == PageScrollPetalIndex;
            var isBackPetal = index == BackPetalIndex;
            var itemIdx = (!isPagePetal && !isBackPetal)
                ? GetItemIndexForPetal(totalItems, _foldersConfigPage, index)
                : -1;
            var isAdd = itemIdx == 0;
            var folder = (itemIdx > 0 && itemIdx - 1 < folders.Count) ? folders[itemIdx - 1] : null;
            var isEmpty = !isPagePetal && !isBackPetal && !isAdd && folder == null;

            AttachPetalSlotContent(index, isEmpty, (container, center, registerStyle) =>
            {
                if (isPagePetal)
                {
                    AttachPageScrollPetal(container, center, _foldersConfigPage, totalPages, registerStyle);
                }
                else if (isBackPetal)
                {
                    AttachIconSlot(container, center, "back", 22.0, registerStyle);
                }
                else if (isAdd)
                {
                    AttachIconSlot(container, center, "add", 22.0, registerStyle);
                }
                else if (folder != null)
                {
                    AttachFolderPetalVisual(container, center, folder.Name, registerStyle);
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

    private void BuildFolderEntrySettings()
    {
        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var iconName = index switch
            {
                0 => "replace",
                1 => "trash",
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

    private void AttachFolderPetalVisual(
        Canvas container,
        System.Windows.Point center,
        string folderName,
        Action<Action<bool, SolidColorBrush>> registerStyle)
    {
        var iconElement = _icons.GetIcon("folder", _theme.TextBrush, 18.0);
        var iconHost = new ContentControl
        {
            Content = iconElement,
            HorizontalContentAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalContentAlignment = System.Windows.VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        var nameBlock = new TextBlock
        {
            Text = Truncate(folderName, 8),
            FontFamily = _theme.UiFont,
            FontSize = 9,
            FontWeight = FontWeights.Medium,
            TextAlignment = TextAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 46,
            Margin = new Thickness(0, 1, 0, 0),
            IsHitTestVisible = false
        };

        var stack = CreateCenteredStack(iconHost, nameBlock);
        PlaceCenteredIn(container, stack, center, 48, 32);

        registerStyle((_, fg) =>
        {
            IconProvider.RecolorIcon(iconElement, fg);
            nameBlock.Foreground = fg;
        });
    }

    private FrameworkElement CreateLauncherAppVisual(LauncherAppEntry? app, SolidColorBrush fg, double size)
    {
        if (app != null)
        {
            var icon = AppLauncherService.GetAppIcon(app);
            if (icon != null)
            {
                var img = new System.Windows.Controls.Image
                {
                    Source = icon,
                    Width = size,
                    Height = size,
                    Stretch = Stretch.Uniform,
                    IsHitTestVisible = false
                };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                return img;
            }
        }

        var name = app?.Name ?? "?";
        var initials = name.Substring(0, Math.Min(2, name.Length)).ToUpperInvariant();
        return new TextBlock
        {
            Text = initials,
            Foreground = fg,
            FontFamily = _theme.UiFont,
            FontSize = Math.Max(12, size * 0.55),
            FontWeight = FontWeights.Bold,
            TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
    }

    // --- Quick Website Links Launcher & Config ---

    private QuickLinkEntry? FindQuickLinkById(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        return _settingsService.Current.QuickLinks.FirstOrDefault(l =>
            string.Equals(l.Id, id, StringComparison.OrdinalIgnoreCase));
    }

    private void EnterLinksLauncherMode()
    {
        TransitionToView(() =>
        {
            _linksLauncherPage = 0;
            _pageDirection = PageScrollDirection.None;
            _mode = MenuViewMode.LinksLauncher;
            var slots = _settingsService.Current.QuickLinkSlots;
            var firstNonEmpty = slots.FindIndex(s => !string.IsNullOrEmpty(s));
            if (firstNonEmpty >= 0)
            {
                (_linksLauncherPage, _selectedIndex) = GetItemLocation(slots.Count, firstNonEmpty);
            }
            else
            {
                _selectedIndex = BackPetalIndex;
            }
        });
    }

    private void HandleLinksLauncherConfirm()
    {
        if (_selectedIndex == BackPetalIndex)
        {
            TransitionToView(() =>
            {
                _mode = MenuViewMode.MainMenu;
                _selectedIndex = FindMainMenuSlotIndex("links");
            });
            return;
        }

        var slots = _settingsService.Current.QuickLinkSlots;
        if (NeedsPaging(slots.Count) && _selectedIndex == PageScrollPetalIndex)
        {
            return;
        }

        var slotIdx = GetItemIndexForPetal(slots.Count, _linksLauncherPage, _selectedIndex);
        if (slotIdx >= 0)
        {
            var link = FindQuickLinkById(slots[slotIdx]);
            if (link != null)
            {
                CloseMenu();
                WebLinkService.OpenLink(link.Url);
            }
        }
    }

    private void EnterLinksConfigMenu(string? focusLinkId = null)
    {
        TransitionToView(() =>
        {
            _linksConfigPage = 0;
            _pageDirection = PageScrollDirection.None;
            _mode = MenuViewMode.LinksConfigMenu;
            _editingLinkId = null;

            var links = _settingsService.Current.QuickLinks;
            var totalItems = 1 + links.Count;
            if (!string.IsNullOrWhiteSpace(focusLinkId))
            {
                var idx = links.FindIndex(l => string.Equals(l.Id, focusLinkId, StringComparison.OrdinalIgnoreCase));
                if (idx >= 0)
                {
                    (_linksConfigPage, _selectedIndex) = GetItemLocation(totalItems, idx + 1);
                    return;
                }
            }

            _selectedIndex = 0;
        });
    }

    private void HandleLinksConfigConfirm()
    {
        if (_selectedIndex == BackPetalIndex)
        {
            EnterSettingsMenu("links_config");
            return;
        }

        var links = _settingsService.Current.QuickLinks;
        var totalItems = 1 + links.Count;
        if (NeedsPaging(totalItems) && _selectedIndex == PageScrollPetalIndex)
        {
            return;
        }

        var itemIdx = GetItemIndexForPetal(totalItems, _linksConfigPage, _selectedIndex);
        if (itemIdx == 0)
        {
            OpenLinkDialogToAdd();
            return;
        }

        if (itemIdx > 0 && itemIdx - 1 < links.Count)
        {
            var target = links[itemIdx - 1];
            TransitionToView(() =>
            {
                _editingLinkId = target.Id;
                _mode = MenuViewMode.LinkEntrySettings;
                _selectedIndex = 0;
            });
        }
    }

    private void OpenLinkDialogToAdd()
    {
        Hide();
        var dialog = new LinkEditorWindow("Добавить ссылку");
        string? addedId = null;

        if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.ResultUrl))
        {
            var entry = new QuickLinkEntry
            {
                Name = dialog.ResultName,
                Url = dialog.ResultUrl
            };

            if (dialog.ResultIconBytes != null && dialog.ResultIconBytes.Length > 0)
            {
                entry.IconPath = WebLinkService.SaveFavicon(entry.Id, dialog.ResultIconBytes, dialog.ResultIconExtension);
            }

            _settingsService.Current.QuickLinks.Add(entry);
            _settingsService.Save();
            addedId = entry.Id;
        }

        ReopenWheelIntoLinksConfig(addedId);
    }

    private void OpenLinkDialogToEdit(QuickLinkEntry target)
    {
        Hide();
        var dialog = new LinkEditorWindow($"Изменить «{target.Name}»", target);

        if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.ResultUrl))
        {
            target.Name = dialog.ResultName;
            target.Url = dialog.ResultUrl;

            if (!dialog.KeepExistingIcon)
            {
                if (dialog.ResultIconBytes != null && dialog.ResultIconBytes.Length > 0)
                {
                    target.IconPath = WebLinkService.SaveFavicon(target.Id, dialog.ResultIconBytes, dialog.ResultIconExtension);
                }
                else
                {
                    WebLinkService.DeleteFavicon(target);
                    target.IconPath = null;
                }
            }

            _settingsService.Save();
        }

        _isClosing = false;
        _isSwitchingMenu = false;
        _mode = MenuViewMode.LinkEntrySettings;
        _editingLinkId = target.Id;
        _selectedIndex = 0;
        RenderCurrentView();
        SyncMouseInteractiveState();
        Show();
        Win32Helper.BringToTopMostNoActivate(this);
    }

    private void ReopenWheelIntoLinksConfig(string? focusLinkId)
    {
        _isClosing = false;
        _isSwitchingMenu = false;
        _mode = MenuViewMode.LinksConfigMenu;
        _pageDirection = PageScrollDirection.None;
        var totalItems = 1 + _settingsService.Current.QuickLinks.Count;

        if (!string.IsNullOrEmpty(focusLinkId))
        {
            var idx = _settingsService.Current.QuickLinks.FindIndex(l =>
                string.Equals(l.Id, focusLinkId, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
            {
                (_linksConfigPage, _selectedIndex) = GetItemLocation(totalItems, idx + 1);
            }
            else
            {
                _linksConfigPage = 0;
                _selectedIndex = 0;
            }
        }
        else
        {
            _linksConfigPage = 0;
            _selectedIndex = 0;
        }

        RenderCurrentView();
        SyncMouseInteractiveState();
        Show();
        Win32Helper.BringToTopMostNoActivate(this);
    }

    private void HandleLinkEntrySettingsConfirm()
    {
        if (_selectedIndex == BackPetalIndex)
        {
            EnterLinksConfigMenu(_editingLinkId);
            return;
        }

        var link = FindQuickLinkById(_editingLinkId);
        if (link == null)
        {
            EnterLinksConfigMenu();
            return;
        }

        if (_selectedIndex == 0)
        {
            OpenLinkDialogToEdit(link);
        }
        else if (_selectedIndex == 1)
        {
            WebLinkService.DeleteFavicon(link);
            _settingsService.Current.QuickLinks.Remove(link);
            _settingsService.Save();
            EnterLinksConfigMenu();
        }
    }

    private void BuildLinksLauncher()
    {
        var slots = _settingsService.Current.QuickLinkSlots;
        var hasPaging = NeedsPaging(slots.Count);
        var totalPages = GetPageCount(slots.Count);

        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var isPagePetal = hasPaging && index == PageScrollPetalIndex;
            var isBackPetal = index == BackPetalIndex;
            var slotIdx = (!isPagePetal && !isBackPetal)
                ? GetItemIndexForPetal(slots.Count, _linksLauncherPage, index)
                : -1;
            var link = slotIdx >= 0 ? FindQuickLinkById(slots[slotIdx]) : null;
            var isEmpty = !isPagePetal && !isBackPetal && link == null;

            AttachPetalSlotContent(index, isEmpty, (container, center, registerStyle) =>
            {
                if (isPagePetal)
                {
                    AttachPageScrollPetal(container, center, _linksLauncherPage, totalPages, registerStyle);
                }
                else if (isBackPetal)
                {
                    AttachIconSlot(container, center, "back", 22.0, registerStyle);
                }
                else if (link != null)
                {
                    AttachLinkPetalVisual(container, center, link, 24.0, registerStyle);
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

    private void BuildLinksConfigMenu()
    {
        var links = _settingsService.Current.QuickLinks;
        var totalItems = 1 + links.Count;
        var hasPaging = NeedsPaging(totalItems);
        var totalPages = GetPageCount(totalItems);

        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var isPagePetal = hasPaging && index == PageScrollPetalIndex;
            var isBackPetal = index == BackPetalIndex;
            var itemIdx = (!isPagePetal && !isBackPetal)
                ? GetItemIndexForPetal(totalItems, _linksConfigPage, index)
                : -1;
            var isAdd = itemIdx == 0;
            var link = (itemIdx > 0 && itemIdx - 1 < links.Count) ? links[itemIdx - 1] : null;
            var isEmpty = !isPagePetal && !isBackPetal && !isAdd && link == null;

            AttachPetalSlotContent(index, isEmpty, (container, center, registerStyle) =>
            {
                if (isPagePetal)
                {
                    AttachPageScrollPetal(container, center, _linksConfigPage, totalPages, registerStyle);
                }
                else if (isBackPetal)
                {
                    AttachIconSlot(container, center, "back", 22.0, registerStyle);
                }
                else if (isAdd)
                {
                    AttachIconSlot(container, center, "add", 22.0, registerStyle);
                }
                else if (link != null)
                {
                    AttachLinkPetalVisual(container, center, link, 22.0, registerStyle);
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

    private void BuildLinkEntrySettings()
    {
        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var iconName = index switch
            {
                0 => "replace",
                1 => "trash",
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

    private void AttachLinkPetalVisual(
        Canvas container,
        System.Windows.Point center,
        QuickLinkEntry link,
        double size,
        Action<Action<bool, SolidColorBrush>> registerStyle)
    {
        var icon = WebLinkService.GetLinkIcon(link);
        if (icon != null)
        {
            var img = new System.Windows.Controls.Image
            {
                Source = icon,
                Width = size,
                Height = size,
                Stretch = Stretch.Uniform,
                IsHitTestVisible = false
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            PlaceCenteredIn(container, img, center, size, size);
            return;
        }

        AttachIconSlot(container, center, "links", 22.0, registerStyle);
    }

    private FrameworkElement CreateQuickLinkVisual(QuickLinkEntry? link, SolidColorBrush fg, double size)
    {
        var icon = WebLinkService.GetLinkIcon(link);
        if (icon != null)
        {
            var img = new System.Windows.Controls.Image
            {
                Source = icon,
                Width = size,
                Height = size,
                Stretch = Stretch.Uniform,
                IsHitTestVisible = false
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            return img;
        }

        return _icons.GetIcon("links", fg, Math.Min(size, 20.0));
    }
}
