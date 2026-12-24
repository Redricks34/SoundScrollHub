using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using SoundScrollHub.Launch;
using SoundScrollHub.Settings;

namespace SoundScrollHub.UI;

public partial class LinkEditorWindow : Window
{
    private readonly DispatcherTimer _fetchDebounceTimer;
    private CancellationTokenSource? _fetchCts;
    private bool _suppressNameChange;
    private bool _nameManuallyEdited;
    private string? _lastFetchedUrl;
    private string? _fetchedSiteTitle;
    private byte[]? _fetchedIconBytes;
    private string _fetchedIconExt = ".png";

    public string ResultUrl { get; private set; } = string.Empty;
    public string ResultName { get; private set; } = string.Empty;
    public byte[]? ResultIconBytes => _fetchedIconBytes;
    public string ResultIconExtension => _fetchedIconExt;
    public bool KeepExistingIcon { get; private set; }

    public LinkEditorWindow(
        string title = "Добавить ссылку",
        QuickLinkEntry? existing = null)
    {
        InitializeComponent();
        HeaderTitleText.Text = title;

        _fetchDebounceTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(300)
        };
        _fetchDebounceTimer.Tick += (_, _) =>
        {
            _fetchDebounceTimer.Stop();
            StartMetadataFetch(UrlBox.Text);
        };

        if (existing != null)
        {
            SaveBtn.Content = "Сохранить";
            KeepExistingIcon = true;
            _nameManuallyEdited = !string.IsNullOrWhiteSpace(existing.Name);
            _lastFetchedUrl = WebLinkService.NormalizeUrl(existing.Url);

            UrlBox.Text = existing.Url;
            SetNameSilently(existing.Name);

            var existingIcon = WebLinkService.GetLinkIcon(existing);
            if (existingIcon != null)
            {
                ShowFaviconPreview(existingIcon);
            }

            StatusText.Text = "Измените ссылку или название";
            UpdateSaveButtonState();
        }

