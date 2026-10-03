namespace HardwareDashboard.Domain;

/// <summary>
/// Semantic hardware-control commands. This model intentionally cannot express raw register,
/// memory, port or device writes.
/// </summary>
public enum HardwareControlCommandKind
{
    Unknown = 0,
    ApplyProfile = 1,
    RestoreFirmwareControl = 2,
}

/// <summary>
/// Non-mutating outcomes available while the application is operating in its read-only phase.
/// Neither value represents a successful hardware write.
/// </summary>
public enum HardwareControlDecision
{
    ReadOnly = 0,
    Unsupported = 1,
}

public sealed record HardwareControlRequest
{
    public HardwareControlRequest(
        Guid requestId,
        HardwareControlCommandKind command,
        string targetDeviceId,
        DateTimeOffset requestedAt,
        string? profileId = null)
    {
        if (requestId == Guid.Empty)
        {
            throw new ArgumentException("A non-empty request identifier is required.", nameof(requestId));
        }

        ModelGuard.DefinedEnum(command, nameof(command));

        var normalizedProfileId = string.IsNullOrWhiteSpace(profileId)
            ? null
            : ModelGuard.Identifier(profileId, nameof(profileId));

        if (command == HardwareControlCommandKind.ApplyProfile && normalizedProfileId is null)
        {
            throw new ArgumentException(
                "ApplyProfile requires a profile identifier.",
                nameof(profileId));
        }

        if (command != HardwareControlCommandKind.ApplyProfile && normalizedProfileId is not null)
        {
            throw new ArgumentException(
                "Only ApplyProfile can carry a profile identifier.",
                nameof(profileId));
        }

        RequestId = requestId;
        Command = command;
        TargetDeviceId = ModelGuard.Identifier(targetDeviceId, nameof(targetDeviceId));
        RequestedAt = ModelGuard.Timestamp(requestedAt, nameof(requestedAt));
        ProfileId = normalizedProfileId;
    }

    public Guid RequestId { get; }

    public HardwareControlCommandKind Command { get; }

    public string TargetDeviceId { get; }

    public DateTimeOffset RequestedAt { get; }

    public string? ProfileId { get; }
}

public sealed record HardwareControlResult
{
    public HardwareControlResult(
        Guid requestId,
        HardwareControlDecision decision,
        DateTimeOffset completedAt,
        string diagnostic)
    {
        if (requestId == Guid.Empty)
        {
            throw new ArgumentException("A non-empty request identifier is required.", nameof(requestId));
        }

        RequestId = requestId;
        Decision = ModelGuard.DefinedEnum(decision, nameof(decision));
        CompletedAt = ModelGuard.Timestamp(completedAt, nameof(completedAt));
        Diagnostic = ModelGuard.DisplayText(diagnostic, nameof(diagnostic), 1_024);
    }

    public Guid RequestId { get; }

    public HardwareControlDecision Decision { get; }

    public DateTimeOffset CompletedAt { get; }

    public string Diagnostic { get; }

    /// <summary>
    /// Always false for the read-only result contract.
    /// </summary>
    public bool HardwareWritePerformed => false;
}
