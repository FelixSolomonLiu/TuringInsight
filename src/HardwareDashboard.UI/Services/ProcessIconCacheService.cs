// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace HardwareDashboard.UI.Services;

/// <summary>
/// Extracts 16x16/small native executable icons using Win32 SHGetFileInfoW + GetDIBits
/// into Avalonia WriteableBitmap instances with zero System.Drawing dependency.
/// Strictly releases every GDI/USER handle and bounds the path cache.
/// </summary>
public static class ProcessIconCacheService
{
    private const int MaxCacheEntries = 128;
    private const int EvictionBatchSize = 16;
    private const uint ShgfiIcon = 0x000000100;
    private const uint ShgfiSmallIcon = 0x000000001;
    private const uint DibRgbColors = 0;

    private static readonly object Sync = new();
    private static readonly Dictionary<string, (Bitmap? Icon, LinkedListNode<string> Node)> Cache =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly LinkedList<string> LruOrder = new();

    public static Bitmap? GetIcon(string? executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath) || (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux()))
        {
            return null;
        }

        lock (Sync)
        {
            if (Cache.TryGetValue(executablePath, out var cached))
            {
                LruOrder.Remove(cached.Node);
                LruOrder.AddLast(cached.Node);
                return cached.Icon;
            }
        }

        var extracted = OperatingSystem.IsWindows()
            ? TryExtractWindowsIcon(executablePath)
            : TryLoadLinuxIcon(executablePath);

        lock (Sync)
        {
            if (Cache.TryGetValue(executablePath, out var existing))
            {
                extracted?.Dispose();
                LruOrder.Remove(existing.Node);
                LruOrder.AddLast(existing.Node);
                return existing.Icon;
            }

            if (Cache.Count >= MaxCacheEntries)
            {
                // Evict the oldest batch without disposing bitmaps potentially bound to live UI frames.
                for (var i = 0; i < EvictionBatchSize && LruOrder.First is { } oldest; i++)
                {
                    LruOrder.RemoveFirst();
                    Cache.Remove(oldest.Value);
                }
            }

            var node = LruOrder.AddLast(executablePath);
            Cache[executablePath] = (extracted, node);
        }

        return extracted;
    }

    private static Bitmap? TryLoadLinuxIcon(string executablePath)
    {
        try
        {
            var iconPath = LinuxProcessSnapshotHelper.TryResolveIconFilePath(executablePath);
            return iconPath is not null ? new Bitmap(iconPath) : null;
        }
        catch
        {
            return null;
        }
    }

    private static Bitmap? TryExtractWindowsIcon(string executablePath)
    {
        if (!File.Exists(executablePath))
        {
            return null;
        }

        var shfi = new ShFileInfo();
        var result = SHGetFileInfoW(
            executablePath,
            0,
            ref shfi,
            (uint)Marshal.SizeOf<ShFileInfo>(),
            ShgfiIcon | ShgfiSmallIcon);
        if (result == IntPtr.Zero || shfi.hIcon == IntPtr.Zero)
        {
            return null;
        }

        var iconInfo = new IconInfo();
        var hdc = IntPtr.Zero;
        try
        {
            if (!GetIconInfo(shfi.hIcon, out iconInfo) || iconInfo.hbmColor == IntPtr.Zero)
            {
                return null;
            }

            var bmp = new BitmapStruct();
            if (GetObjectW(iconInfo.hbmColor, Marshal.SizeOf<BitmapStruct>(), out bmp) == 0 ||
                bmp.bmWidth <= 0 || bmp.bmHeight <= 0 || bmp.bmWidth > 128 || bmp.bmHeight > 128)
            {
                return null;
            }

            var width = bmp.bmWidth;
            var height = Math.Abs(bmp.bmHeight);
            hdc = GetDC(IntPtr.Zero);
            if (hdc == IntPtr.Zero)
            {
                return null;
            }

            var colorBytes = ReadBgraPixels(hdc, iconInfo.hbmColor, width, height);
            if (colorBytes is null)
            {
                return null;
            }

            // Legacy icons store 0 in every alpha byte; recover transparency from hbmMask.
            var hasAnyAlpha = false;
            for (var i = 3; i < colorBytes.Length; i += 4)
            {
                if (colorBytes[i] != 0)
                {
                    hasAnyAlpha = true;
                    break;
                }
            }

            if (!hasAnyAlpha && iconInfo.hbmMask != IntPtr.Zero)
            {
                var maskBytes = ReadBgraPixels(hdc, iconInfo.hbmMask, width, height);
                if (maskBytes is not null && maskBytes.Length == colorBytes.Length)
                {
                    for (var i = 0; i < colorBytes.Length; i += 4)
                    {
                        colorBytes[i + 3] = maskBytes[i] == 0 ? (byte)255 : (byte)0;
                    }
                }
                else
                {
                    for (var i = 3; i < colorBytes.Length; i += 4)
                    {
                        colorBytes[i] = 255;
                    }
                }
            }

            var writable = new WriteableBitmap(
                new PixelSize(width, height),
                new Vector(96, 96),
                PixelFormat.Bgra8888,
                AlphaFormat.Unpremul);
            using (var frameBuffer = writable.Lock())
            {
                var rowStride = width * 4;
                for (var y = 0; y < height; y++)
                {
                    Marshal.Copy(
                        colorBytes,
                        y * rowStride,
                        IntPtr.Add(frameBuffer.Address, y * frameBuffer.RowBytes),
                        rowStride);
                }
            }

            return writable;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (hdc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, hdc);
            if (iconInfo.hbmColor != IntPtr.Zero) DeleteObject(iconInfo.hbmColor);
            if (iconInfo.hbmMask != IntPtr.Zero) DeleteObject(iconInfo.hbmMask);
            DestroyIcon(shfi.hIcon);
        }
    }

    private static byte[]? ReadBgraPixels(IntPtr hdc, IntPtr hBitmap, int width, int height)
    {
        var info = new BitmapInfo
        {
            bmiHeader = new BitmapInfoHeader
            {
                biSize = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
                biWidth = width,
                biHeight = -height, // negative for top-down rows
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0,
            },
        };
        var buffer = new byte[width * height * 4];
        var lines = GetDIBits(hdc, hBitmap, 0, (uint)height, buffer, ref info, DibRgbColors);
        return lines > 0 ? buffer : null;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileInfo
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        [MarshalAs(UnmanagedType.Bool)]
        public bool fIcon;
        public int xHotspot;
        public int yHotspot;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapStruct
    {
        public int bmType;
        public int bmWidth;
        public int bmHeight;
        public int bmWidthBytes;
        public ushort bmPlanes;
        public ushort bmBitsPixel;
        public IntPtr bmBits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public BitmapInfoHeader bmiHeader;
        public uint bmiColors;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfoW(
        string pszPath,
        uint dwFileAttributes,
        ref ShFileInfo psfi,
        uint cbFileInfo,
        uint uFlags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetIconInfo(IntPtr hIcon, out IconInfo piconinfo);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetObjectW(IntPtr h, int c, out BitmapStruct pv);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr ho);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(
        IntPtr hdc,
        IntPtr hbm,
        uint start,
        uint cLines,
        [Out] byte[] lpvBits,
        ref BitmapInfo lpbmi,
        uint usage);
}
