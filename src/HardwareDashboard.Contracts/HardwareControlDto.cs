namespace HardwareDashboard.Contracts;

/// <summary>
/// Version 1 control vocabulary. Commands are semantic and cannot carry arbitrary write data.
/// </summary>
public enum HardwareControlCommandKindDto
{
    Unknown = 0,
    ApplyProfile = 1,
    RestoreFirmwareControl = 2,
}

/// <summary>
/// Version 1 read-only outcomes. Neither outcome indicates that hardware was changed.
/// </summary>
public enum HardwareControlDecisionDto
{
    ReadOnly = 0,
    Unsupported = 1,
}

public sealed record HardwareControlRequestDto(
    ProtocolVersion ProtocolVersion,
    Guid RequestId,
    HardwareControlCommandKindDto Command,
    string TargetDeviceId,
    DateTimeOffset RequestedAtUtc,
    string? ProfileId);

public sealed record HardwareControlResultDto(
    ProtocolVersion ProtocolVersion,
    Guid RequestId,
    HardwareControlDecisionDto Decision,
    DateTimeOffset CompletedAtUtc,
    string Diagnostic);