        Loaded += (_, _) =>
        {
            UrlBox.Focus();
            if (!string.IsNullOrEmpty(UrlBox.Text))
            {
                UrlBox.SelectAll();
            }
        };

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                CancelAndClose();
            }
            else if (e.Key == Key.Enter && SaveBtn.IsEnabled)
            {
                SaveAndClose();
            }
        };

        Closed += (_, _) =>
        {
            _fetchDebounceTimer.Stop();
            CancelPendingFetch();
        };
    }

    private void UrlBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        var raw = UrlBox.Text;
        UrlPlaceholder.Visibility = string.IsNullOrEmpty(raw) ? Visibility.Visible : Visibility.Collapsed;

        var normalized = WebLinkService.NormalizeUrl(raw);
        UpdateSaveButtonState();

        if (normalized == null)
        {
            _fetchDebounceTimer.Stop();
            CancelPendingFetch();
            _lastFetchedUrl = null;
            _fetchedSiteTitle = null;
            _fetchedIconBytes = null;
            KeepExistingIcon = false;
            HideFaviconPreview();

            if (!_nameManuallyEdited)
            {
                SetNameSilently(string.Empty);
            }

            StatusText.Text = string.IsNullOrWhiteSpace(raw)
                ? "Вставьте ссылку — название и иконка загрузятся автоматически"
                : "Введите корректный адрес сайта";
            return;
        }

        // Immediately pre-fill a clean domain name as soon as a URL is entered/pasted.
        if (!_nameManuallyEdited)
        {
            var suggestedDomain = WebLinkService.GetSuggestedNameFromUrl(normalized);
            SetNameSilently(suggestedDomain);
        }

        if (!string.Equals(normalized, _lastFetchedUrl, StringComparison.OrdinalIgnoreCase))
        {
            KeepExistingIcon = false;
            _fetchedSiteTitle = null;
            _fetchedIconBytes = null;
            StatusText.Text = "Загрузка названия и иконки…";

            _fetchDebounceTimer.Stop();
            _fetchDebounceTimer.Start();
        }
    }

    private void NameBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        NamePlaceholder.Visibility = string.IsNullOrEmpty(NameBox.Text) ? Visibility.Visible : Visibility.Collapsed;
        if (_suppressNameChange)
        {
            return;
        }

        // Clearing the name re-enables automatic site title filling.
        _nameManuallyEdited = !string.IsNullOrWhiteSpace(NameBox.Text);
    }

    private void StartMetadataFetch(string rawUrl)
    {
        var normalized = WebLinkService.NormalizeUrl(rawUrl);
        if (normalized == null)
        {
            return;
        }

        CancelPendingFetch();
        _fetchCts = new CancellationTokenSource();
        var token = _fetchCts.Token;
        _lastFetchedUrl = normalized;

        StatusText.Text = "Загрузка названия и иконки…";

        _ = Task.Run(async () =>
        {
            try
            {
                var meta = await WebLinkService.FetchSiteMetadataAsync(normalized, token).ConfigureAwait(false);
                if (token.IsCancellationRequested || meta == null)
                {
                    return;
                }

                await Dispatcher.BeginInvoke(() =>
                {
                    if (token.IsCancellationRequested ||
                        !string.Equals(WebLinkService.NormalizeUrl(UrlBox.Text), normalized, StringComparison.OrdinalIgnoreCase))
                    {
                        return;
                    }

                    _fetchedSiteTitle = meta.PageTitle;
                    _fetchedIconBytes = meta.IconBytes;
                    _fetchedIconExt = meta.IconExtension;
                    KeepExistingIcon = false;

                    if (meta.IconPreview != null)
                    {
                        ShowFaviconPreview(meta.IconPreview);
                    }
                    else
                    {
                        HideFaviconPreview();
                    }

                    if (!_nameManuallyEdited)
                    {
                        SetNameSilently(!string.IsNullOrWhiteSpace(meta.PageTitle)
                            ? meta.PageTitle
                            : meta.SuggestedDomainName);
                    }

                    if (meta.IconPreview != null && !string.IsNullOrWhiteSpace(meta.PageTitle))
                    {
                        StatusText.Text = $"Найдено: {meta.SuggestedDomainName}";
                    }
                    else if (meta.IconPreview != null)
                    {
                        StatusText.Text = $"Иконка загружена ({meta.SuggestedDomainName})";
                    }
                    else if (!string.IsNullOrWhiteSpace(meta.PageTitle))
                    {
                        StatusText.Text = $"Название загружено ({meta.SuggestedDomainName})";
                    }
                    else
                    {
                        StatusText.Text = $"Не удалось загрузить иконку — используется {meta.SuggestedDomainName}";
                    }
                });
            }
            catch (OperationCanceledException)
            {
                // Ignored — superseded by newer URL edit.
            }
        }, token);
    }

    private void SetNameSilently(string value)
    {
        _suppressNameChange = true;
        NameBox.Text = value;
        NamePlaceholder.Visibility = string.IsNullOrEmpty(value) ? Visibility.Visible : Visibility.Collapsed;
        _suppressNameChange = false;
    }

    private void ShowFaviconPreview(ImageSource image)
    {
        FaviconPreviewImage.Source = image;
        FaviconPreviewImage.Visibility = Visibility.Visible;
        FaviconPlaceholderIcon.Visibility = Visibility.Collapsed;
    }

    private void HideFaviconPreview()
    {
        FaviconPreviewImage.Source = null;
        FaviconPreviewImage.Visibility = Visibility.Collapsed;
        FaviconPlaceholderIcon.Visibility = Visibility.Visible;
    }

    private void UpdateSaveButtonState()
    {
        SaveBtn.IsEnabled = WebLinkService.NormalizeUrl(UrlBox.Text) != null;
    }

    private void CancelPendingFetch()
    {
        if (_fetchCts != null)
        {
            try
            {
                _fetchCts.Cancel();
                _fetchCts.Dispose();
            }
            catch
            {
                // Ignore disposal races.
            }
            _fetchCts = null;
        }
    }

    private void SaveBtn_Click(object sender, RoutedEventArgs e)
    {
        SaveAndClose();
    }

    private void CancelBtn_Click(object sender, RoutedEventArgs e)
    {
        CancelAndClose();
    }

    private void SaveAndClose()
    {
        var normalized = WebLinkService.NormalizeUrl(UrlBox.Text);
        if (normalized == null)
        {
            StatusText.Text = "Введите корректный адрес сайта";
            return;
        }

        var manualName = NameBox.Text.Trim();
        ResultUrl = normalized;
        ResultName = !string.IsNullOrEmpty(manualName)
            ? manualName
            : !string.IsNullOrWhiteSpace(_fetchedSiteTitle)
                ? _fetchedSiteTitle
                : WebLinkService.GetSuggestedNameFromUrl(normalized);

        DialogResult = true;
        Close();
    }

    private void CancelAndClose()
    {
        DialogResult = false;
        Close();
    }
}
