using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SoundScrollHub.Settings;
using SoundScrollHub.UI;

namespace SoundScrollHub.Launch;

public sealed record FetchedSiteMetadata(
    string NormalizedUrl,
    string SuggestedDomainName,
    string? PageTitle,
    byte[]? IconBytes,
    string IconExtension,
    ImageSource? IconPreview);

/// <summary>
/// Handles website URL normalization, background title &amp; favicon fetching,
/// local favicon caching in %AppData%\SoundScrollHub\favicons, and launching links.
/// </summary>
public static class WebLinkService
{
    private const int MaxHtmlBytes = 131_072; // 128 KB is plenty for <head>
    private const int MaxIconBytes = 2 * 1024 * 1024; // 2 MB cap

    private static readonly HttpClient Http = CreateHttpClient();

    private static readonly Regex TitleRegex = new(
        @"<title[^>]*>(.*?)</title>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

    private static readonly Regex MetaTagRegex = new(
        @"<meta\s+[^>]*>",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex LinkTagRegex = new(
        @"<link\s+[^>]*>",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex AttrRegex = new(
        @"([a-zA-Z\-:]+)\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>]+))",
        RegexOptions.Compiled);

    private static readonly ConcurrentDictionary<string, ImageSource?> IconCache =
        new(StringComparer.OrdinalIgnoreCase);

    public static string FaviconsDirectory
    {
        get
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return Path.Combine(appData, "SoundScrollHub", "favicons");
        }
    }

    public static string? NormalizeUrl(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var trimmed = raw.Trim();
        if (!trimmed.Contains("://", StringComparison.Ordinal))
        {
            trimmed = "https://" + trimmed;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            return null;
        }

        if (uri.Scheme is not ("http" or "https"))
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(uri.Host) || !uri.Host.Contains('.'))
        {
            // Allow localhost explicitly
            if (!string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
        }

        return uri.AbsoluteUri;
    }

    public static string GetSuggestedNameFromUrl(string? rawOrNormalized)
    {
        var normalized = NormalizeUrl(rawOrNormalized);
        if (normalized == null || !Uri.TryCreate(normalized, UriKind.Absolute, out var uri))
        {
            return string.Empty;
        }

        var host = uri.Host;
        foreach (var prefix in new[] { "www.", "m.", "mobile." })
        {
            if (host.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                host = host.Substring(prefix.Length);
                break;
            }
        }

        return host;
    }

    public static async Task<FetchedSiteMetadata?> FetchSiteMetadataAsync(
        string rawUrl,
        CancellationToken cancellationToken)
    {
        var normalized = NormalizeUrl(rawUrl);
        if (normalized == null || !Uri.TryCreate(normalized, UriKind.Absolute, out var initialUri))
        {
            return null;
        }

        var domainName = GetSuggestedNameFromUrl(normalized);
        string? pageTitle = null;
        var iconCandidates = new List<string>();
        var finalBaseUri = initialUri;

        // 1. Fetch HTML head chunk to extract <title>, og:site_name, and <link rel="icon"> tags
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, initialUri);
            using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            if (resp.RequestMessage?.RequestUri != null)
            {
                finalBaseUri = resp.RequestMessage.RequestUri;
            }

            if (resp.IsSuccessStatusCode)
            {
                var contentType = resp.Content.Headers.ContentType?.MediaType ?? string.Empty;
                if (string.IsNullOrEmpty(contentType) || contentType.Contains("html", StringComparison.OrdinalIgnoreCase))
                {
                    var html = await ReadLimitedTextAsync(resp, MaxHtmlBytes, cancellationToken).ConfigureAwait(false);
                    pageTitle = ExtractSiteTitle(html);
                    iconCandidates.AddRange(ExtractFaviconUrls(html, finalBaseUri));
                }
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Continue — fallback favicon services can still succeed.
        }

        // 2. Append fallback favicon URLs (site root /favicon.ico + icon resolvers)
        var rootFavicon = $"{finalBaseUri.Scheme}://{finalBaseUri.Authority}/favicon.ico";
        AddUnique(iconCandidates, rootFavicon);
        AddUnique(iconCandidates, $"https://www.google.com/s2/favicons?domain={Uri.EscapeDataString(finalBaseUri.Host)}&sz=64");
        AddUnique(iconCandidates, $"https://icons.duckduckgo.com/ip3/{Uri.EscapeDataString(finalBaseUri.Host)}.ico");

        byte[]? iconBytes = null;
        string iconExt = ".png";
        ImageSource? iconPreview = null;

        foreach (var candidateUrl in iconCandidates)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var downloaded = await TryDownloadAndDecodeIconAsync(candidateUrl, cancellationToken).ConfigureAwait(false);
            if (downloaded != null)
            {
                iconBytes = downloaded.Value.Bytes;
                iconExt = downloaded.Value.Extension;
                iconPreview = downloaded.Value.Image;
                break;
            }
        }

        return new FetchedSiteMetadata(
            normalized,
            domainName,
            pageTitle,
            iconBytes,
            iconExt,
            iconPreview);
    }

