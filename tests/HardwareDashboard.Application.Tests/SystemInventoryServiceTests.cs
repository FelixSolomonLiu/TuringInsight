using HardwareDashboard.Application;
using HardwareDashboard.Domain;

namespace HardwareDashboard.Application.Tests;

public sealed class SystemInventoryServiceTests
{
    private static readonly DateTimeOffset FixedNow =
        new(2026, 8, 26, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Capture_MapsSafeReadOnlyInventoryAndNormalizesText()
    {
        var probe = new FakeSystemInventoryProbe
        {
            MachineManufacturer = _ => "  Example\r\nCorporation  ",
            MachineModel = _ => "Model One",
            ProcessorModel = _ => "Example CPU",
            TotalPhysicalMemoryBytes = _ => 32UL * 1024 * 1024 * 1024,
            FixedDrives = _ => [new FixedDriveInventory("C:\\", 1_000, 250)],
            ActiveNetworkAdapters = _ =>
                [new NetworkAdapterInventory("Ethernet", NetworkAdapterState.Up, 1_000_000_000)],
            DetailedHardware = _ =>
                [new HardwareInventoryEntry(HardwareInventoryCategory.Graphics, "Example GPU", "8 GiB")],
        };
        var service = new SystemInventoryService(probe, new FixedTimeProvider(FixedNow));

        var inventory = await service.CaptureAsync();

        Assert.Equal(FixedNow, inventory.CapturedAt);
        Assert.Equal("Test OS", inventory.OperatingSystem.Description);
        Assert.Equal("Example Corporation", inventory.Machine.Manufacturer);
        Assert.Equal("Model One", inventory.Machine.Model);
        Assert.Equal("Example CPU", inventory.Processor.Model);
        Assert.Equal(12, inventory.Processor.LogicalProcessorCount);
        Assert.Equal(32UL * 1024 * 1024 * 1024, inventory.Memory.TotalPhysicalBytes);
        Assert.Single(inventory.FixedDrives);
        Assert.Single(inventory.ActiveNetworkAdapters);
        Assert.Single(inventory.DetailedHardware);
        Assert.Equal(HardwareInventoryCategory.Graphics, inventory.DetailedHardware[0].Category);
        Assert.True(inventory.FixedDrivesStatus.IsAvailable);
        Assert.True(inventory.NetworkAdaptersStatus.IsAvailable);
    }

    [Fact]
    public async Task Capture_IsolatesFailuresAndDoesNotExposeExceptionDetails()
    {
        var probe = new FakeSystemInventoryProbe
        {
            MachineManufacturer = _ => throw new UnauthorizedAccessException("secret registry path"),
            MachineModel = _ => null,
            ProcessorModel = _ => throw new IOException("secret cpu path"),
            TotalPhysicalMemoryBytes = _ => null,
            FixedDrives = _ => throw new IOException("secret mount path"),
            ActiveNetworkAdapters = _ => [],
        };
        var service = new SystemInventoryService(probe, new FixedTimeProvider(FixedNow));

        var inventory = await service.CaptureAsync();

        Assert.Equal(InventoryReadState.AccessDenied, inventory.Machine.ManufacturerStatus.State);
        Assert.Equal(InventoryReadState.Unavailable, inventory.Machine.ModelStatus.State);
        Assert.Equal(InventoryReadState.Failed, inventory.Processor.ModelStatus.State);
        Assert.Equal(InventoryReadState.Unavailable, inventory.Memory.Status.State);
        Assert.Equal(InventoryReadState.Failed, inventory.FixedDrivesStatus.State);
        Assert.Empty(inventory.FixedDrives);
        Assert.True(inventory.NetworkAdaptersStatus.IsAvailable);
        Assert.Empty(inventory.ActiveNetworkAdapters);

        var diagnostics = new[]
        {
            inventory.Machine.ManufacturerStatus.Diagnostic,
            inventory.Processor.ModelStatus.Diagnostic,
            inventory.FixedDrivesStatus.Diagnostic,
        };
        Assert.All(diagnostics, diagnostic =>
        {
            Assert.DoesNotContain("secret", diagnostic, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("path", diagnostic, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public void Capture_HonorsCancellationBeforeReadingTheSystem()
    {
        var cancellation = new CancellationToken(canceled: true);
        var probe = new FakeSystemInventoryProbe();
        var service = new SystemInventoryService(probe, new FixedTimeProvider(FixedNow));

        Assert.ThrowsAny<OperationCanceledException>(() => service.CaptureAsync(cancellation));
        Assert.Equal(0, probe.ReadCount);
    }

    [Fact]
    public async Task RuntimeProbe_ReturnsPortableMinimumWithoutSensitiveIdentifiers()
    {
        var hasNative = NativeAbiContractTests.EnsureNativeDllForTests();
        ISystemInventoryService service = new SystemInventoryService();

        var inventory = await service.CaptureAsync();

        Assert.False(string.IsNullOrWhiteSpace(inventory.OperatingSystem.Description));
        Assert.False(string.IsNullOrWhiteSpace(inventory.OperatingSystem.Version));
        Assert.True(inventory.Processor.LogicalProcessorCount > 0);
        Assert.All(inventory.FixedDrives, drive => Assert.InRange(drive.AvailableBytes, 0, drive.TotalBytes));
        Assert.All(inventory.ActiveNetworkAdapters, adapter =>
            Assert.Equal(NetworkAdapterState.Up, adapter.State));
        if (OperatingSystem.IsWindows() && hasNative)
        {
            Assert.Contains(inventory.DetailedHardware, entry =>
                entry.Category == HardwareInventoryCategory.Processor);
            Assert.Contains(inventory.DetailedHardware, entry =>
                entry.Category == HardwareInventoryCategory.Memory);
            Assert.Contains(inventory.DetailedHardware, entry =>
                entry.Category == HardwareInventoryCategory.Storage);
        }

        var publicPropertyNames = typeof(SystemInventorySnapshot).Assembly
            .GetExportedTypes()
            .Where(type => type.Namespace == typeof(SystemInventorySnapshot).Namespace)
            .SelectMany(type => type.GetProperties())
            .Select(property => property.Name)
            .ToArray();

        Assert.DoesNotContain(publicPropertyNames, name =>
            name.Contains("Serial", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("MacAddress", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("IpAddress", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("HostName", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("UserName", StringComparison.OrdinalIgnoreCase));
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class FakeSystemInventoryProbe : ISystemInventoryProbe
    {
        private int _readCount;

        public string OperatingSystemDescription => "Test OS";

        public string OperatingSystemVersion => "1.0";

        public string OperatingSystemArchitecture => "X64";

        public string ProcessArchitecture => "X64";

        public int LogicalProcessorCount => 12;

        public int ReadCount => _readCount;

        public Func<CancellationToken, string?> MachineManufacturer { get; init; } = _ => "Example Corp";

        public Func<CancellationToken, string?> MachineModel { get; init; } = _ => "Example PC";

        public Func<CancellationToken, string?> ProcessorModel { get; init; } = _ => "Example CPU";

        public Func<CancellationToken, ulong?> TotalPhysicalMemoryBytes { get; init; } =
            _ => 16UL * 1024 * 1024 * 1024;

        public Func<CancellationToken, IReadOnlyList<FixedDriveInventory>> FixedDrives { get; init; } =
            _ => [];

        public Func<CancellationToken, IReadOnlyList<NetworkAdapterInventory>> ActiveNetworkAdapters
        {
            get;
            init;
        } = _ => [];

        public Func<CancellationToken, IReadOnlyList<HardwareInventoryEntry>> DetailedHardware
        {
            get;
            init;
        } = _ => [];

        public string? ReadMachineManufacturer(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _readCount);
            return MachineManufacturer(cancellationToken);
        }

        public string? ReadMachineModel(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _readCount);
            return MachineModel(cancellationToken);
        }

        public string? ReadProcessorModel(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _readCount);
            return ProcessorModel(cancellationToken);
        }

        public ulong? ReadTotalPhysicalMemoryBytes(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _readCount);
            return TotalPhysicalMemoryBytes(cancellationToken);
        }

        public IReadOnlyList<FixedDriveInventory> ReadFixedDrives(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _readCount);
            return FixedDrives(cancellationToken);
        }

        public IReadOnlyList<NetworkAdapterInventory> ReadActiveNetworkAdapters(
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _readCount);
            return ActiveNetworkAdapters(cancellationToken);
        }

        public IReadOnlyList<HardwareInventoryEntry> ReadDetailedHardware(
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _readCount);
            return DetailedHardware(cancellationToken);
        }
    }
}
