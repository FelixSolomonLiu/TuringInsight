using HardwareDashboard.Domain;

namespace HardwareDashboard.Domain.Tests;

public sealed class SystemInventoryTests
{
    private static readonly DateTimeOffset Now =
        new(2026, 8, 26, 8, 30, 0, TimeSpan.Zero);

    [Fact]
    public void Snapshot_CopiesCollectionsAndNormalizesTimestamp()
    {
        var drives = new List<FixedDriveInventory>
        {
            new("C:\\", 1_000, 250),
        };
        var adapters = new List<NetworkAdapterInventory>
        {
            new("Ethernet", NetworkAdapterState.Up, 1_000_000_000),
        };

        var snapshot = CreateSnapshot(
            drives,
            adapters,
            Now.ToOffset(TimeSpan.FromHours(8)));

        drives.Clear();
        adapters.Clear();

        Assert.Equal(TimeSpan.Zero, snapshot.CapturedAt.Offset);
        Assert.Single(snapshot.FixedDrives);
        Assert.Single(snapshot.ActiveNetworkAdapters);
        Assert.Equal("C:\\", snapshot.FixedDrives[0].Name);
        Assert.Equal("Ethernet", snapshot.ActiveNetworkAdapters[0].Name);
    }

    [Fact]
    public void OptionalFields_RequireValueAndStatusToAgree()
    {
        var unavailable = new InventoryReadStatus(
            InventoryReadState.Unavailable,
            "Not exposed by this platform.");

        Assert.Throws<ArgumentException>(() => new MachineInventory(
            "Example Corp",
            unavailable,
            null,
            unavailable));
        Assert.ThrowsAny<ArgumentException>(() => new ProcessorInventory(
            null,
            InventoryReadStatus.Available,
            8));
        Assert.Throws<ArgumentException>(() => new MemoryInventory(1024, unavailable));
    }

    [Fact]
    public void ReadStatus_RequiresSafeDiagnosticOnlyForUnavailableState()
    {
        Assert.Throws<ArgumentException>(() => new InventoryReadStatus(
            InventoryReadState.Available,
            "Unexpected diagnostic"));
        Assert.Throws<ArgumentException>(() => new InventoryReadStatus(
            InventoryReadState.Failed));

        Assert.True(InventoryReadStatus.Available.IsAvailable);
    }

    [Fact]
    public void StorageAndNetworkValues_RejectImpossibleValues()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new FixedDriveInventory("C:\\", 100, 101));
        Assert.Throws<ArgumentOutOfRangeException>(() => new NetworkAdapterInventory(
            "Ethernet",
            NetworkAdapterState.Up,
            0));
    }

    [Fact]
    public void DetailedHardware_NormalizesSafeIdentityWithoutSensitiveFields()
    {
        var entry = new HardwareInventoryEntry(
            HardwareInventoryCategory.Memory,
            "Kingston Module",
            "8 GiB · DDR4 · 3200 MT/s");

        Assert.Equal(HardwareInventoryCategory.Memory, entry.Category);
        Assert.Equal("Kingston Module", entry.Name);
        Assert.Equal("8 GiB · DDR4 · 3200 MT/s", entry.Detail);
        Assert.Throws<ArgumentException>(() => new HardwareInventoryEntry(
            HardwareInventoryCategory.Memory,
            "   "));
    }

    [Fact]
    public void UnavailableSections_MustBeEmpty()
    {
        var unavailable = new InventoryReadStatus(
            InventoryReadState.Failed,
            "Collection failed.");

        Assert.Throws<ArgumentException>(() => new SystemInventorySnapshot(
            Now,
            OperatingSystem(),
            Machine(),
            Processor(),
            Memory(),
            [new FixedDriveInventory("C:\\", 100, 50)],
            unavailable,
            [],
            InventoryReadStatus.Available));
    }

    private static SystemInventorySnapshot CreateSnapshot(
        IEnumerable<FixedDriveInventory> drives,
        IEnumerable<NetworkAdapterInventory> adapters,
        DateTimeOffset capturedAt) =>
        new(
            capturedAt,
            OperatingSystem(),
            Machine(),
            Processor(),
            Memory(),
            drives,
            InventoryReadStatus.Available,
            adapters,
            InventoryReadStatus.Available);

    private static OperatingSystemInventory OperatingSystem() =>
        new("Test OS", "1.0", "X64", "X64");

    private static MachineInventory Machine() =>
        new("Example Corp", InventoryReadStatus.Available, "Example PC", InventoryReadStatus.Available);

    private static ProcessorInventory Processor() =>
        new("Example CPU", InventoryReadStatus.Available, 8);

    private static MemoryInventory Memory() =>
        new(16UL * 1024 * 1024 * 1024, InventoryReadStatus.Available);
}
