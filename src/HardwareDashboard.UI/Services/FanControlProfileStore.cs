using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HardwareDashboard.Application.FanControl;
using HardwareDashboard.Domain;

namespace HardwareDashboard.UI.Services;

public sealed record FanControlProfile(decimal Duty, bool UseCurve, FanCurvePoint[] Points);

/// <summary>Stores editor values only. Never persists ownership, validation or an automatic-apply flag.</summary>
public sealed class FanControlProfileStore
{
    private readonly string _directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "TuringInsight", "fan-editor-profiles");
    private string PathFor(FanChannel channel) => Path.Combine(_directory,
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(channel.Device + "\n" + channel.Id))) + ".json");
    public FanControlProfile? Load(FanChannel channel)
    {
        try { return JsonSerializer.Deserialize<FanControlProfile>(File.ReadAllText(PathFor(channel))); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or ArgumentException) { return null; }
    }
    public void Save(FanChannel channel, FanControlProfile profile)
    {
        Directory.CreateDirectory(_directory);
        var path = PathFor(channel);
        File.WriteAllText(path + ".pending", JsonSerializer.Serialize(profile));
        File.Move(path + ".pending", path, true);
    }
}
