// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text.Json;
using HardwareDashboard.Domain;

namespace HardwareDashboard.UI.Services;

public enum SensorAlertDirection
{
    Above = 0,
    Below = 1,
}

public enum SensorAlertSeverity
{
    None = 0,
    Warning = 1,
    Critical = 2,
}

public sealed record SensorAlertRule(
    string SensorId,
    string DisplayName,
    SensorUnit Unit,
    SensorAlertDirection Direction,
    double WarningThreshold,
    double CriticalThreshold,
    int DurationSeconds,
    double RecoveryHysteresis,
    bool Enabled,
    DateTimeOffset? MutedUntil = null)
{
    public static bool TryNormalize(SensorAlertRule? rule, out SensorAlertRule normalized)
    {
        normalized = null!;
        if (rule is null ||
            string.IsNullOrWhiteSpace(rule.SensorId) ||
            rule.SensorId.Length > 256 ||
            rule.SensorId.Any(char.IsControl) ||
            !Enum.IsDefined(rule.Unit) ||
            !Enum.IsDefined(rule.Direction) ||
            !double.IsFinite(rule.WarningThreshold) ||
            !double.IsFinite(rule.CriticalThreshold) ||
            !double.IsFinite(rule.RecoveryHysteresis) ||
            Math.Abs(rule.WarningThreshold) > 1_000_000_000_000d ||
            Math.Abs(rule.CriticalThreshold) > 1_000_000_000_000d ||
            rule.RecoveryHysteresis < 0d ||
            rule.RecoveryHysteresis > 1_000_000_000_000d ||
            rule.DurationSeconds is < 0 or > 3_600 ||
            rule.Direction == SensorAlertDirection.Above &&
            rule.CriticalThreshold < rule.WarningThreshold ||
            rule.Direction == SensorAlertDirection.Below &&
            rule.CriticalThreshold > rule.WarningThreshold)
        {
            return false;
        }

        var displayName = RemoveControlCharacters(rule.DisplayName).Trim();
        if (displayName.Length == 0)
        {
            displayName = rule.SensorId;
        }

        if (displayName.Length > 128)
        {
            displayName = displayName[..128];
        }

        normalized = rule with
        {
            SensorId = rule.SensorId.Trim(),
            DisplayName = displayName,
            MutedUntil = rule.MutedUntil?.ToUniversalTime(),
        };
        return true;
    }

    private static string RemoveControlCharacters(string? value) =>
        new((value ?? string.Empty).Where(static character => !char.IsControl(character)).ToArray());
}

public sealed record SensorAlertRuleSet(int SchemaVersion, IReadOnlyList<SensorAlertRule> Rules)
{
    public const int CurrentSchemaVersion = 2;
    public const int MaximumRules = 128;

    public static SensorAlertRuleSet Default { get; } = new(CurrentSchemaVersion, Array.Empty<SensorAlertRule>());

    public SensorAlertRuleSet Normalize()
    {
        var rules = new Dictionary<string, SensorAlertRule>(StringComparer.Ordinal);
        foreach (var candidate in Rules ?? Array.Empty<SensorAlertRule>())
        {
            if (rules.Count >= MaximumRules)
            {
                break;
            }

            if (SensorAlertRule.TryNormalize(candidate, out var normalized))
            {
                rules.TryAdd(normalized.SensorId, normalized);
            }
        }

        return new SensorAlertRuleSet(CurrentSchemaVersion, rules.Values.ToArray());
    }

    public static bool TryNormalize(SensorAlertRuleSet? ruleSet, out SensorAlertRuleSet normalized)
    {
        normalized = null!;
        if (ruleSet is null || ruleSet.SchemaVersion is not (1 or CurrentSchemaVersion))
        {
            return false;
        }

        normalized = ruleSet.Normalize();
        return true;
    }
}

public sealed record SensorAlertRuleLoadResult(
    SensorAlertRuleSet RuleSet,
    bool LoadedFromDisk,
    string? Diagnostic = null);