    public static string? SaveFavicon(string linkId, byte[] iconBytes, string extension)
    {
        if (string.IsNullOrWhiteSpace(linkId) || iconBytes.Length == 0)
        {
            return null;
        }

        try
        {
            Directory.CreateDirectory(FaviconsDirectory);

            // Clean up any older icon file with a different extension for this link
            foreach (var existing in Directory.GetFiles(FaviconsDirectory, $"{linkId}.*"))
            {
                try
                {
                    File.Delete(existing);
                    IconCache.TryRemove(existing, out _);
                }
                catch
                {
                    // Ignore cleanup errors.
                }
            }

            var safeExt = extension.StartsWith('.') ? extension.ToLowerInvariant() : "." + extension.ToLowerInvariant();
            if (safeExt is not (".png" or ".ico" or ".jpg" or ".jpeg" or ".gif" or ".bmp" or ".webp"))
            {
                safeExt = ".png";
            }

            var path = Path.Combine(FaviconsDirectory, $"{linkId}{safeExt}");
            File.WriteAllBytes(path, iconBytes);
            IconCache.TryRemove(path, out _);
            return path;
        }
        catch
        {
            return null;
        }
    }

    public static void DeleteFavicon(QuickLinkEntry link)
    {
        if (string.IsNullOrWhiteSpace(link.IconPath))
        {
            return;
        }

        try
        {
            IconCache.TryRemove(link.IconPath, out _);
            if (File.Exists(link.IconPath))
            {
                File.Delete(link.IconPath);
            }
        }
        catch
        {
            // Ignore cleanup errors.
        }
    }

    public static ImageSource? GetLinkIcon(QuickLinkEntry? link)
    {
        if (link == null || string.IsNullOrWhiteSpace(link.IconPath))
        {
            return null;
        }

        return IconCache.GetOrAdd(link.IconPath, static path => ThemeManager.LoadImageUnblocked(path));
    }

