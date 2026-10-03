using System.Text.Json.Serialization;

namespace HardwareDashboard.Contracts;

public readonly record struct ProtocolVersion : IComparable<ProtocolVersion>
{
    [JsonConstructor]
    public ProtocolVersion(int major, int minor)
    {
        if (major <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(major), major, "Major version must be positive.");
        }

        if (minor < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(minor), minor, "Minor version cannot be negative.");
        }

        Major = major;
        Minor = minor;
    }

    public int Major { get; }

    public int Minor { get; }

    public int CompareTo(ProtocolVersion other)
    {
        var majorComparison = Major.CompareTo(other.Major);
        return majorComparison != 0 ? majorComparison : Minor.CompareTo(other.Minor);
    }

    public override string ToString() => $"{Major}.{Minor}";
}

public static class HardwareProtocol
{
    public static ProtocolVersion Current { get; } = new(1, 0);

    /// <summary>
    /// Returns whether this build can read a message produced with <paramref name="messageVersion"/>.
    /// Minor releases are additive; a reader never assumes it understands a newer minor version.
    /// </summary>
    public static bool CanRead(ProtocolVersion messageVersion) =>
        messageVersion.Major == Current.Major && messageVersion.Minor <= Current.Minor;

    public static void EnsureCanRead(ProtocolVersion messageVersion)
    {
        if (!CanRead(messageVersion))
        {
            throw new NotSupportedException(
                $"Protocol {messageVersion} is not readable by protocol {Current}.");
        }
    }
}
