using HardwareDashboard.Domain;

namespace HardwareDashboard.Contracts;

public static class HardwareControlMapper
{
    public static HardwareControlRequestDto ToDto(this HardwareControlRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        return new HardwareControlRequestDto(
            HardwareProtocol.Current,
            request.RequestId,
            (HardwareControlCommandKindDto)request.Command,
            request.TargetDeviceId,
            request.RequestedAt,
            request.ProfileId);
    }

    public static HardwareControlRequest ToDomain(this HardwareControlRequestDto dto)
    {
        ArgumentNullException.ThrowIfNull(dto);
        HardwareProtocol.EnsureCanRead(dto.ProtocolVersion);
        EnsureDefined(dto.Command, nameof(dto.Command));

        return new HardwareControlRequest(
            dto.RequestId,
            (HardwareControlCommandKind)dto.Command,
            dto.TargetDeviceId,
            dto.RequestedAtUtc,
            dto.ProfileId);
    }

    public static HardwareControlResultDto ToDto(this HardwareControlResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        return new HardwareControlResultDto(
            HardwareProtocol.Current,
            result.RequestId,
            (HardwareControlDecisionDto)result.Decision,
            result.CompletedAt,
            result.Diagnostic);
    }

    public static HardwareControlResult ToDomain(this HardwareControlResultDto dto)
    {
        ArgumentNullException.ThrowIfNull(dto);
        HardwareProtocol.EnsureCanRead(dto.ProtocolVersion);
        EnsureDefined(dto.Decision, nameof(dto.Decision));

        return new HardwareControlResult(
            dto.RequestId,
            (HardwareControlDecision)dto.Decision,
            dto.CompletedAtUtc,
            dto.Diagnostic);
    }

    private static void EnsureDefined<TEnum>(TEnum value, string parameterName)
        where TEnum : struct, Enum
    {
        if (!Enum.IsDefined(value))
        {
            throw new ArgumentOutOfRangeException(parameterName, value, "Unknown contract enum value.");
        }
    }
}
