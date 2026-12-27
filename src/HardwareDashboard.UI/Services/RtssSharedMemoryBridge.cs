// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using HardwareDashboard.Contracts;

namespace HardwareDashboard.UI.Services;

/// <summary>
/// Optional zero-dependency external bridge to RivaTuner Statistics Server (RTSS) SharedMemory v2.
/// Never installs drivers, never creates shared memory, and never injects into games:
/// it only opens an existing "RTSSSharedMemoryV2" mapping if the user already runs RTSS,
/// writes TuringInsight telemetry into a dedicated OSD slot, and releases the slot on disable/exit.
/// </summary>
internal sealed class RtssSharedMemoryBridge : IDisposable
{
    private const string MappingName = "RTSSSharedMemoryV2";
    private const string OwnerName = "TuringInsight";
    private const uint FileMapAllAccess = 0x000F001Fu;
    private const uint RtssSignature = 0x52545353u; // 'RTSS'
    private const uint MinVersion = 0x00020000u;
    private const int OsdFrameOffset = 32; // Offset of dwOSDFrame in RTSS_SHARED_MEMORY header

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct RtssHeaderPrefix
    {
        public uint Signature;
        public uint Version;
        public uint AppEntrySize;
        public uint AppArrOffset;
        public uint AppArrSize;
        public uint OsdEntrySize;
        public uint OsdArrOffset;
        public uint OsdArrSize;
        public uint OsdFrame;
    }

    private readonly object _sync = new();
    private bool _hadActiveSlot;
    private bool _disposed;

