namespace HardwareDashboard.Domain;

public enum SensorQuality
{
    Good = 0,
    Estimated = 1,
    Stale = 2,
    Unavailable = 3,
    Error = 4,
}

public sealed record SensorReading
{
    public SensorReading(
        string sensorId,
        double? value,
        SensorQuality quality,
        DateTimeOffset sampledAt,
        string? diagnostic = null)
    {
        SensorId = ModelGuard.Identifier(sensorId, nameof(sensorId));
        SampledAt = ModelGuard.Timestamp(sampledAt, nameof(sampledAt));
        ModelGuard.DefinedEnum(quality, nameof(quality));

        var qualityRequiresValue = quality is SensorQuality.Good
            or SensorQuality.Estimated
            or SensorQuality.Stale;

        if (qualityRequiresValue && value is null)
        {
            throw new ArgumentException($"Quality '{quality}' requires a value.", nameof(value));
        }

        if (!qualityRequiresValue && value is not null)
        {
            throw new ArgumentException($"Quality '{quality}' cannot carry a value.", nameof(value));
        }

        if (value is not null)
        {
            ModelGuard.Finite(value.Value, nameof(value));
        }

        if (!string.IsNullOrWhiteSpace(diagnostic) && diagnostic.Length > 1_024)
        {
            throw new ArgumentException("Diagnostics cannot exceed 1024 characters.", nameof(diagnostic));
        }

        Value = value;
        Quality = quality;
        Diagnostic = string.IsNullOrWhiteSpace(diagnostic) ? null : diagnostic.Trim();
    }

    public string SensorId { get; }

    public double? Value { get; }

    public SensorQuality Quality { get; }

    public DateTimeOffset SampledAt { get; }

    public string? Diagnostic { get; }
}

public enum ProviderHealth
{
    Healthy = 0,
    Degraded = 1,
    Unavailable = 2,
}

public sealed record ProviderStatus
{
    public ProviderStatus(
        string providerId,
        string displayName,
        ProviderHealth health,
        string? diagnostic = null)
    {
        ProviderId = ModelGuard.Identifier(providerId, nameof(providerId));
        DisplayName = ModelGuard.DisplayText(displayName, nameof(displayName));
        ModelGuard.DefinedEnum(health, nameof(health));

        if (!string.IsNullOrWhiteSpace(diagnostic) && diagnostic.Length > 1_024)
        {
            throw new ArgumentException("Diagnostics cannot exceed 1024 characters.", nameof(diagnostic));
        }

        Health = health;
        Diagnostic = string.IsNullOrWhiteSpace(diagnostic) ? null : diagnostic.Trim();
    }

    public string ProviderId { get; }

    public string DisplayName { get; }

    public ProviderHealth Health { get; }

    public string? Diagnostic { get; }
}
