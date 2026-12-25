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
    private void RenderCurrentView(bool animateSelection = false)
    {
        if (!_isClosing)
        {
            SyncMouseInteractiveState();
        }

        _dialArcPath = null;
        _dialFullRing = null;
        _dialValueBlock = null;
        _mediaCenterProgressArc = null;
        _mediaCenterScrim = null;
        MenuCanvas.Children.Clear();
        _petalSlots = new PetalVisualSlot?[PetalCount];
        _centerContainer = null;
        _centerScale = null;
        _centerTitleBlock = null;
        _centerSubtitleBlock = null;
        _editorDropHighlightPath = null;
        _editorDragGhost = null;

        switch (_mode)
        {
            case MenuViewMode.MainMenu:
                BuildMainMenu();
                UpdatePetalSelectionVisuals(animate: animateSelection);
                break;

            case MenuViewMode.MixerApps:
                BuildMixerApps();
                UpdatePetalSelectionVisuals(animate: animateSelection);
                break;

            case MenuViewMode.AppVolumeAdjust:
                RenderAppVolumeDial();
                break;

            case MenuViewMode.SettingsMenu:
                BuildSettingsMenu();
                UpdatePetalSelectionVisuals(animate: animateSelection);
                break;

            case MenuViewMode.PositionSettings:
                BuildPositionSettings();
                UpdatePetalSelectionVisuals(animate: animateSelection);
                break;

            case MenuViewMode.PinPositionPicker:
                if (_isPlacingPinned)
                {
                    RenderPinPlacingOverlay();
                }
                else
                {
                    BuildPinConfirmOverlay();
                    UpdatePetalSelectionVisuals(animate: animateSelection);
                }
                break;

            case MenuViewMode.AutostartSettings:
                BuildAutostartSettings();
                UpdatePetalSelectionVisuals(animate: animateSelection);
                break;

            case MenuViewMode.VolumeStepAdjust:
                RenderVolumeStepDial();
                break;

            case MenuViewMode.ThemeSettings:
                BuildThemeSettings();
                UpdatePetalSelectionVisuals(animate: animateSelection);
                break;

            case MenuViewMode.AnimationSettings:
                BuildAnimationSettings();
                UpdatePetalSelectionVisuals(animate: animateSelection);
                break;

            case MenuViewMode.TriggerModeSettings:
                BuildTriggerModeSettings();
                UpdatePetalSelectionVisuals(animate: animateSelection);
                break;

            case MenuViewMode.UpdateSettings:
                BuildUpdateSettings();
                UpdatePetalSelectionVisuals(animate: animateSelection);
                break;

            case MenuViewMode.LayoutMenuPicker:
                BuildLayoutMenuPicker();
                UpdatePetalSelectionVisuals(animate: animateSelection);
                break;

            case MenuViewMode.LayoutEditor:
                BuildLayoutEditor();
                UpdatePetalSelectionVisuals(animate: false);
                break;

            case MenuViewMode.AppsLauncher:
                BuildAppsLauncher();
                UpdatePetalSelectionVisuals(animate: animateSelection);
                break;

            case MenuViewMode.AppsConfigMenu:
                BuildAppsConfigMenu();
                UpdatePetalSelectionVisuals(animate: animateSelection);
                break;

            case MenuViewMode.AppEntrySettings:
                BuildAppEntrySettings();
                UpdatePetalSelectionVisuals(animate: animateSelection);
                break;

            case MenuViewMode.FoldersLauncher:
                BuildFoldersLauncher();
                UpdatePetalSelectionVisuals(animate: animateSelection);
                break;

            case MenuViewMode.FoldersConfigMenu:
                BuildFoldersConfigMenu();
                UpdatePetalSelectionVisuals(animate: animateSelection);
                break;

            case MenuViewMode.FolderEntrySettings:
                BuildFolderEntrySettings();
                UpdatePetalSelectionVisuals(animate: animateSelection);
                break;

            case MenuViewMode.LinksLauncher:
                BuildLinksLauncher();
                UpdatePetalSelectionVisuals(animate: animateSelection);
                break;

            case MenuViewMode.LinksConfigMenu:
                BuildLinksConfigMenu();
                UpdatePetalSelectionVisuals(animate: animateSelection);
                break;

            case MenuViewMode.LinkEntrySettings:
                BuildLinkEntrySettings();
                UpdatePetalSelectionVisuals(animate: animateSelection);
                break;

            case MenuViewMode.MediaPlayer:
                BuildMediaPlayer();
                UpdatePetalSelectionVisuals(animate: animateSelection);
                break;

            case MenuViewMode.MediaSeekAdjust:
                RenderMediaSeekDial();
                break;
        }
    }

    private void UpdatePetalSelectionVisuals(bool animate)
    {
        var allowMotion = animate && CanAnimatePetalPop;
        var popDist = _settingsService.Current.PetalHoverPopAnimationEnabled
            ? _theme.Config.SelectedPopOutDistance
            : 0.0;
        var slideDuration = new Duration(TimeSpan.FromMilliseconds(_theme.Config.SlideDurationMs));

        for (var i = 0; i < PetalCount; i++)
        {
            var slot = _petalSlots[i];
            if (slot == null)
            {
                continue;
            }

            var isSelected = i == _selectedIndex;
            var (fill, stroke, fg, thickness) = ResolvePetalPalette(i, isSelected, slot.IsEmpty);
            var isArmedBack = _mode == MenuViewMode.MixerApps && i == BackPetalIndex && _backArmed;
            var isPinConfirmHighlight = _mode == MenuViewMode.PinPositionPicker && !_isPlacingPinned && isSelected && (i == 0 || i == 1);

            var customPetal = _theme.GetCustomPetalImage(i, isSelected, out var shouldRotate);
            if (customPetal != null)
            {
                slot.CustomPetalImage.Source = customPetal;
                slot.CustomPetalImage.Opacity = slot.IsEmpty && !isSelected ? 0.45 : 1.0;
                slot.CustomPetalImage.Visibility = Visibility.Visible;
                slot.CustomPetalRotate.Angle = shouldRotate ? (slot.MidAngleDegrees + 90.0) : 0.0;

                if (isArmedBack || isPinConfirmHighlight)
                {
                    // Show a crisp translucent semantic color tint (red/green) over the custom petal
                    // so double-press back warning and confirm/cancel cues are unmistakable in any theme.
                    var tintColor = fill.Color;
                    var overlayBrush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0xA6, tintColor.R, tintColor.G, tintColor.B));
                    overlayBrush.Freeze();

                    slot.SectorPath.Fill = overlayBrush;
                    slot.SectorPath.Stroke = fill;
                    slot.SectorPath.StrokeThickness = 2.5;
                    slot.SectorPath.Visibility = Visibility.Visible;
                }
                else
                {
                    slot.SectorPath.Visibility = Visibility.Collapsed;
                }
            }
            else
            {
                slot.CustomPetalImage.Visibility = Visibility.Collapsed;
                slot.SectorPath.Visibility = Visibility.Visible;
                slot.SectorPath.Fill = fill;
                slot.SectorPath.Stroke = stroke;
                slot.SectorPath.StrokeThickness = thickness;
            }

            System.Windows.Controls.Panel.SetZIndex(slot.Container, isSelected ? 2 : 0);
            slot.ApplyStyle?.Invoke(isSelected, fg);

            var targetOffset = isSelected ? popDist : 0.0;
            var targetX = slot.UnitX * targetOffset;
            var targetY = slot.UnitY * targetOffset;

            if (allowMotion)
            {
                slot.Container.BeginAnimation(OpacityProperty, null);
                slot.Container.Opacity = 1.0;
                slot.Transform.BeginAnimation(
                    TranslateTransform.XProperty,
                    new DoubleAnimation(targetX, slideDuration) { EasingFunction = PetalSlideEase });
                slot.Transform.BeginAnimation(
                    TranslateTransform.YProperty,
                    new DoubleAnimation(targetY, slideDuration) { EasingFunction = PetalSlideEase });
            }
            else
            {
                slot.Transform.BeginAnimation(TranslateTransform.XProperty, null);
                slot.Transform.BeginAnimation(TranslateTransform.YProperty, null);
                slot.Transform.X = targetX;
                slot.Transform.Y = targetY;
            }
        }

        UpdateCenterText();
        if (_mode == MenuViewMode.MediaPlayer)
        {
            UpdateMediaCenterProgressArc();
        }
    }

    private (SolidColorBrush Fill, SolidColorBrush Stroke, SolidColorBrush Foreground, double Thickness)
        ResolvePetalPalette(int index, bool isSelected, bool isEmpty)
    {
        var activeThickness = _theme.Config.ActiveBorderThickness;
        var normalThickness = _theme.Config.BorderThickness;

        if (_mode == MenuViewMode.MixerApps && index == BackPetalIndex && _backArmed)
        {
            return (_theme.DangerBrush, _theme.ActiveBorderBrush, _theme.TextBrush, activeThickness);
        }

        if (_mode == MenuViewMode.PinPositionPicker && !_isPlacingPinned && isSelected)
        {
            if (index == 0)
            {
                return (_theme.ConfirmBrush, _theme.ActiveBorderBrush, _theme.ActiveTextBrush, activeThickness);
            }
            if (index == 1)
            {
                return (_theme.DangerBrush, _theme.ActiveBorderBrush, _theme.TextBrush, activeThickness);
            }
        }

        if (isSelected)
        {
            return (_theme.ActiveSurfaceBrush, _theme.ActiveBorderBrush, _theme.ActiveTextBrush, activeThickness);
        }

        if (isEmpty)
        {
            return (_theme.DimSurfaceBrush, _theme.DimBorderBrush, _theme.MutedTextBrush, Math.Max(0.75, normalThickness - 0.25));
        }

        return (_theme.SurfaceBrush, _theme.BorderBrush, _theme.TextBrush, normalThickness);
    }

    private void UpdateCenterText()
    {
        if (_centerTitleBlock == null || _centerSubtitleBlock == null)
        {
            return;
        }

        var (title, subtitle) = GetCurrentCenterReadout();

        ApplyFittedCenterTitle(title);
        _centerTitleBlock.Visibility = string.IsNullOrWhiteSpace(title)
            ? Visibility.Collapsed
            : Visibility.Visible;

        _centerSubtitleBlock.Text = subtitle ?? string.Empty;
        _centerSubtitleBlock.Visibility = string.IsNullOrWhiteSpace(subtitle)
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private void ApplyFittedCenterTitle(string title)
    {
        if (_centerTitleBlock == null)
        {
            return;
        }

        var maxWidth = (_theme.Config.CenterCircleRadius * 2.0) - 10.0;
        var baseSize = _theme.Config.CenterTitleFontSize;
        var hasSpaces = title.Contains(' ');
        var longestWord = hasSpaces
            ? title.Split(' ', StringSplitOptions.RemoveEmptyEntries).OrderByDescending(w => w.Length).FirstOrDefault() ?? title
            : title;

        var chosenSize = baseSize;
        if (!string.IsNullOrWhiteSpace(longestWord))
        {
            var cacheKey = (longestWord, (int)Math.Round(maxWidth));
            if (_centerTitleSizeCache.TryGetValue(cacheKey, out var cachedSize))
            {
                chosenSize = cachedSize;
            }
            else
            {
                _cachedTitleTypeface ??= new Typeface(_theme.UiFont, FontStyles.Normal, FontWeights.Medium, FontStretches.Normal);
                var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

                while (chosenSize > 8.5)
                {
                    var ft = new FormattedText(
                        longestWord,
                        System.Globalization.CultureInfo.CurrentUICulture,
                        System.Windows.FlowDirection.LeftToRight,
                        _cachedTitleTypeface,
                        chosenSize,
                        _theme.TextBrush,
                        new NumberSubstitution(),
                        TextFormattingMode.Display,
                        dpi);

                    if (ft.WidthIncludingTrailingWhitespace <= maxWidth)
                    {
                        break;
                    }

                    chosenSize -= 0.5;
                }

                if (_centerTitleSizeCache.Count > 256)
                {
                    _centerTitleSizeCache.Clear();
                }
                _centerTitleSizeCache[cacheKey] = chosenSize;
            }
        }

        _centerTitleBlock.FontSize = chosenSize;
        _centerTitleBlock.LineHeight = chosenSize + 2.5;
        _centerTitleBlock.TextWrapping = hasSpaces ? TextWrapping.Wrap : TextWrapping.NoWrap;
        _centerTitleBlock.TextTrimming = hasSpaces ? TextTrimming.None : TextTrimming.CharacterEllipsis;
        _centerTitleBlock.Text = title;
    }

    private (string Title, string? Subtitle) GetCurrentCenterReadout()
    {
        switch (_mode)
        {
            case MenuViewMode.MainMenu:
                return GetMainMenuSlotAction(_selectedIndex) switch
                {
                    "mixer" => ("Микшер", null),
                    "apps" => ("Приложения", _settingsService.Current.LauncherApps.Count > 0 ? $"{_settingsService.Current.LauncherApps.Count}" : null),
                    "folder" => ("Папки", _settingsService.Current.QuickFolders.Count > 0 ? $"{_settingsService.Current.QuickFolders.Count}" : null),
                    "links" => ("Ссылки", _settingsService.Current.QuickLinks.Count > 0 ? $"{_settingsService.Current.QuickLinks.Count}" : null),
                    "media" => ("Плеер", _mediaSnapshot.HasSession ? (_mediaSnapshot.IsPlaying ? "играет" : "пауза") : null),
                    "exit" => ("Закрыть", null),
                    "settings" => ("Настройки", null),
                    _ => (string.Empty, null)
                };

            case MenuViewMode.MixerApps:
            {
                var totalPages = GetPageCount(_audioApps.Count);
                if (_selectedIndex == BackPetalIndex)
                {
                    return _backArmed ? ("Ещё раз", "нажми") : ("Назад", "×2");
                }

                if (NeedsPaging(_audioApps.Count) && _selectedIndex == PageScrollPetalIndex)
                {
                    return (FormatPageCenterLabel(), $"{_currentPage + 1}/{totalPages}");
                }

                var selectedApp = GetAppAtPetalIndex(_selectedIndex);
                if (selectedApp != null)
                {
                    var vol = selectedApp.IsMuted ? "MUTE" : $"{(int)Math.Round(selectedApp.Volume * 100)}%";
                    return (Truncate(selectedApp.Name, 18), vol);
                }

                var sub = _isLoadingApps
                    ? "..."
                    : _audioApps.Count == 0
                        ? "пусто"
                        : totalPages > 1
                            ? $"{_currentPage + 1}/{totalPages}"
                            : null;
                return ("Микшер", sub);
            }

            case MenuViewMode.SettingsMenu:
            {
                var slots = _settingsService.Current.SettingsSlots;
                var totalPages = GetPageCount(slots.Count);
                if (_selectedIndex == BackPetalIndex)
                {
                    return ("Назад", null);
                }

                if (NeedsPaging(slots.Count) && _selectedIndex == PageScrollPetalIndex)
                {
                    return (FormatPageCenterLabel(), $"{_settingsPage + 1}/{totalPages}");
                }

                var itemIdx = GetItemIndexForPetal(slots.Count, _settingsPage, _selectedIndex);
                if (itemIdx >= 0 && SettingsCatalog.TryGetValue(slots[itemIdx], out var entry))
                {
                    var sub = entry.Id switch
                    {
                        "position" => _settingsService.Current.PositionMode == MenuPositionMode.Pinned ? "Закреп." : "Курсор",
                        "autostart" => !_settingsService.Current.AutostartEnabled
                            ? "Выкл"
                            : _settingsService.Current.AutostartAsAdmin
                                ? "Вкл (Адм)"
                                : "Вкл",
                        "step" => $"±{_settingsService.Current.VolumeStepPercent}%",
                        "themes" => Truncate(_theme.ActiveThemeName, 12),
                        "animations" => (_settingsService.Current.OpenCloseAnimationEnabled, _settingsService.Current.PetalHoverPopAnimationEnabled) switch
                        {
                            (true, true) => "Вкл",
                            (false, false) => "Выкл",
                            _ => "Частично"
                        },
                        "trigger" => _settingsService.Current.OpenTriggerMode switch
                        {
                            OpenTriggerMode.SinglePress => "1 клик",
                            OpenTriggerMode.DoublePress => "2 клика",
                            OpenTriggerMode.Hold => "Зажатие",
                            _ => "1 клик"
                        },
                        "update" => _updateService.Status switch
                        {
                            UpdateStatus.UpdateAvailable => _updateService.LatestRelease?.TagName ?? "Есть!",
                            UpdateStatus.Downloading => $"{_updateService.DownloadProgressPercent}%",
                            UpdateStatus.Checking => "...",
                            _ => _updateService.CurrentVersionTag
                        },
                        "layout" => "мышкой",
                        "apps_config" => $"{_settingsService.Current.LauncherApps.Count}",
                        "folder_config" => $"{_settingsService.Current.QuickFolders.Count}",
                        "links_config" => $"{_settingsService.Current.QuickLinks.Count}",
                        "input" => _settingsService.Current.InputControlMode == InputControlMode.Keyboard ? "Клавиатура" : "Энкодер",
                        _ => null
                    };
                    return (entry.Title, sub);
                }

                return ("Настройки", totalPages > 1 ? $"{_settingsPage + 1}/{totalPages}" : null);
            }

            case MenuViewMode.ThemeSettings:
            {
                var totalPages = GetPageCount(_themePacks.Count);
                if (_selectedIndex == BackPetalIndex)
                {
                    return ("Назад", null);
                }

                if (NeedsPaging(_themePacks.Count) && _selectedIndex == PageScrollPetalIndex)
                {
                    return (FormatPageCenterLabel(), $"{_themePage + 1}/{totalPages}");
                }

                var pack = GetThemePackAtPetalIndex(_selectedIndex);
                if (pack != null)
                {
                    var isActive = string.Equals(pack.Name, _theme.ActiveThemeName, StringComparison.OrdinalIgnoreCase);
                    return (Truncate(pack.Name, 16), isActive ? "активна" : "выбрать");
                }

                return ("Темы", Truncate(_theme.ActiveThemeName, 12));
            }

            case MenuViewMode.AnimationSettings:
            {
                var openOn = _settingsService.Current.OpenCloseAnimationEnabled;
                var popOn = _settingsService.Current.PetalHoverPopAnimationEnabled;
                return _selectedIndex switch
                {
                    0 => ("Появление", openOn ? "Вкл" : "Выкл"),
                    1 => ("Выдвижение", popOn ? "Вкл" : "Выкл"),
                    BackPetalIndex => ("Назад", null),
                    _ => ("Анимации", null)
                };
            }

            case MenuViewMode.TriggerModeSettings:
            {
                var cur = _settingsService.Current.OpenTriggerMode;
                return _selectedIndex switch
                {
                    0 => ("1 клик", cur == OpenTriggerMode.SinglePress ? "активно" : "сразу"),
                    1 => ("2 клика", cur == OpenTriggerMode.DoublePress ? "активно" : "1 = Mute"),
                    2 => ("Зажатие", cur == OpenTriggerMode.Hold ? "активно" : "клик = Mute"),
                    BackPetalIndex => ("Назад", null),
                    _ => ("Открытие", null)
                };
            }

            case MenuViewMode.UpdateSettings:
            {
                var autoOn = _settingsService.Current.AutoUpdateEnabled;
                if (_selectedIndex == BackPetalIndex)
                {
                    return ("Назад", null);
                }

                if (_selectedIndex == 1)
                {
                    return ("Автообновл.", autoOn ? "Вкл" : "Выкл");
                }

                return _updateService.Status switch
                {
                    UpdateStatus.Checking => ("Проверка", "..."),
                    UpdateStatus.UpToDate => ("Актуально", _updateService.CurrentVersionTag),
                    UpdateStatus.UpdateAvailable => ("Обновить", _updateService.LatestRelease?.TagName ?? "новая"),
                    UpdateStatus.Downloading => ("Загрузка", $"{_updateService.DownloadProgressPercent}%"),
                    UpdateStatus.Installing => ("Установка", "перезапуск"),
                    UpdateStatus.DevBuildSkipped => ("Dev-билд", _updateService.LatestRelease?.TagName ?? "релиз"),
                    UpdateStatus.Error => ("Ошибка", "повторить"),
                    _ => ("Проверить", _updateService.CurrentVersionTag)
                };
            }

            case MenuViewMode.LayoutMenuPicker:
            {
                var appsCount = _settingsService.Current.LauncherApps.Count;
                var foldersCount = _settingsService.Current.QuickFolders.Count;
                var linksCount = _settingsService.Current.QuickLinks.Count;
                return _selectedIndex switch
                {
                    0 => ("Главная", "8 слотов"),
                    1 => ("Настройки", "по стр."),
                    2 when appsCount > 0 => ("Приложения", $"{appsCount} шт."),
                    3 when foldersCount > 0 => ("Папки", $"{foldersCount} шт."),
                    4 when linksCount > 0 => ("Ссылки", $"{linksCount} шт."),
                    BackPetalIndex => ("Назад", null),
                    _ => ("Раскладка", null)
                };
            }

            case MenuViewMode.LayoutEditor:
            {
                var totalPages = GetEditorPageCount();
                if (_editorPickedGlobalIndex >= 0)
                {
                    return ("Выбери", "куда →");
                }

                var title = _editorTarget switch
                {
                    EditableMenuTarget.MainMenu => "Главная",
                    EditableMenuTarget.AppsLauncher => totalPages > 1 ? $"Стр. {_editorPage + 1}/{totalPages}" : "Приложения",
                    EditableMenuTarget.FoldersLauncher => totalPages > 1 ? $"Стр. {_editorPage + 1}/{totalPages}" : "Папки",
                    EditableMenuTarget.LinksLauncher => totalPages > 1 ? $"Стр. {_editorPage + 1}/{totalPages}" : "Ссылки",
                    _ => $"Стр. {_editorPage + 1}/{totalPages}"
                };
                return (title, "клик = ОК");
            }

            case MenuViewMode.AppsLauncher:
            {
                var slots = _settingsService.Current.LauncherAppSlots;
                var info = GetAppsLauncherLayoutInfo();
                if (_selectedIndex == BackPetalIndex)
                {
                    return ("Назад", null);
                }

                if (info.HasPaging && _selectedIndex == PageScrollPetalIndex)
                {
                    return (FormatPageCenterLabel(), $"{_appsLauncherPage + 1}/{info.TotalPages}");
                }

                if (_appsLauncherPage == info.AddPage && _selectedIndex == info.AddPetalIndex)
                {
                    return ("Добавить", "приложение");
                }

                var slotIdx = GetAppsLauncherSlotIndex(info, _appsLauncherPage, _selectedIndex);
                if (slotIdx >= 0 && slotIdx < slots.Count)
                {
                    var app = FindLauncherAppById(slots[slotIdx]);
                    if (app != null)
                    {
                        return (Truncate(app.Name, 16), app.RunAsAdmin ? "Адм" : "запуск");
                    }
                }

                return ("Приложения", _settingsService.Current.LauncherApps.Count == 0 ? "добавить" : null);
            }

            case MenuViewMode.AppsConfigMenu:
            {
                var apps = _settingsService.Current.LauncherApps;
                var totalItems = 1 + apps.Count;
                var totalPages = GetPageCount(totalItems);
                if (_selectedIndex == BackPetalIndex)
                {
                    return ("Назад", null);
                }

                if (NeedsPaging(totalItems) && _selectedIndex == PageScrollPetalIndex)
                {
                    return (FormatPageCenterLabel(), $"{_appsConfigPage + 1}/{totalPages}");
                }

                var itemIdx = GetItemIndexForPetal(totalItems, _appsConfigPage, _selectedIndex);
                if (itemIdx == 0)
                {
                    return ("Добавить", "окно");
                }

                if (itemIdx > 0 && itemIdx - 1 < apps.Count)
                {
                    var app = apps[itemIdx - 1];
                    return (Truncate(app.Name, 16), app.RunAsAdmin ? "Адм" : "настр.");
                }

                return ("Приложения", $"{apps.Count} шт.");
            }

            case MenuViewMode.AppEntrySettings:
            {
                var app = FindLauncherAppById(_editingAppId);
                return _selectedIndex switch
                {
                    0 => ("От админа", app?.RunAsAdmin == true ? "Да" : "Нет"),
                    1 => ("Заменить", "выбрать"),
                    2 => ("Удалить", "из колеса"),
                    BackPetalIndex => ("Назад", null),
                    _ => (Truncate(app?.Name ?? "Приложение", 14), null)
                };
            }

            case MenuViewMode.FoldersLauncher:
            {
                var slots = _settingsService.Current.QuickFolderSlots;
                var totalPages = GetPageCount(slots.Count);
                if (_selectedIndex == BackPetalIndex)
                {
                    return ("Назад", null);
                }

                if (NeedsPaging(slots.Count) && _selectedIndex == PageScrollPetalIndex)
                {
                    return (FormatPageCenterLabel(), $"{_foldersLauncherPage + 1}/{totalPages}");
                }

                var slotIdx = GetItemIndexForPetal(slots.Count, _foldersLauncherPage, _selectedIndex);
                if (slotIdx >= 0)
                {
                    var folder = FindQuickFolderById(slots[slotIdx]);
                    if (folder != null)
                    {
                        return (Truncate(folder.Name, 16), "открыть");
                    }
                }

                return ("Папки", _settingsService.Current.QuickFolders.Count == 0 ? "пусто" : null);
            }

            case MenuViewMode.FoldersConfigMenu:
            {
                var folders = _settingsService.Current.QuickFolders;
                var totalItems = 1 + folders.Count;
                var totalPages = GetPageCount(totalItems);
                if (_selectedIndex == BackPetalIndex)
                {
                    return ("Назад", null);
                }

                if (NeedsPaging(totalItems) && _selectedIndex == PageScrollPetalIndex)
                {
                    return (FormatPageCenterLabel(), $"{_foldersConfigPage + 1}/{totalPages}");
                }

                var itemIdx = GetItemIndexForPetal(totalItems, _foldersConfigPage, _selectedIndex);
                if (itemIdx == 0)
                {
                    return ("Добавить", "папку");
                }

                if (itemIdx > 0 && itemIdx - 1 < folders.Count)
                {
                    return (Truncate(folders[itemIdx - 1].Name, 16), "настр.");
                }

                return ("Папки", $"{folders.Count}");
            }

            case MenuViewMode.FolderEntrySettings:
            {
                var folder = FindQuickFolderById(_editingFolderId);
                return _selectedIndex switch
                {
                    0 => ("Заменить", "выбрать"),
                    1 => ("Удалить", "из колеса"),
                    BackPetalIndex => ("Назад", null),
                    _ => (Truncate(folder?.Name ?? "Папка", 14), null)
                };
            }

            case MenuViewMode.LinksLauncher:
            {
                var slots = _settingsService.Current.QuickLinkSlots;
                var totalPages = GetPageCount(slots.Count);
                if (_selectedIndex == BackPetalIndex)
                {
                    return ("Назад", null);
                }

                if (NeedsPaging(slots.Count) && _selectedIndex == PageScrollPetalIndex)
                {
                    return (FormatPageCenterLabel(), $"{_linksLauncherPage + 1}/{totalPages}");
                }

                var slotIdx = GetItemIndexForPetal(slots.Count, _linksLauncherPage, _selectedIndex);
                if (slotIdx >= 0)
                {
                    var link = FindQuickLinkById(slots[slotIdx]);
                    if (link != null)
                    {
                        return (Truncate(link.Name, 16), "открыть");
                    }
                }

                return ("Ссылки", _settingsService.Current.QuickLinks.Count == 0 ? "пусто" : null);
            }

            case MenuViewMode.LinksConfigMenu:
            {
                var links = _settingsService.Current.QuickLinks;
                var totalItems = 1 + links.Count;
                var totalPages = GetPageCount(totalItems);
                if (_selectedIndex == BackPetalIndex)
                {
                    return ("Назад", null);
                }

                if (NeedsPaging(totalItems) && _selectedIndex == PageScrollPetalIndex)
                {
                    return (FormatPageCenterLabel(), $"{_linksConfigPage + 1}/{totalPages}");
                }

                var itemIdx = GetItemIndexForPetal(totalItems, _linksConfigPage, _selectedIndex);
                if (itemIdx == 0)
                {
                    return ("Добавить", "сайт");
                }

                if (itemIdx > 0 && itemIdx - 1 < links.Count)
                {
                    return (Truncate(links[itemIdx - 1].Name, 16), "настр.");
                }

                return ("Ссылки", $"{links.Count}");
            }

            case MenuViewMode.LinkEntrySettings:
            {
                var link = FindQuickLinkById(_editingLinkId);
                return _selectedIndex switch
                {
                    0 => ("Изменить", "ссылку"),
                    1 => ("Удалить", "из колеса"),
                    BackPetalIndex => ("Назад", null),
                    _ => (Truncate(link?.Name ?? "Ссылка", 14), null)
                };
            }

            case MenuViewMode.MediaPlayer:
            {
                if (!_mediaSnapshot.HasSession)
                {
                    return _selectedIndex == BackPetalIndex
                        ? ("Назад", null)
                        : ("Нет трека", "открой плеер");
                }

                var trackTitle = !string.IsNullOrWhiteSpace(_mediaSnapshot.Title)
                    ? Truncate(_mediaSnapshot.Title, 14)
                    : _mediaSnapshot.SourceDisplayName;
                var trackSub = !string.IsNullOrWhiteSpace(_mediaSnapshot.Artist)
                    ? Truncate(_mediaSnapshot.Artist, 13)
                    : _mediaSnapshot.SourceDisplayName;

                return _selectedIndex switch
                {
                    0 => (_mediaSnapshot.IsPlaying ? "Пауза" : "Играть", trackTitle),
                    1 => ("Следующий", trackTitle),
                    2 => ("Громкость", _mediaSnapshot.SourceDisplayName),
                    3 when _mediaSnapshot.Duration > TimeSpan.Zero => ("Перемотка", FormatDuration(_mediaSnapshot.GetLivePosition())),
                    4 when _mediaSnapshot.SessionCount > 1 => ("Плеер", _mediaSnapshot.SourceDisplayName),
                    BackPetalIndex => ("Назад", null),
                    7 => ("Предыдущий", trackTitle),
                    _ => (trackTitle, trackSub)
                };
            }

            case MenuViewMode.PositionSettings:
            {
                var isPinned = _settingsService.Current.PositionMode == MenuPositionMode.Pinned;
                return _selectedIndex switch
                {
                    0 => ("Закрепить", isPinned ? "активно" : "выбрать"),
                    1 => ("К курсору", !isPinned ? "активно" : "включить"),
                    BackPetalIndex => ("Назад", null),
                    _ => ("Позиция", null)
                };
            }

            case MenuViewMode.PinPositionPicker:
                return _selectedIndex == 0
                    ? ("Сохранить", "закрепить")
                    : ("Отмена", "вернуть");

            case MenuViewMode.AutostartSettings:
            {
                if (_isUpdatingAutostart)
                {
                    return ("Автозапуск", "...");
                }

                var enabled = _settingsService.Current.AutostartEnabled;
                var asAdmin = _settingsService.Current.AutostartAsAdmin;
                return _selectedIndex switch
                {
                    0 => ("Автозапуск", enabled ? "Включён" : "Выключен"),
                    1 => ("От админа", asAdmin ? "Да" : "Нет"),
                    BackPetalIndex => ("Назад", null),
                    _ => ("Автозапуск", enabled ? (asAdmin ? "Вкл (Адм)" : "Вкл") : "Выкл")
                };
            }

            default:
                return (string.Empty, null);
        }
    }

    private PetalVisualSlot CreateAndAddPetalSlot(
        int index,
        bool isEmpty,
        out System.Windows.Point contentCenter)
    {
        var cfg = _theme.Config;
        var sectorAngle = 360.0 / PetalCount;
        var sweepAngle = sectorAngle - cfg.PetalGapDegrees;
        var midAngle = -90.0 + (index * sectorAngle);
        var startAngle = midAngle - (sweepAngle / 2.0);
        var endAngle = midAngle + (sweepAngle / 2.0);

        var rad = midAngle * Math.PI / 180.0;
        var unitX = Math.Cos(rad);
        var unitY = Math.Sin(rad);

        var transform = new TranslateTransform(0, 0);
        var container = new Canvas
        {
            Width = CanvasSize,
            Height = CanvasSize,
            Background = System.Windows.Media.Brushes.Transparent,
            RenderTransform = transform,
            IsHitTestVisible = false
        };

        // Optional custom drawn petal artwork layer (placed beneath SectorPath so semantic
        // red/green state overlays stay visible on top of custom petal art when needed).
        var customRotate = new RotateTransform(0.0, Center, Center);
        var customImage = new System.Windows.Controls.Image
        {
            Width = CanvasSize,
            Height = CanvasSize,
            Stretch = Stretch.Uniform,
            RenderTransform = customRotate,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false
        };
        RenderOptions.SetBitmapScalingMode(customImage, BitmapScalingMode.HighQuality);
        container.Children.Add(customImage);

        var sectorPath = new Path
        {
            Data = RadialGeometry.CreateAnnularSector(
                Center,
                cfg.PetalInnerRadius,
                cfg.PetalOuterRadius,
                startAngle,
                endAngle,
                cfg.PetalCornerRadius),
            Fill = _theme.SurfaceBrush,
            Stroke = _theme.BorderBrush,
            StrokeThickness = cfg.BorderThickness,
            StrokeLineJoin = PenLineJoin.Round,
            IsHitTestVisible = false
        };
        container.Children.Add(sectorPath);

        MenuCanvas.Children.Add(container);

        contentCenter = RadialGeometry.PolarToCartesian(
            Center,
            (cfg.PetalInnerRadius + cfg.PetalOuterRadius) / 2.0,
            midAngle);

        var slot = new PetalVisualSlot
        {
            Container = container,
            Transform = transform,
            SectorPath = sectorPath,
            CustomPetalImage = customImage,
            CustomPetalRotate = customRotate,
            MidAngleDegrees = midAngle,
            UnitX = unitX,
            UnitY = unitY,
            IsEmpty = isEmpty
        };

        _petalSlots[index] = slot;
        return slot;
    }

    private void AttachPetalSlotContent(
        int index,
        bool isEmpty,
        Action<Canvas, System.Windows.Point, Action<Action<bool, SolidColorBrush>>> buildContent)
    {
        var slot = CreateAndAddPetalSlot(index, isEmpty, out var contentCenter);
        Action<bool, SolidColorBrush>? styleUpdater = null;
        buildContent(slot.Container, contentCenter, updater => styleUpdater = updater);

        _petalSlots[index] = new PetalVisualSlot
        {
            Container = slot.Container,
            Transform = slot.Transform,
            SectorPath = slot.SectorPath,
            CustomPetalImage = slot.CustomPetalImage,
            CustomPetalRotate = slot.CustomPetalRotate,
            MidAngleDegrees = slot.MidAngleDegrees,
            UnitX = slot.UnitX,
            UnitY = slot.UnitY,
            IsEmpty = slot.IsEmpty,
            ApplyStyle = styleUpdater
        };
    }

    private void BuildMainMenu()
    {
        for (var i = 0; i < PetalCount; i++)
        {
            var index = i;
            var action = GetMainMenuSlotAction(index);
            var isEmpty = string.IsNullOrEmpty(action);

            AttachPetalSlotContent(index, isEmpty, (container, center, registerStyle) =>
            {
                if (action == "mixer")
                {
                    AttachIconSlot(container, center, "mixer", 24.0, registerStyle);
                }
                else if (action == "apps")
                {
                    AttachIconSlot(container, center, "apps", 22.0, registerStyle);
                }
                else if (action == "folder")
                {
                    AttachIconSlot(container, center, "folder", 22.0, registerStyle);
                }
                else if (action == "links")
                {
                    AttachIconSlot(container, center, "links", 22.0, registerStyle);
                }
                else if (action == "media")
                {
                    AttachIconSlot(container, center, "media", 22.0, registerStyle);
                }
                else if (action == "exit")
                {
                    AttachIconSlot(container, center, "exit", 22.0, registerStyle);
                }
                else if (action == "settings")
                {
                    AttachIconSlot(container, center, "settings", 22.0, registerStyle);
                }
                else
                {
                    var customSlotKey = $"petal_{index + 1}";
                    if (_icons.HasCustomImage(customSlotKey))
                    {
                        AttachIconSlot(container, center, customSlotKey, 22.0, registerStyle);
                    }
                    else
                    {
                        var label = CreateCenteredText((index + 1).ToString(), _theme.MutedTextBrush, 13, FontWeights.SemiBold, 28);
                        PlaceCenteredIn(container, label, center, 28, 20);
                        registerStyle((isSelected, fg) =>
                        {
                            label.Foreground = fg;
                            label.FontWeight = isSelected ? FontWeights.Bold : FontWeights.SemiBold;
                        });
                    }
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


    private void AttachPageScrollPetal(
        Canvas container,
        System.Windows.Point center,
        int currentPage,
        int totalPages,
        Action<Action<bool, SolidColorBrush>> registerStyle)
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
            Text = $"{currentPage + 1}/{totalPages}",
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
            arrowBlock.Text = FormatPageArrowGlyph(isSelected, currentPage, totalPages);
            arrowBlock.Foreground = fg;
            pageBlock.Foreground = fg;
        });
    }


    private void BuildCenterCircle()
    {
        var centerR = _theme.Config.CenterCircleRadius;
        var diameter = centerR * 2.0;

        _centerScale = new ScaleTransform(1.0, 1.0, Center, Center);
        _centerContainer = new Canvas
        {
            Width = CanvasSize,
            Height = CanvasSize,
            Background = System.Windows.Media.Brushes.Transparent,
            RenderTransform = _centerScale,
            IsHitTestVisible = false
        };
        System.Windows.Controls.Panel.SetZIndex(_centerContainer, 5);

        if (_theme.CustomCenterImage != null)
        {
            var customCenter = new System.Windows.Controls.Image
            {
                Source = _theme.CustomCenterImage,
                Width = diameter,
                Height = diameter,
                Stretch = Stretch.Uniform,
                IsHitTestVisible = false
            };
            RenderOptions.SetBitmapScalingMode(customCenter, BitmapScalingMode.HighQuality);
            Canvas.SetLeft(customCenter, Center - centerR);
            Canvas.SetTop(customCenter, Center - centerR);
            _centerContainer.Children.Add(customCenter);
        }
        else
        {
            var centerCircle = new Ellipse
            {
                Width = diameter,
                Height = diameter,
                Fill = _theme.CenterSurfaceBrush,
                Stroke = _theme.BorderBrush,
                StrokeThickness = _theme.Config.BorderThickness,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(centerCircle, Center - centerR);
            Canvas.SetTop(centerCircle, Center - centerR);
            _centerContainer.Children.Add(centerCircle);
        }

        AttachMediaCoverArtToCenter(centerR, diameter);

        var centerGrid = new Grid
        {
            Width = diameter,
            Height = diameter,
            IsHitTestVisible = false
        };
        Canvas.SetLeft(centerGrid, Center - centerR);
        Canvas.SetTop(centerGrid, Center - centerR);

        var textMaxWidth = diameter - 10.0;
        var stack = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Vertical,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = System.Windows.VerticalAlignment.Center,
            MaxWidth = textMaxWidth
        };

        _centerTitleBlock = new TextBlock
        {
            Foreground = _theme.TextBrush,
            FontFamily = _theme.UiFont,
            FontSize = _theme.Config.CenterTitleFontSize,
            FontWeight = FontWeights.Medium,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = _theme.Config.CenterTitleFontSize + 2.5,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            MaxWidth = textMaxWidth
        };

        _centerSubtitleBlock = new TextBlock
        {
            Foreground = _theme.ActiveSurfaceBrush,
            FontFamily = _theme.UiFont,
            FontSize = _theme.Config.CenterSubtitleFontSize,
            FontWeight = FontWeights.Medium,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 0),
            MaxWidth = textMaxWidth
        };
        Typography.SetNumeralAlignment(_centerSubtitleBlock, FontNumeralAlignment.Tabular);

        stack.Children.Add(_centerTitleBlock);
        stack.Children.Add(_centerSubtitleBlock);
        centerGrid.Children.Add(stack);
        _centerContainer.Children.Add(centerGrid);
        MenuCanvas.Children.Add(_centerContainer);
    }

    private void AttachIconSlot(
        Canvas container,
        System.Windows.Point center,
        string iconName,
        double size,
        Action<Action<bool, SolidColorBrush>> registerStyle)
    {
        var iconElement = _icons.GetIcon(iconName, _theme.TextBrush, size);
        var host = new ContentControl
        {
            Content = iconElement,
            HorizontalContentAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalContentAlignment = System.Windows.VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        PlaceCenteredIn(container, host, center, size, size);
        registerStyle((_, fg) => IconProvider.RecolorIcon(iconElement, fg));
    }

    private static StackPanel CreateCenteredStack(params UIElement[] children)
    {
        var panel = new StackPanel
        {
            Orientation = System.Windows.Controls.Orientation.Vertical,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = System.Windows.VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        foreach (var child in children)
        {
            panel.Children.Add(child);
        }
        return panel;
    }

    private TextBlock CreateCenteredText(
        string text,
        SolidColorBrush fg,
        double fontSize,
        FontWeight weight,
        double width)
    {
        return new TextBlock
        {
            Text = text,
            Foreground = fg,
            FontFamily = _theme.UiFont,
            FontSize = fontSize,
            FontWeight = weight,
            IsHitTestVisible = false,
            TextAlignment = TextAlignment.Center,
            Width = width,
            Height = 20
        };
    }

    private static void PlaceCenteredIn(
        Canvas parent,
        FrameworkElement element,
        System.Windows.Point center,
        double width,
        double height)
    {
        element.Width = width;
        element.Height = height;
        Canvas.SetLeft(element, center.X - (width / 2.0));
        Canvas.SetTop(element, center.Y - (height / 2.0));
        parent.Children.Add(element);
    }

    private static string Truncate(string value, int maxLen)
    {
        if (string.IsNullOrEmpty(value) || value.Length <= maxLen)
        {
            return value;
        }

        return value.Substring(0, maxLen - 1) + "…";
    }
}
