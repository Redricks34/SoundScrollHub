using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using SoundScrollHub.Launch;

namespace SoundScrollHub.UI;

public partial class AppPickerWindow : Window
{
    private List<DiscoveredApp> _allApps = new();

    public string? SelectedName { get; private set; }
    public string? SelectedTargetPath { get; private set; }
    public string? SelectedIconPath { get; private set; }

    public AppPickerWindow(string title = "Выбрать приложение")
    {
        InitializeComponent();
        HeaderTitleText.Text = title;

        Loaded += async (_, _) =>
        {
            SearchBox.Focus();
            await LoadAppsAsync();
        };

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                DialogResult = false;
                Close();
            }
        };
    }

    private async Task LoadAppsAsync()
    {
        StatusOverlayText.Text = "Поиск установленных приложений...";
        StatusOverlayText.Visibility = Visibility.Visible;

        var discovered = await Task.Run(AppLauncherService.ScanInstalledApps);
        _allApps = discovered;
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        var query = SearchBox.Text.Trim();
        SearchPlaceholder.Visibility = string.IsNullOrEmpty(query) ? Visibility.Visible : Visibility.Collapsed;

        var filtered = string.IsNullOrEmpty(query)
            ? _allApps
            : _allApps.Where(a =>
                a.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                a.TargetPath.Contains(query, StringComparison.OrdinalIgnoreCase))
              .ToList();

        AppsListBox.ItemsSource = filtered;

        if (filtered.Count == 0)
        {
            StatusOverlayText.Text = string.IsNullOrEmpty(query)
                ? "Приложения не найдены — выбери .exe вручную"
                : "Ничего не найдено";
            StatusOverlayText.Visibility = Visibility.Visible;
        }
        else
        {
            StatusOverlayText.Visibility = Visibility.Collapsed;
        }

        CountText.Text = $"Найдено: {filtered.Count} • кликни, чтобы выбрать";
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        ApplyFilter();
    }

    private void AppItem_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBoxItem item && item.DataContext is DiscoveredApp app)
        {
            SelectedName = app.Name;
            SelectedTargetPath = app.TargetPath;
            SelectedIconPath = app.IconPath;
            DialogResult = true;
            Close();
        }
    }

    private void BrowseExeBtn_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Выбрать приложение или ярлык",
            Filter = "Приложения и ярлыки (*.exe;*.lnk;*.url)|*.exe;*.lnk;*.url|Все файлы (*.*)|*.*",
            CheckFileExists = true,
            DereferenceLinks = false
        };

        if (dialog.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(dialog.FileName))
        {
            SelectedTargetPath = dialog.FileName;
            SelectedIconPath = dialog.FileName;
            SelectedName = Path.GetFileNameWithoutExtension(dialog.FileName);
            DialogResult = true;
            Close();
        }
    }

    private void CancelBtn_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
