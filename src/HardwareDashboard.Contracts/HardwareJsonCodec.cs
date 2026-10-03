using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace HardwareDashboard.Contracts;

/// <summary>
/// The canonical JSON wire encoding for TuringInsight contracts.
/// All producers and consumers must use this codec rather than creating local serializer options.
/// </summary>
public static class HardwareJsonCodec
{
    public static JsonSerializerOptions Options { get; } = CreateOptions();

    public static string SerializeSnapshot(HardwareSnapshotDto snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return JsonSerializer.Serialize(snapshot, Options);
    }

    public static HardwareSnapshotDto DeserializeSnapshot(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);

        var snapshot = JsonSerializer.Deserialize<HardwareSnapshotDto>(json, Options)
            ?? throw new JsonException("The JSON payload did not contain a hardware snapshot.");

        HardwareProtocol.EnsureCanRead(snapshot.ProtocolVersion);
        return snapshot;
    }

    public static string SerializeControlRequest(HardwareControlRequestDto request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var canonical = request.ToDomain().ToDto();
        return JsonSerializer.Serialize(canonical, Options);
    }

    public static HardwareControlRequestDto DeserializeControlRequest(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);

        var request = JsonSerializer.Deserialize<HardwareControlRequestDto>(json, Options)
            ?? throw new JsonException("The JSON payload did not contain a hardware control request.");

        return request.ToDomain().ToDto();
    }

    public static string SerializeControlResult(HardwareControlResultDto result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var canonical = result.ToDomain().ToDto();
        return JsonSerializer.Serialize(canonical, Options);
    }

    public static HardwareControlResultDto DeserializeControlResult(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);

        var result = JsonSerializer.Deserialize<HardwareControlResultDto>(json, Options)
            ?? throw new JsonException("The JSON payload did not contain a hardware control result.");

        return result.ToDomain().ToDto();
    }

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            WriteIndented = false,
        };

        options.Converters.Add(new JsonStringEnumConverter(
            JsonNamingPolicy.CamelCase,
            allowIntegerValues: false));
        options.MakeReadOnly();
        return options;
    }
}
