using System.Runtime.InteropServices;
using CyberLaunch.Core.Diagnostics;
using CyberLaunch.Core.Platform;
using CyberLaunch.Platform.Native;

namespace CyberLaunch.Platform.Shell;

public sealed unsafe class IconExtractor : IIconExtractor
{
    private const int CsidlDrives = 0x0011;
    private static readonly Guid IImageListGuid = new("46EB5926-582E-4017-9FDF-E8998DAA0950");
    private static readonly Guid IShellItemImageFactoryGuid = new("BCC18B79-BA16-442F-80C4-8A59C30C463B");

    private readonly IBrowserDetector _browserDetector;
    private readonly ILogger? _logger;

    public IconExtractor(IBrowserDetector? browserDetector = null, ILogger? logger = null)
    {
        _logger = logger;
        _browserDetector = browserDetector ?? new BrowserDetector(logger);
    }

    public IconBitmapData? ExtractIcon(string target, int sizePx = 48)
    {
        if (string.IsNullOrWhiteSpace(target))
        {
            return null;
        }

        var hIcon = nint.Zero;
        var comHr = NativeMethods.CoInitializeEx(nint.Zero, NativeMethods.COINIT_APARTMENTTHREADED);
        var shouldUninitialize = comHr == NativeMethods.S_OK || comHr == NativeMethods.S_FALSE;

        try
        {
            var resolved = ResolveTarget(target);
            if (string.IsNullOrWhiteSpace(resolved))
            {
                return null;
            }

            if (resolved.StartsWith("shell:AppsFolder\\", StringComparison.OrdinalIgnoreCase))
            {
                var shellBitmap = TryExtractShellItemBitmap(resolved, sizePx);
                if (shellBitmap is not null)
                {
                    return shellBitmap;
                }
            }

            if (resolved.EndsWith(".ico", StringComparison.OrdinalIgnoreCase) && File.Exists(resolved))
            {
                hIcon = NativeMethods.LoadImageW(
                    nint.Zero,
                    resolved,
                    NativeMethods.IMAGE_ICON,
                    sizePx,
                    sizePx,
                    NativeMethods.LR_LOADFROMFILE);
            }

            if (hIcon == nint.Zero)
            {
                hIcon = resolved.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)
                    ? ExtractShellIconHandle(resolved, sizePx)
                    : ExtractPathIconHandle(resolved, sizePx);
            }

            return hIcon != nint.Zero ? ConvertHIconToBgra32(hIcon) : null;
        }
        catch (Exception ex)
        {
            _logger?.Warn($"Icon extraction failed for '{target}': {ex.Message}");
            return null;
        }
        finally
        {
            if (hIcon != nint.Zero)
            {
                _ = NativeMethods.DestroyIcon(hIcon);
            }

            if (shouldUninitialize)
            {
                NativeMethods.CoUninitialize();
            }
        }
    }

    private string ResolveTarget(string rawTarget)
    {
        var expanded = Environment.ExpandEnvironmentVariables(rawTarget.Trim()).Trim('"');
        if (expanded.Equals("AUTO_DEFAULT_BROWSER", StringComparison.OrdinalIgnoreCase) ||
            expanded.Equals("wt.exe", StringComparison.OrdinalIgnoreCase) ||
            expanded.Equals("wt", StringComparison.OrdinalIgnoreCase))
        {
            return ShellTargetResolver.ResolveAppTarget(expanded, _browserDetector).ResolvedPath;
        }

        if (expanded.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
        {
            return expanded;
        }

        if (!Path.IsPathRooted(expanded) &&
            !expanded.Contains(Path.DirectorySeparatorChar) &&
            !expanded.Contains(Path.AltDirectorySeparatorChar))
        {
            return ShellTargetResolver.ResolveExecutableOnSystem(expanded) ?? expanded;
        }

        return expanded;
    }

    private static nint ExtractShellIconHandle(string shellTarget, int sizePx)
    {
        nint pidl = nint.Zero;
        try
        {
            var hr = NativeMethods.SHParseDisplayName(shellTarget, nint.Zero, out pidl, 0, out _);
            if ((hr != 0 || pidl == nint.Zero) &&
                shellTarget.Equals("shell:MyComputerFolder", StringComparison.OrdinalIgnoreCase))
            {
                _ = NativeMethods.SHGetSpecialFolderLocation(nint.Zero, CsidlDrives, out pidl);
            }

            if (pidl == nint.Zero)
            {
                return nint.Zero;
            }

            var hIcon = TryGetImageListIcon(pidl, isPidl: true, attrs: 0, extraFlags: 0, sizePx);
            if (hIcon != nint.Zero)
            {
                return hIcon;
            }

            NativeMethods.SHFILEINFOW shfi = default;
            var res = NativeMethods.SHGetFileInfoW(
                pidl,
                0,
                &shfi,
                (uint)sizeof(NativeMethods.SHFILEINFOW),
                NativeMethods.SHGFI_PIDL | NativeMethods.SHGFI_ICON | NativeMethods.SHGFI_LARGEICON);
            return res != nint.Zero ? shfi.hIcon : nint.Zero;
        }
        finally
        {
            if (pidl != nint.Zero)
            {
                NativeMethods.CoTaskMemFree(pidl);
            }
        }
    }

    private static nint ExtractPathIconHandle(string path, int sizePx)
    {
        var exists = File.Exists(path) || Directory.Exists(path);
        var extraFlags = exists ? 0u : NativeMethods.SHGFI_USEFILEATTRIBUTES;
        var attrs = exists
            ? 0u
            : (path.EndsWith(Path.DirectorySeparatorChar) ? NativeMethods.FILE_ATTRIBUTE_DIRECTORY : NativeMethods.FILE_ATTRIBUTE_NORMAL);

        var hIcon = TryGetImageListIcon(path, isPidl: false, attrs, extraFlags, sizePx);
        if (hIcon != nint.Zero)
        {
            return hIcon;
        }

        NativeMethods.SHFILEINFOW shfi = default;
        var res = NativeMethods.SHGetFileInfoW(
            path,
            attrs,
            &shfi,
            (uint)sizeof(NativeMethods.SHFILEINFOW),
            NativeMethods.SHGFI_ICON | NativeMethods.SHGFI_LARGEICON | extraFlags);

        return res != nint.Zero ? shfi.hIcon : nint.Zero;
    }

    private static nint TryGetImageListIcon(object pathOrPidl, bool isPidl, uint attrs, uint extraFlags, int sizePx)
    {
        NativeMethods.SHFILEINFOW shfi = default;
        var flags = NativeMethods.SHGFI_SYSICONINDEX | extraFlags | (isPidl ? NativeMethods.SHGFI_PIDL : 0u);
        var res = isPidl
            ? NativeMethods.SHGetFileInfoW((nint)pathOrPidl, attrs, &shfi, (uint)sizeof(NativeMethods.SHFILEINFOW), flags)
            : NativeMethods.SHGetFileInfoW((string)pathOrPidl, attrs, &shfi, (uint)sizeof(NativeMethods.SHFILEINFOW), flags);

        if (res == nint.Zero)
        {
            return nint.Zero;
        }

        var imageListId = sizePx switch
        {
            <= 32 => NativeMethods.SHIL_LARGE,
            <= 64 => NativeMethods.SHIL_EXTRALARGE,
            _ => NativeMethods.SHIL_JUMBO
        };

        var iid = IImageListGuid;
        if (NativeMethods.SHGetImageList(imageListId, ref iid, out var imageList) != 0 || imageList is null)
        {
            return nint.Zero;
        }

        try
        {
            var hr = imageList.GetIcon(shfi.iIcon, NativeMethods.ILD_TRANSPARENT, out var hIcon);
            return hr == 0 ? hIcon : nint.Zero;
        }
        finally
        {
            if (Marshal.IsComObject(imageList))
            {
                Marshal.ReleaseComObject(imageList);
            }
        }
    }

    private static IconBitmapData? TryExtractShellItemBitmap(string parsingName, int sizePx)
    {
        IShellItemImageFactory? factory = null;
        var hBitmap = nint.Zero;
        var hdc = nint.Zero;

        try
        {
            var iid = IShellItemImageFactoryGuid;
            var hr = NativeMethods.SHCreateItemFromParsingName(parsingName, nint.Zero, ref iid, out factory);
            if (hr != 0 || factory is null)
            {
                return null;
            }

            var dim = Math.Clamp(sizePx, 16, 128);
            var size = new NativeMethods.SIZE { cx = dim, cy = dim };
            hr = factory.GetImage(size, NativeMethods.SIIGBF_RESIZETOFIT | NativeMethods.SIIGBF_ICONONLY, out hBitmap);
            if (hr != 0 || hBitmap == nint.Zero)
            {
                hr = factory.GetImage(size, NativeMethods.SIIGBF_RESIZETOFIT | NativeMethods.SIIGBF_BIGGERSIZEOK, out hBitmap);
            }

            if (hr != 0 || hBitmap == nint.Zero)
            {
                return null;
            }

            NativeMethods.BITMAP bmp = default;
            if (NativeMethods.GetObjectW(hBitmap, sizeof(NativeMethods.BITMAP), &bmp) == 0)
            {
                return null;
            }

            var width = bmp.bmWidth;
            var height = Math.Abs(bmp.bmHeight);
            if (width <= 0 || height <= 0)
            {
                return null;
            }

            hdc = NativeMethods.GetDC(nint.Zero);
            if (hdc == nint.Zero)
            {
                return null;
            }

            var stride = width * 4;
            var bgra = new byte[stride * height];
            var bmi = CreateTopDown32BppInfo(width, height);
            if (NativeMethods.GetDIBits(hdc, hBitmap, 0, (uint)height, bgra, ref bmi, NativeMethods.DIB_RGB_COLORS) == 0)
            {
                return null;
            }

            var hasAlpha = false;
            for (var i = 3; i < bgra.Length; i += 4)
            {
                if (bgra[i] != 0)
                {
                    hasAlpha = true;
                    break;
                }
            }

            if (!hasAlpha)
            {
                for (var i = 3; i < bgra.Length; i += 4)
                {
                    bgra[i] = 255;
                }
            }

            return new IconBitmapData(width, height, stride, bgra);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (hdc != nint.Zero)
            {
                _ = NativeMethods.ReleaseDC(nint.Zero, hdc);
            }

            if (hBitmap != nint.Zero)
            {
                _ = NativeMethods.DeleteObject(hBitmap);
            }

            if (factory is not null && Marshal.IsComObject(factory))
            {
                Marshal.ReleaseComObject(factory);
            }
        }
    }

    private static IconBitmapData? ConvertHIconToBgra32(nint hIcon)
    {
        if (!NativeMethods.GetIconInfo(hIcon, out var iconInfo))
        {
            return null;
        }

        var hdc = nint.Zero;
        try
        {
            int width = 0;
            int height = 0;
            var isMonochrome = iconInfo.hbmColor == nint.Zero;

            if (!isMonochrome)
            {
                NativeMethods.BITMAP bmp = default;
                if (NativeMethods.GetObjectW(iconInfo.hbmColor, sizeof(NativeMethods.BITMAP), &bmp) == 0)
                {
                    return null;
                }

                width = bmp.bmWidth;
                height = Math.Abs(bmp.bmHeight);
            }
            else if (iconInfo.hbmMask != nint.Zero)
            {
                NativeMethods.BITMAP bmp = default;
                if (NativeMethods.GetObjectW(iconInfo.hbmMask, sizeof(NativeMethods.BITMAP), &bmp) == 0)
                {
                    return null;
                }

                width = bmp.bmWidth;
                height = Math.Abs(bmp.bmHeight) / 2;
            }

            if (width <= 0 || height <= 0)
            {
                return null;
            }

            hdc = NativeMethods.GetDC(nint.Zero);
            if (hdc == nint.Zero)
            {
                return null;
            }

            var stride = width * 4;
            var bgra = new byte[stride * height];
            var bmi = CreateTopDown32BppInfo(width, height);

            if (!isMonochrome)
            {
                if (NativeMethods.GetDIBits(hdc, iconInfo.hbmColor, 0, (uint)height, bgra, ref bmi, NativeMethods.DIB_RGB_COLORS) == 0)
                {
                    return null;
                }

                var hasAnyAlpha = false;
                for (var i = 3; i < bgra.Length; i += 4)
                {
                    if (bgra[i] != 0)
                    {
                        hasAnyAlpha = true;
                        break;
                    }
                }

                if (!hasAnyAlpha)
                {
                    ApplyAndMaskAlpha(hdc, iconInfo.hbmMask, width, height, bgra);
                }

                return new IconBitmapData(width, height, stride, bgra);
            }

            return ExtractMonochromeIcon(hdc, iconInfo.hbmMask, width, height, stride);
        }
        finally
        {
            if (hdc != nint.Zero)
            {
                _ = NativeMethods.ReleaseDC(nint.Zero, hdc);
            }

            if (iconInfo.hbmColor != nint.Zero)
            {
                _ = NativeMethods.DeleteObject(iconInfo.hbmColor);
            }

            if (iconInfo.hbmMask != nint.Zero)
            {
                _ = NativeMethods.DeleteObject(iconInfo.hbmMask);
            }
        }
    }

    private static void ApplyAndMaskAlpha(nint hdc, nint hbmMask, int width, int height, byte[] bgra)
    {
        if (hbmMask != nint.Zero)
        {
            var mask = new byte[bgra.Length];
            var maskBmi = CreateTopDown32BppInfo(width, height);
            if (NativeMethods.GetDIBits(hdc, hbmMask, 0, (uint)height, mask, ref maskBmi, NativeMethods.DIB_RGB_COLORS) != 0)
            {
                for (var i = 0; i < bgra.Length; i += 4)
                {
                    var isMaskedOut = mask[i] != 0 || mask[i + 1] != 0 || mask[i + 2] != 0;
                    bgra[i + 3] = isMaskedOut ? (byte)0 : (byte)255;
                }

                return;
            }
        }

        for (var i = 3; i < bgra.Length; i += 4)
        {
            bgra[i] = 255;
        }
    }

    private static IconBitmapData? ExtractMonochromeIcon(nint hdc, nint hbmMask, int width, int height, int stride)
    {
        var totalHeight = height * 2;
        var maskBuffer = new byte[stride * totalHeight];
        var maskBmi = CreateTopDown32BppInfo(width, totalHeight);
        if (NativeMethods.GetDIBits(hdc, hbmMask, 0, (uint)totalHeight, maskBuffer, ref maskBmi, NativeMethods.DIB_RGB_COLORS) == 0)
        {
            return null;
        }

        var bgra = new byte[stride * height];
        var halfSize = stride * height;
        for (var i = 0; i < halfSize; i += 4)
        {
            var andBit = maskBuffer[i] != 0;
            var xorBit = maskBuffer[halfSize + i] != 0;

            if (andBit && !xorBit)
            {
                bgra[i] = 0;
                bgra[i + 1] = 0;
                bgra[i + 2] = 0;
                bgra[i + 3] = 0;
            }
            else
            {
                var value = xorBit ? (byte)255 : (byte)0;
                bgra[i] = value;
                bgra[i + 1] = value;
                bgra[i + 2] = value;
                bgra[i + 3] = 255;
            }
        }

        return new IconBitmapData(width, height, stride, bgra);
    }

    private static NativeMethods.BITMAPINFO CreateTopDown32BppInfo(int width, int height)
    {
        return new NativeMethods.BITMAPINFO
        {
            bmiHeader = new NativeMethods.BITMAPINFOHEADER
            {
                biSize = (uint)sizeof(NativeMethods.BITMAPINFOHEADER),
                biWidth = width,
                biHeight = -height,
                biPlanes = 1,
                biBitCount = 32,
                biCompression = NativeMethods.BI_RGB
            }
        };
    }
}
