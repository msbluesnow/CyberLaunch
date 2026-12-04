param(
    [string]$IcoOutputPath = (Join-Path $PSScriptRoot '..\src\CyberLaunch.App\Assets\cyberlaunch.ico'),
    [string]$InstallerAssetsDir = (Join-Path $PSScriptRoot '..\installer\CyberLaunch.Installer\Assets'),
    [string]$PreviewPngPath = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Drawing

$csharp = @'
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

public static class CyberLogoRenderer
{
    public static Bitmap RenderLogo(int size)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.Clear(Color.Transparent);

            float s = size / 512f;
            bool isSmall = size <= 24;
            float outlineWidth = isSmall ? Math.Max(1.6f, 28f * s) : Math.Max(1.8f, 20f * s);

            // Geometry: symmetrical rectangular C (normal) + horizontally mirrored rectangular L
            // sharing exact bottom edge y=444, with L's vertical stem intersecting C cleanly.
            PointF[] pathCPts = isSmall
                ? new[]
                {
                    new PointF(34f * s, 122f * s),
                    new PointF(476f * s, 122f * s),
                    new PointF(476f * s, 200f * s),
                    new PointF(112f * s, 200f * s),
                    new PointF(112f * s, 370f * s),
                    new PointF(476f * s, 370f * s),
                    new PointF(476f * s, 448f * s),
                    new PointF(34f * s, 448f * s)
                }
                : new[]
                {
                    new PointF(44f * s, 126f * s),
                    new PointF(468f * s, 126f * s),
                    new PointF(468f * s, 192f * s),
                    new PointF(110f * s, 192f * s),
                    new PointF(110f * s, 378f * s),
                    new PointF(468f * s, 378f * s),
                    new PointF(468f * s, 444f * s),
                    new PointF(44f * s, 444f * s)
                };

            PointF[] pathLPts = isSmall
                ? new[]
                {
                    new PointF(274f * s, 54f * s),
                    new PointF(354f * s, 54f * s),
                    new PointF(354f * s, 448f * s),
                    new PointF(158f * s, 448f * s),
                    new PointF(158f * s, 370f * s),
                    new PointF(274f * s, 370f * s)
                }
                : new[]
                {
                    new PointF(282f * s, 60f * s),
                    new PointF(348f * s, 60f * s),
                    new PointF(348f * s, 444f * s),
                    new PointF(164f * s, 444f * s),
                    new PointF(164f * s, 378f * s),
                    new PointF(282f * s, 378f * s)
                };

            using (var pathC = new GraphicsPath())
            using (var pathL = new GraphicsPath())
            using (var outlinePen = new Pen(Color.FromArgb(250, 7, 17, 31), outlineWidth * 2f) { LineJoin = LineJoin.Miter })
            using (var brushC = new LinearGradientBrush(
                new PointF(44f * s, 122f * s),
                new PointF(468f * s, 448f * s),
                Color.FromArgb(255, 0, 240, 255),
                Color.FromArgb(255, 2, 132, 199)))
            using (var brushL = new LinearGradientBrush(
                new PointF(348f * s, 54f * s),
                new PointF(164f * s, 448f * s),
                Color.FromArgb(255, 189, 251, 255),
                Color.FromArgb(255, 0, 180, 230)))
            {
                pathC.AddPolygon(pathCPts);
                pathL.AddPolygon(pathLPts);

                // Draw C: dark contrast outline behind fill
                g.DrawPath(outlinePen, pathC);
                g.FillPath(brushC, pathC);

                // Draw mirrored L: dark knockout outline cleanly separates intersection over C
                g.DrawPath(outlinePen, pathL);
                g.FillPath(brushL, pathL);

                if (!isSmall)
                {
                    using (var hiPen = new Pen(Color.FromArgb(145, 224, 254, 255), Math.Max(1.0f, 5f * s)))
                    {
                        g.DrawLine(hiPen, 54f * s, 136f * s, 264f * s, 136f * s);
                        g.DrawLine(hiPen, 366f * s, 136f * s, 458f * s, 136f * s);
                        g.DrawLine(hiPen, 292f * s, 70f * s, 338f * s, 70f * s);
                        g.DrawLine(hiPen, 338f * s, 70f * s, 338f * s, 434f * s);
                    }
                }
            }
        }
        return bmp;
    }

    public static void SaveMultiResIco(string outputPath, int[] sizes)
    {
        var dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var pngBlobs = new List<byte[]>(sizes.Length);
        foreach (var size in sizes)
        {
            using (var bmp = RenderLogo(size))
            using (var ms = new MemoryStream())
            {
                bmp.Save(ms, ImageFormat.Png);
                pngBlobs.Add(ms.ToArray());
            }
        }

        using (var fs = new FileStream(outputPath, FileMode.Create, FileAccess.Write))
        using (var bw = new BinaryWriter(fs))
        {
            // ICONDIR
            bw.Write((ushort)0);              // reserved
            bw.Write((ushort)1);              // type = ICO
            bw.Write((ushort)sizes.Length);   // count

            int offset = 6 + (16 * sizes.Length);
            for (int i = 0; i < sizes.Length; i++)
            {
                int sz = sizes[i];
                byte dim = sz >= 256 ? (byte)0 : (byte)sz;
                bw.Write(dim);                // width
                bw.Write(dim);                // height
                bw.Write((byte)0);            // color count
                bw.Write((byte)0);            // reserved
                bw.Write((ushort)1);          // planes
                bw.Write((ushort)32);         // bit count
                bw.Write((uint)pngBlobs[i].Length);
                bw.Write((uint)offset);
                offset += pngBlobs[i].Length;
            }

            foreach (var blob in pngBlobs)
            {
                bw.Write(blob);
            }
        }
    }

    public static void SaveWixBitmaps(string assetsDir)
    {
        Directory.CreateDirectory(assetsDir);

        // WixUI Banner: 493 x 58
        using (var banner = new Bitmap(493, 58, PixelFormat.Format24bppRgb))
        using (var g = Graphics.FromImage(banner))
        using (var bg = new LinearGradientBrush(new Rectangle(0, 0, 493, 58), Color.FromArgb(11, 16, 27), Color.FromArgb(18, 28, 46), 0f))
        using (var accentPen = new Pen(Color.FromArgb(0, 229, 255), 2f))
        using (var logo = RenderLogo(44))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.FillRectangle(bg, 0, 0, 493, 58);
            g.DrawLine(accentPen, 0, 57, 493, 57);
            g.DrawImage(logo, 438, 7, 44, 44);
            banner.Save(Path.Combine(assetsDir, "banner.bmp"), ImageFormat.Bmp);
        }

        // WixUI Dialog side graphic: 493 x 312 (left 164px is dark cyber panel, right white for WiX text)
        using (var dialog = new Bitmap(493, 312, PixelFormat.Format24bppRgb))
        using (var g = Graphics.FromImage(dialog))
        using (var leftBg = new LinearGradientBrush(new Rectangle(0, 0, 164, 312), Color.FromArgb(9, 14, 24), Color.FromArgb(18, 30, 50), 90f))
        using (var accentPen = new Pen(Color.FromArgb(0, 229, 255), 2f))
        using (var logo = RenderLogo(112))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.White);
            g.FillRectangle(leftBg, 0, 0, 164, 312);
            g.DrawLine(accentPen, 163, 0, 163, 312);
            g.DrawImage(logo, 26, 76, 112, 112);
            dialog.Save(Path.Combine(assetsDir, "dialog.bmp"), ImageFormat.Bmp);
        }
    }

    public static void SavePreviewSheet(string previewPath)
    {
        var dir = Path.GetDirectoryName(previewPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        using (var bmp = new Bitmap(760, 400, PixelFormat.Format32bppArgb))
        using (var g = Graphics.FromImage(bmp))
        using (var font = new Font("Segoe UI", 10f, FontStyle.Bold))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;

            // Left half: Dark taskbar/theme preview
            using (var darkBg = new SolidBrush(Color.FromArgb(255, 11, 16, 27)))
            using (var lightText = new SolidBrush(Color.FromArgb(255, 226, 232, 240)))
            {
                g.FillRectangle(darkBg, 0, 0, 380, 400);
                g.DrawString("Dark Background (Transparent Logo)", font, lightText, 20, 14);
            }

            // Right half: Light taskbar/theme preview
            using (var lightBg = new SolidBrush(Color.FromArgb(255, 241, 245, 249)))
            using (var darkText = new SolidBrush(Color.FromArgb(255, 15, 23, 42)))
            {
                g.FillRectangle(lightBg, 380, 0, 380, 400);
                g.DrawString("Light Background (Transparent Logo)", font, darkText, 400, 14);
            }

            int[] previewSizes = new[] { 192, 64, 32, 16 };
            foreach (int half in new[] { 0, 380 })
            {
                using (var big = RenderLogo(192))
                    g.DrawImage(big, half + 94, 48, 192, 192);

                int x = half + 54;
                foreach (int sz in new[] { 64, 48, 32, 24, 16 })
                {
                    using (var icon = RenderLogo(sz))
                    {
                        g.DrawImage(icon, x, 310 - sz / 2, sz, sz);
                    }
                    x += sz + 26;
                }
            }

            bmp.Save(previewPath, ImageFormat.Png);
        }
    }
}
'@

Add-Type -TypeDefinition $csharp -ReferencedAssemblies System.Drawing

$icoFull = [System.IO.Path]::GetFullPath($IcoOutputPath)
[CyberLogoRenderer]::SaveMultiResIco($icoFull, @(16, 24, 32, 48, 64, 128, 256))
Write-Host "Generated ICO: $icoFull"

if (-not [string]::IsNullOrWhiteSpace($InstallerAssetsDir)) {
    $assetsFull = [System.IO.Path]::GetFullPath($InstallerAssetsDir)
    [CyberLogoRenderer]::SaveWixBitmaps($assetsFull)
    Write-Host "Generated WiX bitmaps in: $assetsFull"
}

if (-not [string]::IsNullOrWhiteSpace($PreviewPngPath)) {
    $previewFull = [System.IO.Path]::GetFullPath($PreviewPngPath)
    [CyberLogoRenderer]::SavePreviewSheet($previewFull)
    Write-Host "Generated logo preview: $previewFull"
}
