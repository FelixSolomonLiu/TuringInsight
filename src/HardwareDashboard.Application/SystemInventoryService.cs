using HardwareDashboard.Domain;

namespace HardwareDashboard.Application;

public sealed class SystemInventoryService : ISystemInventoryService
{
    private const string AccessDeniedDiagnostic = "The operating system denied read access.";
    private const string FailedDiagnostic = "The operating system inventory query failed.";

    private readonly ISystemInventoryProbe _probe;
    private readonly TimeProvider _timeProvider;

    public SystemInventoryService()
        : this(new RuntimeSystemInventoryProbe(), TimeProvider.System)
    {
    }

    internal SystemInventoryService(ISystemInventoryProbe probe, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(probe);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _probe = probe;
        _timeProvider = timeProvider;
    }

    public ValueTask<SystemInventorySnapshot> CaptureAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var manufacturer = CaptureText(
            () => _probe.ReadMachineManufacturer(cancellationToken),
            "Machine manufacturer is not exposed on this platform.");
        var machineModel = CaptureText(
            () => _probe.ReadMachineModel(cancellationToken),
            "Machine model is not exposed on this platform.");
        var processorModel = CaptureText(
            () => _probe.ReadProcessorModel(cancellationToken),
            "CPU model is not exposed on this platform.");
        var physicalMemory = CapturePhysicalMemory(cancellationToken);
        var fixedDrives = CaptureSection(
            () => _probe.ReadFixedDrives(cancellationToken),
            cancellationToken);
        var networks = CaptureSection(
            () => _probe.ReadActiveNetworkAdapters(cancellationToken),
            cancellationToken);
        var detailedHardware = CaptureSection(
            () => _probe.ReadDetailedHardware(cancellationToken),
            cancellationToken);

        cancellationToken.ThrowIfCancellationRequested();

        var snapshot = new SystemInventorySnapshot(
            _timeProvider.GetUtcNow(),
            new OperatingSystemInventory(
                NormalizeRequired(_probe.OperatingSystemDescription),
                NormalizeRequired(_probe.OperatingSystemVersion),
                NormalizeRequired(_probe.OperatingSystemArchitecture),
                NormalizeRequired(_probe.ProcessArchitecture)),
            new MachineInventory(
                manufacturer.Value,
                manufacturer.Status,
                machineModel.Value,
                machineModel.Status),
            new ProcessorInventory(
                processorModel.Value,
                processorModel.Status,
                Math.Max(1, _probe.LogicalProcessorCount)),
            new MemoryInventory(physicalMemory.Value, physicalMemory.Status),
            fixedDrives.Values,
            fixedDrives.Status,
            networks.Values,
            networks.Status,
            detailedHardware.Values,
            detailedHardware.Status);

        return ValueTask.FromResult(snapshot);
    }

    private MemoryCapture CapturePhysicalMemory(CancellationToken cancellationToken)
    {
        try
        {
            var value = _probe.ReadTotalPhysicalMemoryBytes(cancellationToken);
            return value is > 0
                ? new MemoryCapture(value, InventoryReadStatus.Available)
                : new MemoryCapture(
                    null,
                    new InventoryReadStatus(
                        InventoryReadState.Unavailable,
                        "Physical memory capacity is not exposed on this platform."));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (UnauthorizedAccessException)
        {
            return new MemoryCapture(
                null,
                new InventoryReadStatus(InventoryReadState.AccessDenied, AccessDeniedDiagnostic));
        }
        catch (System.Security.SecurityException)
        {
            return new MemoryCapture(
                null,
                new InventoryReadStatus(InventoryReadState.AccessDenied, AccessDeniedDiagnostic));
        }
        catch (Exception exception) when (IsExpectedInventoryFailure(exception))
        {
            return new MemoryCapture(
                null,
                new InventoryReadStatus(InventoryReadState.Failed, FailedDiagnostic));
        }
    }

    private static TextCapture CaptureText(Func<string?> capture, string unavailableDiagnostic)
    {
        try
        {
            var value = NormalizeOptional(capture());
            return value is null
                ? new TextCapture(
                    null,
                    new InventoryReadStatus(InventoryReadState.Unavailable, unavailableDiagnostic))
                : new TextCapture(value, InventoryReadStatus.Available);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (UnauthorizedAccessException)
        {
            return new TextCapture(
                null,
                new InventoryReadStatus(InventoryReadState.AccessDenied, AccessDeniedDiagnostic));
        }
        catch (System.Security.SecurityException)
        {
            return new TextCapture(
                null,
                new InventoryReadStatus(InventoryReadState.AccessDenied, AccessDeniedDiagnostic));
        }
        catch (Exception exception) when (IsExpectedInventoryFailure(exception))
        {
            return new TextCapture(
                null,
                new InventoryReadStatus(InventoryReadState.Failed, FailedDiagnostic));
        }
    }

    private static SectionCapture<T> CaptureSection<T>(
        Func<IReadOnlyList<T>> capture,
        CancellationToken cancellationToken)
        where T : class
    {
        try
        {
            var values = capture();
            ArgumentNullException.ThrowIfNull(values);
            return new SectionCapture<T>(values, InventoryReadStatus.Available);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (UnauthorizedAccessException)
        {
            return new SectionCapture<T>(
                [],
                new InventoryReadStatus(InventoryReadState.AccessDenied, AccessDeniedDiagnostic));
        }
        catch (System.Security.SecurityException)
        {
            return new SectionCapture<T>(
                [],
                new InventoryReadStatus(InventoryReadState.AccessDenied, AccessDeniedDiagnostic));
        }
        catch (Exception exception) when (IsExpectedInventoryFailure(exception))
        {
            return new SectionCapture<T>(
                [],
                new InventoryReadStatus(InventoryReadState.Failed, FailedDiagnostic));
        }
    }

    private static bool IsExpectedInventoryFailure(Exception exception) =>
        exception is IOException
            or InvalidOperationException
            or NotSupportedException
            or System.Runtime.InteropServices.COMException
            or System.ComponentModel.Win32Exception;

    private static string NormalizeRequired(string? value) => NormalizeOptional(value) ?? "Unknown";

    private static string? NormalizeOptional(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var singleLine = string.Join(
            ' ',
            value.Split(
                ['\r', '\n', '\t', '\0'],
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

        if (singleLine.Length == 0)
        {
            return null;
        }

        return singleLine.Length <= 256 ? singleLine : singleLine[..256];
    }

    private sealed record TextCapture(string? Value, InventoryReadStatus Status);

    private sealed record MemoryCapture(ulong? Value, InventoryReadStatus Status);

    private sealed record SectionCapture<T>(IReadOnlyList<T> Values, InventoryReadStatus Status)
        where T : class;
}
