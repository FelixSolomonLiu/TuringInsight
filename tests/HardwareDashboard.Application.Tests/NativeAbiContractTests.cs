// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;
using HardwareDashboard.Application.Native;
using Xunit;

namespace HardwareDashboard.Application.Tests;

public sealed class NativeAbiContractTests
{
    [Fact]
    public void ManagedStructSizes_MatchNativeCAbiStaticAsserts()
    {
        // Mirrors static_asserts in native/include/turing_abi.h byte-for-byte.
        Assert.Equal(104, Marshal.SizeOf<TiSystemSample>());
        Assert.Equal(120, Marshal.SizeOf<TiProcessEntry>());
        Assert.Equal(40, Marshal.SizeOf<TiBatteryInfo>());
        Assert.Equal(456, Marshal.SizeOf<TiSmbiosInfo>());
        Assert.Equal(144, Marshal.SizeOf<TiDimmInfo>());
        Assert.Equal(104, Marshal.SizeOf<TiDiskSmart>());
        Assert.Equal(200, Marshal.SizeOf<TiGpuSample>());
        Assert.Equal(32, Marshal.SizeOf<TiRingPoint>());
        Assert.Equal(984, Marshal.SizeOf<TiShmSnapshot>());
    }

    internal static bool EnsureNativeDllForTests()
    {
        if (!OperatingSystem.IsWindows())
        {
            return TuringNativeInterop.IsAvailable;
        }

        var candidate = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "..",
            "native", "build", "Release", "turing_native.dll"));
        if (!File.Exists(candidate))
        {
            return false;
        }

        TuringNativeInterop.SetTestLibraryPath(candidate);
        return TuringNativeInterop.IsAvailable;
    }

    [Fact]
    public void NativeBridge_LoadsAndReadsLiveHardwareWhenDllPresent()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        if (!EnsureNativeDllForTests())
        {
            // Native DLL optional during pure-managed test runs; verify graceful fallback.
            Assert.False(TuringNativeInterop.IsAvailable && TuringNativeInterop.LoadedLibraryPath is null);
            return;
        }

        Assert.True(TuringNativeInterop.IsAvailable, "Expected turing_native.dll to load with matching ABI v3.");

        Assert.True(TuringNativeInterop.TryReadSystem(out var sys));
        Assert.True(sys.MemTotalBytes > 0);
        Assert.True(sys.ProcessCount > 0);

        Assert.True(TuringNativeInterop.TryReadBattery(out var battery));
        Assert.True(battery.Present is 0u or 1u);

        var procs = TuringNativeInterop.TryReadTopProcesses(10);
        Assert.NotNull(procs);
        Assert.NotEmpty(procs!);
        Assert.True(procs![0].WorkingSetBytes >= procs[^1].WorkingSetBytes);

        Assert.True(TuringNativeInterop.TryReadSmbios(out var smbios, out _));
        Assert.False(string.IsNullOrWhiteSpace(smbios.GetManufacturer()));

        var snap = new TiShmSnapshot
        {
            Sequence = 777,
            TimestampUtcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            Sys = sys,
            HudOpacityPct = 80,
        };
        snap.SetGameName("NativeAbiTest");
        Assert.True(TuringNativeInterop.TryPublishSnapshot(ref snap));
        Assert.True(TuringNativeInterop.TryReadLatestSnapshot(out var readBack));
        Assert.Equal(777ul, readBack.Sequence);

        var ring = TuringNativeInterop.TryReadRing(8);
        Assert.NotNull(ring);
        Assert.NotEmpty(ring!);

        Assert.Equal(TiNativeConstants.Ok, TuringNativeInterop.QueryWmiJson(@"root\cimv2", "SELECT Caption FROM Win32_OperatingSystem", out var wmiJson));
        Assert.NotNull(wmiJson);
        Assert.StartsWith("[", wmiJson!, StringComparison.Ordinal);
        Assert.Equal(TiNativeConstants.Ok, TuringNativeInterop.WmiClassExists(@"root\cimv2", "Win32_OperatingSystem", out var hasOs));
        Assert.True(hasOs);
    }
}
