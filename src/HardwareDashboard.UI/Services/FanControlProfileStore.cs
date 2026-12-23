// SPDX-License-Identifier: GPL-3.0-or-later

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HardwareDashboard.Application.FanControl;
using HardwareDashboard.Domain;

namespace HardwareDashboard.UI.Services;

public sealed record FanControlProfile(
    decimal Duty,
    bool UseCurve,
    FanCurvePoint[] Points,
    string? MachineFingerprint = null);

/// <summary>
/// Stores editor values only, strictly bound to the current PC/BIOS hardware fingerprint so
/// profiles from one machine are never mistakenly reused on another computer.
/// Never persists ownership, validation, or an automatic-apply flag.
/// </summary>
public sealed class FanControlProfileStore
{
    private readonly string _directory;
    private readonly Func<string> _fingerprintProvider;

    public FanControlProfileStore(string? directory = null, Func<string>? fingerprintProvider = null)
    {
        _directory = directory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "TuringInsight",
            "fan-editor-profiles");
        _fingerprintProvider = fingerprintProvider ?? (static () => MachineFingerprintProvider.Read().ShortFingerprint);
    }

    private string PathFor(FanChannel channel, string fingerprint) => Path.Combine(_directory,
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fingerprint + "\n" + channel.Device + "\n" + channel.Id))) + ".json");

    public FanControlProfile? Load(FanChannel channel)
    {
        try
        {
            var fp = _fingerprintProvider();
            var profile = JsonSerializer.Deserialize<FanControlProfile>(File.ReadAllText(PathFor(channel, fp)));
            if (profile is null || !string.Equals(profile.MachineFingerprint, fp, StringComparison.Ordinal))
            {
                return null;
            }
            return profile;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            return null;
        }
    }

    public void Save(FanChannel channel, FanControlProfile profile)
    {
        var fp = _fingerprintProvider();
        var stamped = profile with { MachineFingerprint = fp };
        Directory.CreateDirectory(_directory);
        var path = PathFor(channel, fp);
        File.WriteAllText(path + ".pending", JsonSerializer.Serialize(stamped));
        File.Move(path + ".pending", path, true);
    }
}