    public static bool OpenLink(string? rawUrl)
    {
        var normalized = NormalizeUrl(rawUrl);
        if (normalized == null)
        {
            return false;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = normalized,
                UseShellExecute = true
            });
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static async Task<(byte[] Bytes, string Extension, ImageSource Image)?> TryDownloadAndDecodeIconAsync(
        string url,
        CancellationToken cancellationToken)
    {
        try
        {
            using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return null;
            }

            var mediaType = resp.Content.Headers.ContentType?.MediaType ?? string.Empty;
            if (mediaType.Contains("svg", StringComparison.OrdinalIgnoreCase) ||
                mediaType.Contains("html", StringComparison.OrdinalIgnoreCase) ||
                mediaType.Contains("text/", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (resp.Content.Headers.ContentLength is > MaxIconBytes)
            {
                return null;
            }

            var bytes = await ReadLimitedBytesAsync(resp, MaxIconBytes, cancellationToken).ConfigureAwait(false);
            if (bytes == null || bytes.Length < 16)
            {
                return null;
            }

            var decoded = DecodeImageBytes(bytes);
            if (decoded == null)
            {
                return null;
            }

            var ext = DetectImageExtension(bytes, mediaType, url);
            return (bytes, ext, decoded);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private static ImageSource? DecodeImageBytes(byte[] bytes)
    {
        try
        {
            using var ms = new MemoryStream(bytes);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            if (bmp.PixelWidth <= 0 || bmp.PixelHeight <= 0)
            {
                return null;
            }
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    private static string DetectImageExtension(byte[] bytes, string mediaType, string url)
    {
        if (bytes.Length >= 8 &&
            bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
        {
            return ".png";
        }
        if (bytes.Length >= 4 &&
            bytes[0] == 0x00 && bytes[1] == 0x00 && bytes[2] == 0x01 && bytes[3] == 0x00)
        {
            return ".ico";
        }
        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
        {
            return ".jpg";
        }
        if (bytes.Length >= 3 && bytes[0] == 0x47 && bytes[1] == 0x49 && bytes[2] == 0x46)
        {
            return ".gif";
        }

        if (mediaType.Contains("icon", StringComparison.OrdinalIgnoreCase) ||
            url.EndsWith(".ico", StringComparison.OrdinalIgnoreCase))
        {
            return ".ico";
        }
        if (mediaType.Contains("jpeg", StringComparison.OrdinalIgnoreCase) ||
            mediaType.Contains("jpg", StringComparison.OrdinalIgnoreCase))
        {
            return ".jpg";
        }

        return ".png";
    }

    private static string? ExtractSiteTitle(string html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return null;
        }

        // Prefer og:site_name for crisp short brand names (e.g. "GitHub", "YouTube")
        string? ogSiteName = null;
        foreach (Match meta in MetaTagRegex.Matches(html))
        {
            var attrs = ParseAttributes(meta.Value);
            if (attrs.TryGetValue("property", out var prop) &&
                string.Equals(prop, "og:site_name", StringComparison.OrdinalIgnoreCase) &&
                attrs.TryGetValue("content", out var content) &&
                !string.IsNullOrWhiteSpace(content))
            {
                ogSiteName = CleanTitle(content);
                break;
            }
        }

        string? titleTag = null;
        var titleMatch = TitleRegex.Match(html);
        if (titleMatch.Success)
        {
            titleTag = CleanTitle(titleMatch.Groups[1].Value);
        }

        if (!string.IsNullOrWhiteSpace(titleTag))
        {
            // Keep short titles intact; if long (e.g. "YouTube - Watch videos..."), prefer og:site_name or first segment.
            if (titleTag.Length <= 28)
            {
                return titleTag;
            }

            if (!string.IsNullOrWhiteSpace(ogSiteName) && ogSiteName.Length <= 28)
            {
                return ogSiteName;
            }

            foreach (var sep in new[] { " — ", " – ", " - ", " | ", " :: " })
            {
                var idx = titleTag.IndexOf(sep, StringComparison.Ordinal);
                if (idx >= 2 && idx <= 28)
                {
                    return titleTag.Substring(0, idx).Trim();
                }
            }

            return titleTag.Substring(0, 28).Trim();
        }

        return ogSiteName;
    }

    private static string? CleanTitle(string raw)
    {
        var decoded = WebUtility.HtmlDecode(raw);
        var collapsed = Regex.Replace(decoded, @"\s+", " ").Trim();
        return string.IsNullOrWhiteSpace(collapsed) ? null : collapsed;
    }

    private static List<string> ExtractFaviconUrls(string html, Uri baseUri)
    {
        var scored = new List<(int Priority, string Url)>();

        foreach (Match link in LinkTagRegex.Matches(html))
        {
            var attrs = ParseAttributes(link.Value);
            if (!attrs.TryGetValue("rel", out var rel) || !attrs.TryGetValue("href", out var href))
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(href) || href.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var relLower = rel.ToLowerInvariant();
            if (!relLower.Contains("icon", StringComparison.Ordinal) ||
                relLower.Contains("mask-icon", StringComparison.Ordinal))
            {
                continue;
            }

            // Skip SVG favicons because WPF BitmapImage does not decode SVG natively
            if (attrs.TryGetValue("type", out var type) &&
                type.Contains("svg", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!Uri.TryCreate(baseUri, href.Trim(), out var resolved) ||
                resolved.Scheme is not ("http" or "https"))
            {
                continue;
            }

            if (resolved.AbsolutePath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // Prefer crisp PNG/apple-touch-icon ~32-180px over tiny 16x16 icons
            var priority = 10;
            if (relLower.Contains("apple-touch-icon", StringComparison.Ordinal))
            {
                priority = 30;
            }
            else if (resolved.AbsolutePath.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            {
                priority = 25;
            }
            else if (relLower.Contains("shortcut", StringComparison.Ordinal))
            {
                priority = 20;
            }

            scored.Add((priority, resolved.AbsoluteUri));
        }

        return scored
            .OrderByDescending(x => x.Priority)
            .Select(x => x.Url)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static Dictionary<string, string> ParseAttributes(string tag)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match m in AttrRegex.Matches(tag))
        {
            var key = m.Groups[1].Value;
            var val = m.Groups[2].Success ? m.Groups[2].Value
                : m.Groups[3].Success ? m.Groups[3].Value
                : m.Groups[4].Value;
            dict[key] = val;
        }
        return dict;
    }

    private static void AddUnique(List<string> list, string url)
    {
        if (!list.Any(x => string.Equals(x, url, StringComparison.OrdinalIgnoreCase)))
        {
            list.Add(url);
        }
    }

    private static async Task<string> ReadLimitedTextAsync(
        HttpResponseMessage resp,
        int maxBytes,
        CancellationToken cancellationToken)
    {
        var bytes = await ReadLimitedBytesAsync(resp, maxBytes, cancellationToken).ConfigureAwait(false);
        if (bytes == null || bytes.Length == 0)
        {
            return string.Empty;
        }

        var charset = resp.Content.Headers.ContentType?.CharSet;
        if (!string.IsNullOrWhiteSpace(charset))
        {
            try
            {
                return Encoding.GetEncoding(charset.Trim('"')).GetString(bytes);
            }
            catch
            {
                // Fall back to UTF-8.
            }
        }

        return Encoding.UTF8.GetString(bytes);
    }

    private static async Task<byte[]?> ReadLimitedBytesAsync(
        HttpResponseMessage resp,
        int maxBytes,
        CancellationToken cancellationToken)
    {
        await using var stream = await resp.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var ms = new MemoryStream();
        var buffer = new byte[16_384];
        var total = 0;

        while (total < maxBytes)
        {
            var toRead = Math.Min(buffer.Length, maxBytes - total);
            var read = await stream.ReadAsync(buffer.AsMemory(0, toRead), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            ms.Write(buffer, 0, read);
            total += read;
        }

        return ms.ToArray();
    }

    private static HttpClient CreateHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = true,
            ConnectTimeout = TimeSpan.FromSeconds(5),
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            UseProxy = true,
            Proxy = WebRequest.GetSystemWebProxy()
        };
        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(8)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Safari/537.36");
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("ru,en;q=0.8");
        return client;
    }
}