    public bool TryPublish(GameOverlaySnapshot snapshot, bool enabledAndVisible)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        lock (_sync)
        {
            if (_disposed)
            {
                return false;
            }

            if (!enabledAndVisible)
            {
                if (_hadActiveSlot)
                {
                    ClearSlotUnsafe();
                }
                return false;
            }

            var text = FormatOsdText(snapshot);
            return WriteToRtssUnsafe(text, clearOnly: false);
        }
    }

    public void ClearSlot()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        lock (_sync)
        {
            ClearSlotUnsafe();
        }
    }

    private void ClearSlotUnsafe()
    {
        if (!_hadActiveSlot)
        {
            return;
        }

        _ = WriteToRtssUnsafe(string.Empty, clearOnly: true);
        _hadActiveSlot = false;
    }

    private bool WriteToRtssUnsafe(string osdText, bool clearOnly)
    {
        var hMap = OpenFileMappingW(FileMapAllAccess, false, MappingName);
        if (hMap == 0)
        {
            _hadActiveSlot = false;
            return false;
        }

        try
        {
            var basePtr = MapViewOfFile(hMap, FileMapAllAccess, 0, 0, 0);
            if (basePtr == 0)
            {
                return false;
            }

            try
            {
                if (VirtualQuery(basePtr, out var mbi, (nuint)Marshal.SizeOf<MemoryBasicInformation>()) == 0 ||
                    mbi.RegionSize < (nuint)Marshal.SizeOf<RtssHeaderPrefix>())
                {
                    return false;
                }

                var regionSize = (ulong)mbi.RegionSize;
                var hdr = Marshal.PtrToStructure<RtssHeaderPrefix>(basePtr);
                if (hdr.Signature != RtssSignature ||
                    hdr.Version < MinVersion ||
                    hdr.OsdEntrySize < 288u ||
                    hdr.OsdArrSize <= 1u ||
                    hdr.OsdArrOffset == 0u ||
                    hdr.OsdArrOffset >= regionSize)
                {
                    return false;
                }

                // Slot 0 is reserved by RTSS itself; scan 1..OsdArrSize-1 within mapped region bounds.
                nint targetEntry = 0;
                nint firstFreeEntry = 0;
                var ownerBytes = Encoding.ASCII.GetBytes(OwnerName);
                var maxSlots = Math.Min(hdr.OsdArrSize, 16u);

                for (uint slot = 1u; slot < maxSlots; slot++)
                {
                    var offset = (ulong)hdr.OsdArrOffset + ((ulong)slot * hdr.OsdEntrySize);
                    if (offset > regionSize || (ulong)hdr.OsdEntrySize > regionSize - offset)
                    {
                        break;
                    }
                    var entry = basePtr + (nint)offset;
                    var ownerPtr = entry + 256; // szOSD[256], followed by szOSDOwner[32]
                    if (MatchesAscii(ownerPtr, 32, ownerBytes))
                    {
                        targetEntry = entry;
                        break;
                    }

                    if (firstFreeEntry == 0 && Marshal.ReadByte(ownerPtr) == 0)
                    {
                        firstFreeEntry = entry;
                    }
                }

                if (clearOnly)
                {
                    if (targetEntry != 0)
                    {
                        var clearLen = hdr.OsdEntrySize >= 288u + 4096u ? 288 + 4096 : 288;
                        ZeroMemoryRange(targetEntry, clearLen);
                        IncrementOsdFrame(basePtr);
                    }
                    return true;
                }

                if (targetEntry == 0)
                {
                    targetEntry = firstFreeEntry;
                }
                if (targetEntry == 0)
                {
                    return false;
                }

                WriteAsciiFixed(targetEntry + 256, 32, ownerBytes);
                var ansi = Encoding.ASCII.GetBytes(osdText);
                WriteAsciiFixed(targetEntry, 256, ansi);
                if (hdr.OsdEntrySize >= 288u + 4096u)
                {
                    WriteAsciiFixed(targetEntry + 288, 4096, ansi);
                }

                IncrementOsdFrame(basePtr);
                _hadActiveSlot = true;
                return true;
            }
            finally
            {
                _ = UnmapViewOfFile(basePtr);
            }
        }
        finally
        {
            _ = CloseHandle(hMap);
        }
    }

    private static void IncrementOsdFrame(nint basePtr)
    {
        // Note: project compiles without /unsafe; use memory barriers around read-modify-write.
        Thread.MemoryBarrier();
        var cur = Marshal.ReadInt32(basePtr, OsdFrameOffset);
        Marshal.WriteInt32(basePtr, OsdFrameOffset, unchecked(cur + 1));
        Thread.MemoryBarrier();
    }

    internal static string FormatOsdText(GameOverlaySnapshot s)
    {
        var sb = new StringBuilder(192);
        var sep = s.Layout == "Horizontal" ? "  " : "\n";
        var modules = ParseOrder(s.ModuleOrder);
        var first = true;

        foreach (var mod in modules)
        {
            var chunk = mod switch
            {
                0 => BuildFrameChunk(s),
                1 => s.ShowCpu ? BuildCpuChunk(s) : string.Empty,
                2 => s.ShowGpu ? BuildGpuChunk(s) : string.Empty,
                3 => s.ShowMemory ? BuildMemChunk(s) : string.Empty,
                _ => string.Empty,
            };
            if (string.IsNullOrEmpty(chunk)) continue;
            if (!first) sb.Append(sep);
            sb.Append(chunk);
            first = false;
        }

        return sb.ToString();
    }

    private static byte[] ParseOrder(string? order)
    {
        var result = new byte[4];
        Span<bool> seen = stackalloc bool[4];
        var idx = 0;
        if (!string.IsNullOrWhiteSpace(order))
        {
            foreach (var part in order.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                byte code = part.ToUpperInvariant() switch
                {
                    "FRAME" or "FPS" => 0,
                    "CPU" => 1,
                    "GPU" => 2,
                    "MEMORY" or "RAM" => 3,
                    _ => 255,
                };
                if (code < 4 && !seen[code] && idx < 4)
                {
                    seen[code] = true;
                    result[idx++] = code;
                }
            }
        }
        for (byte m = 0; m < 4; m++)
        {
            if (!seen[m] && idx < 4) result[idx++] = m;
        }
        return result;
    }

    private static string BuildFrameChunk(GameOverlaySnapshot s)
    {
        var parts = new List<string>(3);
        if (s.ShowFps) parts.Add(s.Fps is > 0 ? $"FPS {s.Fps.Value.ToString("0", CultureInfo.InvariantCulture)}" : "FPS --");
        if (s.ShowOnePercentLow) parts.Add(s.OnePercentLowFps is > 0 ? $"1%L {s.OnePercentLowFps.Value.ToString("0", CultureInfo.InvariantCulture)}" : "1%L --");
        if (s.ShowFrameTime) parts.Add(s.FrameTimeMilliseconds is > 0 ? $"FT {s.FrameTimeMilliseconds.Value.ToString("0.0", CultureInfo.InvariantCulture)}ms" : "FT --");
        return string.Join(" ", parts);
    }

    private static string BuildCpuChunk(GameOverlaySnapshot s)
    {
        var parts = new List<string>(4);
        if (s.ShowUtilization) parts.Add(s.CpuUtilizationPercent is { } u ? $"{u.ToString("0", CultureInfo.InvariantCulture)}%" : "--%");
        if (s.ShowTemperature) parts.Add(s.CpuTemperatureCelsius is { } t ? $"{t.ToString("0", CultureInfo.InvariantCulture)}C" : "--C");
        if (s.ShowPower && s.CpuPowerWatts is { } p) parts.Add($"{p.ToString("0", CultureInfo.InvariantCulture)}W");
        return parts.Count == 0 ? string.Empty : $"CPU {string.Join("/", parts)}";
    }

    private static string BuildGpuChunk(GameOverlaySnapshot s)
    {
        var parts = new List<string>(4);
        if (s.ShowUtilization) parts.Add(s.GpuUtilizationPercent is { } u ? $"{u.ToString("0", CultureInfo.InvariantCulture)}%" : "--%");
        if (s.ShowTemperature) parts.Add(s.GpuTemperatureCelsius is { } t ? $"{t.ToString("0", CultureInfo.InvariantCulture)}C" : "--C");
        if (s.ShowPower && s.GpuPowerWatts is { } p) parts.Add($"{p.ToString("0", CultureInfo.InvariantCulture)}W");
        if (s.ShowVram && s.GpuMemoryUsedBytes is { } v) parts.Add($"{(v / 1073741824d).ToString("0.0", CultureInfo.InvariantCulture)}G");
        return parts.Count == 0 ? string.Empty : $"GPU {string.Join("/", parts)}";
    }

    private static string BuildMemChunk(GameOverlaySnapshot s)
    {
        if (s.MemoryUtilizationPercent is { } u)
        {
            return $"RAM {u.ToString("0", CultureInfo.InvariantCulture)}%";
        }
        return "RAM --%";
    }

    private static bool MatchesAscii(nint ptr, int cap, byte[] expected)
    {
        if (expected.Length >= cap) return false;
        for (var i = 0; i < expected.Length; i++)
        {
            if (Marshal.ReadByte(ptr, i) != expected[i]) return false;
        }
        return Marshal.ReadByte(ptr, expected.Length) == 0;
    }

    private static void ZeroMemoryRange(nint dst, int cap)
    {
        var zeros = new byte[Math.Min(cap, 512)];
        var offset = 0;
        while (offset < cap)
        {
            var chunk = Math.Min(zeros.Length, cap - offset);
            Marshal.Copy(zeros, 0, dst + offset, chunk);
            offset += chunk;
        }
    }

    private static void WriteAsciiFixed(nint dst, int cap, byte[] src)
    {
        ZeroMemoryRange(dst, cap);
        var n = Math.Min(cap - 1, src.Length);
        if (n > 0)
        {
            Marshal.Copy(src, 0, dst, n);
        }
    }

    public void Dispose()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            ClearSlotUnsafe();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryBasicInformation
    {
        public nint BaseAddress;
        public nint AllocationBase;
        public uint AllocationProtect;
        public ushort PartitionId;
        public nuint RegionSize;
        public uint State;
        public uint Protect;
        public uint Type;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nuint VirtualQuery(nint lpAddress, out MemoryBasicInformation lpBuffer, nuint dwLength);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint OpenFileMappingW(uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, string name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint MapViewOfFile(nint hFileMappingObject, uint desiredAccess, uint fileOffsetHigh, uint fileOffsetLow, nuint numberOfBytesToMap);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnmapViewOfFile(nint baseAddress);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint hObject);
}