public sealed class SensorAlertRuleStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    private readonly string _filePath;

    public SensorAlertRuleStore(string? filePath = null)
    {
        _filePath = filePath ?? GetDefaultFilePath();
    }

    public SensorAlertRuleLoadResult Load()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return new SensorAlertRuleLoadResult(SensorAlertRuleSet.Default, false);
            }

            var ruleSet = JsonSerializer.Deserialize<SensorAlertRuleSet>(
                File.ReadAllText(_filePath),
                SerializerOptions);
            if (!SensorAlertRuleSet.TryNormalize(ruleSet, out var normalized))
            {
                return new SensorAlertRuleLoadResult(
                    SensorAlertRuleSet.Default,
                    false,
                    "The alert rule file has an unsupported or missing schema version.");
            }

            return new SensorAlertRuleLoadResult(normalized, true);
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or JsonException
            or NotSupportedException)
        {
            return new SensorAlertRuleLoadResult(
                SensorAlertRuleSet.Default,
                false,
                $"Alert rules could not be loaded ({exception.GetType().Name}).");
        }
    }

    public PreferencesSaveResult Save(SensorAlertRuleSet ruleSet)
    {
        ArgumentNullException.ThrowIfNull(ruleSet);
        var directory = Path.GetDirectoryName(_filePath);
        if (string.IsNullOrWhiteSpace(directory))
        {
            return new PreferencesSaveResult(false, "The alert rule path has no parent directory.");
        }

        var temporaryPath = _filePath + ".tmp";
        try
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(
                temporaryPath,
                JsonSerializer.Serialize(ruleSet.Normalize(), SerializerOptions));
            File.Move(temporaryPath, _filePath, overwrite: true);
            return new PreferencesSaveResult(true);
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or NotSupportedException)
        {
            TryDelete(temporaryPath);
            return new PreferencesSaveResult(false, $"Alert rules could not be saved ({exception.GetType().Name}).");
        }
    }

    private static string GetDefaultFilePath()
    {
        return ProductDataPaths.LocalFile("alert-rules.json");
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Preserve the original save error.
        }
    }
}

public sealed record SensorActiveAlert(
    SensorAlertRule Rule,
    SensorAlertSeverity Severity,
    double Value,
    DateTimeOffset ActivatedAt,
    bool IsAcknowledged);

public sealed record SensorAlertTransition(
    string SensorId,
    string DisplayName,
    SensorAlertSeverity PreviousSeverity,
    SensorAlertSeverity CurrentSeverity,
    double Value,
    DateTimeOffset CapturedAt,
    bool PreviousWasAcknowledged = false);

public sealed record SensorAlertEvaluation(
    IReadOnlyList<SensorActiveAlert> ActiveAlerts,
    IReadOnlyList<SensorAlertTransition> Transitions);

public sealed class SensorAlertEvaluator
{
    private readonly Dictionary<string, RuleState> _states = new(StringComparer.Ordinal);

    public SensorAlertEvaluation Evaluate(
        HardwareSnapshot snapshot,
        IEnumerable<SensorAlertRule> rules,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(rules);
        var readings = snapshot.Readings.ToDictionary(static reading => reading.SensorId, StringComparer.Ordinal);
        var activeAlerts = new List<SensorActiveAlert>();
        var transitions = new List<SensorAlertTransition>();
        var activeRuleIds = new HashSet<string>(StringComparer.Ordinal);

        foreach (var candidate in rules)
        {
            if (!SensorAlertRule.TryNormalize(candidate, out var rule) || !rule.Enabled)
            {
                continue;
            }

            activeRuleIds.Add(rule.SensorId);
            if (!readings.TryGetValue(rule.SensorId, out var reading) ||
                reading.Value is null ||
                reading.Quality is not (SensorQuality.Good or SensorQuality.Estimated))
            {
                ResolveMissingReading(rule, now, transitions);
                continue;
            }

            var state = GetState(rule.SensorId);
            var desired = DesiredSeverity(rule, reading.Value.Value, state.ActiveSeverity);
            AdvanceState(rule, state, desired, reading.Value.Value, now, transitions);
            if (state.ActiveSeverity != SensorAlertSeverity.None &&
                (rule.MutedUntil is null || rule.MutedUntil <= now))
            {
                activeAlerts.Add(new SensorActiveAlert(
                    rule,
                    state.ActiveSeverity,
                    reading.Value.Value,
                    state.ActivatedAt ?? now,
                    state.IsAcknowledged));
            }
        }

        foreach (var staleId in _states.Keys.Where(id => !activeRuleIds.Contains(id)).ToArray())
        {
            _states.Remove(staleId);
        }

        return new SensorAlertEvaluation(activeAlerts, transitions);
    }

