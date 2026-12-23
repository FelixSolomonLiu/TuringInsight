// SPDX-License-Identifier: GPL-3.0-or-later

using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace HardwareDashboard.Application.FanControl;

/// <summary>
/// Read-only hardware identity used to bind saved fan-editor profiles to the exact PC/BIOS
/// and power safe vendor-adapter matching without querying privileged write interfaces.
/// </summary>
public sealed record MachineFingerprint(
    string Manufacturer,
    string Product,
    string Family,
    string BoardProduct,
    string BiosVersion,
    string OperatingSystem,
    string Fingerprint)
{
    public string ShortFingerprint => Fingerprint.Length >= 12 ? Fingerprint[..12] : Fingerprint;
    public string DisplaySummary => $"{Manufacturer} {Product} · BIOS {BiosVersion}".Trim();
}

public static class MachineFingerprintProvider
{
    private const string BiosRegistryPath = @"HARDWARE\DESCRIPTION\System\BIOS";

    public static MachineFingerprint Read(string? linuxDmiRoot = null)
    {
        string manufacturer = "UNKNOWN";
        string product = "UNKNOWN";
        string family = string.Empty;
        string board = string.Empty;
        string bios = "UNKNOWN";

        if (OperatingSystem.IsWindows() && linuxDmiRoot is null)
        {
            try
            {
                using var key = Registry.LocalMachine.OpenSubKey(BiosRegistryPath);
                manufacturer = Clean(key?.GetValue("SystemManufacturer") as string, "UNKNOWN");
                product = Clean(key?.GetValue("SystemProductName") as string, "UNKNOWN");
                family = Clean(key?.GetValue("SystemFamily") as string, string.Empty);
                board = Clean(key?.GetValue("BaseBoardProduct") as string, string.Empty);
                bios = Clean(key?.GetValue("BIOSVersion") as string, "UNKNOWN");
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
            {
                // Keep safe UNKNOWN placeholders.
            }
        }
        else
        {
            var dmi = linuxDmiRoot ?? "/sys/class/dmi/id";
            manufacturer = ReadDmi(dmi, "sys_vendor", "UNKNOWN");
            product = ReadDmi(dmi, "product_name", "UNKNOWN");
            family = ReadDmi(dmi, "product_family", string.Empty);
            board = ReadDmi(dmi, "board_name", string.Empty);
            bios = ReadDmi(dmi, "bios_version", "UNKNOWN");
        }

        var os = $"{System.Runtime.InteropServices.RuntimeInformation.OSDescription} ({System.Runtime.InteropServices.RuntimeInformation.OSArchitecture})";
        var raw = string.Join("\n", manufacturer, product, family, board, bios);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
        return new MachineFingerprint(manufacturer, product, family, board, bios, os, hash);
    }

    private static string ReadDmi(string root, string file, string fallback)
    {
        try
        {
            var path = Path.Combine(root, file);
            return File.Exists(path) ? Clean(File.ReadAllText(path), fallback) : fallback;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return fallback;
        }
    }

    private static string Clean(string? value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
}
