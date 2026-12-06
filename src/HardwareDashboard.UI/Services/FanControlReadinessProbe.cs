// SPDX-License-Identifier: GPL-3.0-or-later

using Microsoft.Win32;

namespace HardwareDashboard.UI.Services;

/// <summary>Read-only discovery for the future fan-control path. Merely seeing
/// an RPM sensor or PawnIO never grants permission to write an EC register.</summary>
public sealed record FanControlReadiness(
    string MachineType,
    string BiosVersion,
    bool PawnIoRegistered,
    bool IsCandidateModel,
    bool HasVerifiedWriteBackend)
{
    public bool CanWrite => IsCandidateModel && PawnIoRegistered && HasVerifiedWriteBackend;
}

public static class FanControlReadinessProbe
{
    private const string BiosPath = @"HARDWARE\DESCRIPTION\System\BIOS";
    private const string PawnIoServicePath = @"SYSTEM\CurrentControlSet\Services\PawnIO";

    public static FanControlReadiness Probe()
    {
        if (!OperatingSystem.IsWindows())
        {
            return Evaluate(null, null, false);
        }

        try
        {
            using var bios = Registry.LocalMachine.OpenSubKey(BiosPath);
            using var pawnIo = Registry.LocalMachine.OpenSubKey(PawnIoServicePath);
            return Evaluate(
                bios?.GetValue("SystemProductName") as string,
                bios?.GetValue("BIOSVersion") as string,
                pawnIo is not null);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or
            System.Security.SecurityException or IOException)
        {
            return Evaluate(null, null, false);
        }
    }

    public static FanControlReadiness Evaluate(
        string? machineType, string? biosVersion, bool pawnIoRegistered)
    {
        var machine = string.IsNullOrWhiteSpace(machineType) ? "UNKNOWN" : machineType.Trim();
        var bios = string.IsNullOrWhiteSpace(biosVersion) ? "UNKNOWN" : biosVersion.Trim();
        var candidate = machine.Equals("82JQ", StringComparison.OrdinalIgnoreCase);
        // No model/BIOS/driver combination has completed a Windows write and
        // firmware-restore test in this project. Keep the write path closed even
        // on candidate hardware until a separate provider is certified.
        return new FanControlReadiness(machine, bios, pawnIoRegistered,
            candidate, HasVerifiedWriteBackend: false);
    }
}
