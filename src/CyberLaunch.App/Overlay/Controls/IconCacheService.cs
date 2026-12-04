using System.Collections.Concurrent;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CyberLaunch.Core.Config;
using CyberLaunch.Core.Diagnostics;
using CyberLaunch.Core.Platform;

namespace CyberLaunch.App.Overlay.Controls;

/// <summary>
/// Thread-safe cache of frozen <see cref="BitmapSource"/> icons keyed by (target, iconPath).
/// </summary>
public sealed class IconCacheService
{
    private const int MaxCacheEntries = 256;

    private readonly IIconExtractor? _iconExtractor;
    private readonly ILogger? _logger;
    private readonly ConcurrentDictionary<IconKey, BitmapSource?> _cache = new();

    public IconCacheService(IIconExtractor? iconExtractor, ILogger? logger = null)
    {
        _iconExtractor = iconExtractor;
        _logger = logger;
    }

    public ImageSource? ResolveIcon(SliceItem? item)
    {
        if (item is null || item.ActionType == ActionType.Empty)
        {
            return null;
        }

        var hasCustomIcon = !string.IsNullOrWhiteSpace(item.IconPath);
        if (!hasCustomIcon && item.ActionType is ActionType.SystemCommand or ActionType.Submenu or ActionType.SendShortcut or ActionType.OpenUrl)
        {
            return null;
        }

        var target = item.Target?.Trim() ?? string.Empty;
        var iconPath = item.IconPath?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(target) && string.IsNullOrEmpty(iconPath))
        {
            return null;
        }

        if (_cache.Count > MaxCacheEntries)
        {
            _cache.Clear();
        }

        var key = new IconKey(target, iconPath);
        return _cache.GetOrAdd(key, k => LoadIcon(k.Target, k.IconPath, item.ActionType));
    }

    public void Clear() => _cache.Clear();

    private BitmapSource? LoadIcon(string target, string iconPath, ActionType actionType)
    {
        if (!string.IsNullOrEmpty(iconPath))
        {
            var custom = LoadCustomImageFile(iconPath);
            if (custom is not null)
            {
                return custom;
            }
        }

        if (actionType is ActionType.LaunchApp or ActionType.OpenFolder && !string.IsNullOrEmpty(target))
        {
            return ExtractViaPlatform(target);
        }

        return null;
    }

    private BitmapSource? LoadCustomImageFile(string iconPath)
    {
        try
        {
            var expanded = Environment.ExpandEnvironmentVariables(iconPath);
            if (!File.Exists(expanded))
            {
                return null;
            }

            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = new Uri(Path.GetFullPath(expanded), UriKind.Absolute);
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 64;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch (Exception ex)
        {
            _logger?.Warn($"Failed to load custom icon '{iconPath}': {ex.Message}");
            return null;
        }
    }

    private BitmapSource? ExtractViaPlatform(string target)
    {
        if (_iconExtractor is null)
        {
            return null;
        }

        try
        {
            var data = _iconExtractor.ExtractIcon(target, 48);
            if (data is null ||
                data.Width <= 0 ||
                data.Height <= 0 ||
                data.Stride <= 0 ||
                data.Bgra32Pixels is null ||
                data.Bgra32Pixels.Length < data.Stride * data.Height)
            {
                return null;
            }

            var bitmap = BitmapSource.Create(
                data.Width,
                data.Height,
                96.0,
                96.0,
                PixelFormats.Bgra32,
                palette: null,
                data.Bgra32Pixels,
                data.Stride);
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception ex)
        {
            _logger?.Warn($"Failed to extract icon for '{target}': {ex.Message}");
            return null;
        }
    }

    private readonly record struct IconKey(string Target, string IconPath)
    {
        public bool Equals(IconKey other) =>
            string.Equals(Target, other.Target, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(IconPath, other.IconPath, StringComparison.OrdinalIgnoreCase);

        public override int GetHashCode() =>
            HashCode.Combine(
                StringComparer.OrdinalIgnoreCase.GetHashCode(Target),
                StringComparer.OrdinalIgnoreCase.GetHashCode(IconPath));
    }
}