    public void AcknowledgeAll()
    {
        foreach (var state in _states.Values.Where(static state =>
                     state.ActiveSeverity != SensorAlertSeverity.None))
        {
            state.IsAcknowledged = true;
        }
    }

    private void ResolveMissingReading(
        SensorAlertRule rule,
        DateTimeOffset now,
        ICollection<SensorAlertTransition> transitions)
    {
        if (!_states.TryGetValue(rule.SensorId, out var state))
        {
            return;
        }

        if (state.ActiveSeverity != SensorAlertSeverity.None)
        {
            transitions.Add(new SensorAlertTransition(
                rule.SensorId,
                rule.DisplayName,
                state.ActiveSeverity,
                SensorAlertSeverity.None,
                double.NaN,
                now,
                state.IsAcknowledged));
        }

        _states.Remove(rule.SensorId);
    }

    private static void AdvanceState(
        SensorAlertRule rule,
        RuleState state,
        SensorAlertSeverity desired,
        double value,
        DateTimeOffset now,
        ICollection<SensorAlertTransition> transitions)
    {
        if (desired == state.ActiveSeverity)
        {
            state.CandidateSeverity = desired;
            state.CandidateSince = now;
            return;
        }

        if (desired != state.CandidateSeverity)
        {
            state.CandidateSeverity = desired;
            state.CandidateSince = now;
        }

        if (now - state.CandidateSince < TimeSpan.FromSeconds(rule.DurationSeconds))
        {
            return;
        }

        var previous = state.ActiveSeverity;
        var previousWasAcknowledged = state.IsAcknowledged;
        state.ActiveSeverity = desired;
        state.ActivatedAt = desired == SensorAlertSeverity.None ? null : now;
        state.IsAcknowledged = false;
        transitions.Add(new SensorAlertTransition(
            rule.SensorId,
            rule.DisplayName,
            previous,
            desired,
            value,
            now,
            previousWasAcknowledged));
    }

    private RuleState GetState(string sensorId)
    {
        if (!_states.TryGetValue(sensorId, out var state))
        {
            state = new RuleState();
            _states.Add(sensorId, state);
        }

        return state;
    }

    private static SensorAlertSeverity DesiredSeverity(
        SensorAlertRule rule,
        double value,
        SensorAlertSeverity activeSeverity)
    {
        if (rule.Direction == SensorAlertDirection.Above)
        {
            if (activeSeverity == SensorAlertSeverity.Critical &&
                value > rule.CriticalThreshold - rule.RecoveryHysteresis)
            {
                return SensorAlertSeverity.Critical;
            }

            if (value >= rule.CriticalThreshold)
            {
                return SensorAlertSeverity.Critical;
            }

            if (activeSeverity == SensorAlertSeverity.Warning &&
                value > rule.WarningThreshold - rule.RecoveryHysteresis)
            {
                return SensorAlertSeverity.Warning;
            }

            return value >= rule.WarningThreshold
                ? SensorAlertSeverity.Warning
                : SensorAlertSeverity.None;
        }

        if (activeSeverity == SensorAlertSeverity.Critical &&
            value < rule.CriticalThreshold + rule.RecoveryHysteresis)
        {
            return SensorAlertSeverity.Critical;
        }

        if (value <= rule.CriticalThreshold)
        {
            return SensorAlertSeverity.Critical;
        }

        if (activeSeverity == SensorAlertSeverity.Warning &&
            value < rule.WarningThreshold + rule.RecoveryHysteresis)
        {
            return SensorAlertSeverity.Warning;
        }

        return value <= rule.WarningThreshold
            ? SensorAlertSeverity.Warning
            : SensorAlertSeverity.None;
    }

    private sealed class RuleState
    {
        public SensorAlertSeverity ActiveSeverity { get; set; }
        public SensorAlertSeverity CandidateSeverity { get; set; }
        public DateTimeOffset CandidateSince { get; set; }
        public DateTimeOffset? ActivatedAt { get; set; }
        public bool IsAcknowledged { get; set; }
    }
}
