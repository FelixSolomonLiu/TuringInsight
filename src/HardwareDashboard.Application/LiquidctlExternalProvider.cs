// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HardwareDashboard.Domain;

namespace HardwareDashboard.Application;

public sealed record LiquidctlMetricSample(
    string Key,
    double Value,
    string Unit);

public sealed record LiquidctlDeviceSample(
    string Description,
    IReadOnlyList<LiquidctlMetricSample> Metrics);

/// <summary>
/// Optional read-only external bridge to user-installed `liquidctl` (AIO liquid coolers,
/// NZXT Kraken / Smart Device, Corsair Commander / iCUE H-series, Lian Li, Aquacomputer).
/// Zero GPLv3 binary bundling: discovers `liquidctl` on PATH or standard install folders,
/// polls `liquidctl status --json` at a gentle 5-second cadence with ArgumentList, a 1.5s
/// timeout, and a 256 KB output cap, and degrades cleanly to Unavailable when absent.
/// </summary>
public sealed class LiquidctlExternalProvider : IHardwareProvider
{
    public const string ProviderId = "external-liquidctl";
    private const int MaxJsonBytes = 256 * 1024;
    private static readonly TimeSpan PollCadence = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan MissingBinaryRecheck = TimeSpan.FromSeconds(60);

    private readonly Func<CancellationToken, Task<(bool Installed, string? Json, string? Diagnostic)>> _runner;
    private readonly TimeProvider _timeProvider;
    private readonly object _cacheGate = new();
    private DateTimeOffset _nextProbeAt = DateTimeOffset.MinValue;
    private HardwareSnapshot? _cachedSnapshot;
    private long _sequence = -1;

    public LiquidctlExternalProvider(TimeProvider? timeProvider = null)
        : this(null, timeProvider)
    {
    }

    internal LiquidctlExternalProvider(
        Func<CancellationToken, Task<(bool Installed, string? Json, string? Diagnostic)>>? runner,
        TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        _runner = runner ?? RunLiquidctlStatusAsync;
    }

    public string Id => ProviderId;

    public string DisplayName => "liquidctl AIO & controller bridge (optional)";

    public async ValueTask<HardwareSnapshot> CaptureAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var now = _timeProvider.GetUtcNow();

        lock (_cacheGate)
        {
            if (_cachedSnapshot is not null && now < _nextProbeAt)
            {
                return new HardwareSnapshot(
                    Interlocked.Increment(ref _sequence),
                    now,
                    _cachedSnapshot.Devices,
                    _cachedSnapshot.Sensors,
                    _cachedSnapshot.Readings,
                    _cachedSnapshot.Providers);
            }
        }

        (bool Installed, string? Json, string? Diagnostic) probe;
        try
        {
            probe = await _runner(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            probe = (false, null, $"liquidctl bridge failed ({ex.GetType().Name}).");
        }

        var devices = new List<HardwareDevice>();
        var sensors = new List<SensorDescriptor>();
        var readings = new List<SensorReading>();

        var parsed = !string.IsNullOrWhiteSpace(probe.Json)
            ? ParseStatusJson(probe.Json!)
            : [];

        for (var dIdx = 0; dIdx < parsed.Count; dIdx++)
        {
            var sample = parsed[dIdx];
            var devSlug = SanitizeSlug(sample.Description, $"cooler-{dIdx}");
            var deviceId = $"{ProviderId}/{dIdx}-{devSlug}";
            var caps = HardwareCapability.Inventory | HardwareCapability.Telemetry;
            var devSensors = new List<(SensorDescriptor Descriptor, SensorReading Reading)>();

            for (var mIdx = 0; mIdx < sample.Metrics.Count; mIdx++)
            {
                var metric = sample.Metrics[mIdx];
                if (!double.IsFinite(metric.Value))
                {
                    continue;
                }

                if (!TryClassifyMetric(metric.Key, metric.Unit, out var kind, out var unit, out var min, out var max, out var cap))
                {
                    continue;
                }

                caps |= cap;
                var metricSlug = SanitizeSlug(metric.Key, $"metric-{mIdx}");
                var sensorId = $"{deviceId}/{mIdx}-{metricSlug}";
                var descriptor = new SensorDescriptor(
                    sensorId,
                    deviceId,
                    $"{sample.Description} · {metric.Key}",
                    kind,
                    unit,
                    min,
                    max);
                var reading = new SensorReading(
                    sensorId,
                    metric.Value,
                    SensorQuality.Good,
                    now);
                devSensors.Add((descriptor, reading));
            }

            if (devSensors.Count == 0)
            {
                continue;
            }

            devices.Add(new HardwareDevice(
                deviceId,
                ProviderId,
                sample.Description,
                HardwareDeviceKind.CoolingDevice,
                caps,
                properties: new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["source"] = "liquidctl status --json (read-only)",
                }));
            foreach (var pair in devSensors)
            {
                sensors.Add(pair.Descriptor);
                readings.Add(pair.Reading);
            }
        }

        var health = readings.Count > 0 ? ProviderHealth.Healthy : ProviderHealth.Unavailable;
        var diag = readings.Count > 0
            ? $"{devices.Count.ToString(CultureInfo.InvariantCulture)} cooler(s), {readings.Count.ToString(CultureInfo.InvariantCulture)} sensor(s) via liquidctl."
            : probe.Diagnostic ?? (probe.Installed
                ? "liquidctl detected, but no supported USB AIO/controller devices reported status."
                : "liquidctl not installed (optional external AIO liquid-cooling bridge).");

        var snapshot = new HardwareSnapshot(
            Interlocked.Increment(ref _sequence),
            now,
            devices,
            sensors,
            readings,
            [new ProviderStatus(ProviderId, DisplayName, health, diag)]);

        lock (_cacheGate)
        {
            _cachedSnapshot = snapshot;
            _nextProbeAt = now + (probe.Installed ? PollCadence : MissingBinaryRecheck);
        }

        return snapshot;
    }

    internal static IReadOnlyList<LiquidctlDeviceSample> ParseStatusJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json) || Encoding.UTF8.GetByteCount(json) > MaxJsonBytes)
        {
            return [];
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            var list = new List<LiquidctlDeviceSample>();
            foreach (var elem in doc.RootElement.EnumerateArray())
            {
                if (elem.ValueKind != JsonValueKind.Object) continue;
                var desc = elem.TryGetProperty("description", out var descProp) && descProp.ValueKind == JsonValueKind.String
                    ? descProp.GetString()?.Trim()
                    : null;
                if (string.IsNullOrWhiteSpace(desc)) desc = "Liquid Cooler";

                if (!elem.TryGetProperty("status", out var statusProp) || statusProp.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                var metrics = new List<LiquidctlMetricSample>();
                foreach (var item in statusProp.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    var key = item.TryGetProperty("key", out var kProp) && kProp.ValueKind == JsonValueKind.String
                        ? kProp.GetString()?.Trim()
                        : null;
                    if (string.IsNullOrWhiteSpace(key) || !item.TryGetProperty("value", out var vProp))
                    {
                        continue;
                    }

                    double? val = vProp.ValueKind switch
                    {
                        JsonValueKind.Number when vProp.TryGetDouble(out var d) => d,
                        JsonValueKind.String when double.TryParse(vProp.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var s) => s,
                        _ => null,
                    };
                    if (val is not { } number || !double.IsFinite(number))
                    {
                        continue;
                    }

                    var unit = item.TryGetProperty("unit", out var uProp) && uProp.ValueKind == JsonValueKind.String
                        ? (uProp.GetString()?.Trim() ?? string.Empty)
                        : string.Empty;
                    metrics.Add(new LiquidctlMetricSample(key!, number, unit));
                }

                if (metrics.Count > 0)
                {
                    list.Add(new LiquidctlDeviceSample(desc!, metrics));
                }
            }

            return list;
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static bool TryClassifyMetric(
        string key,
        string unitRaw,
        out SensorKind kind,
        out SensorUnit unit,
        out double min,
        out double max,
        out HardwareCapability capability)
    {
        var u = unitRaw.Trim().ToLowerInvariant();
        if (u is "°c" or "degc" or "c" || key.Contains("temperature", StringComparison.OrdinalIgnoreCase))
        {
            kind = SensorKind.Temperature;
            unit = SensorUnit.Celsius;
            min = -20;
            max = 110;
            capability = HardwareCapability.Temperature;
            return true;
        }

        if (u == "rpm" || key.Contains("speed", StringComparison.OrdinalIgnoreCase) && !u.Contains('%'))
        {
            kind = SensorKind.FanSpeed;
            unit = SensorUnit.RevolutionsPerMinute;
            min = 0;
            max = 10_000;
            capability = HardwareCapability.FanSpeed;
            return true;
        }

        if (u == "%" || key.Contains("duty", StringComparison.OrdinalIgnoreCase))
        {
            kind = SensorKind.Utilization;
            unit = SensorUnit.Percent;
            min = 0;
            max = 100;
            capability = HardwareCapability.Utilization;
            return true;
        }

        if (u == "w")
        {
            kind = SensorKind.Power;
            unit = SensorUnit.Watt;
            min = 0;
            max = 2000;
            capability = HardwareCapability.Power;
            return true;
        }

        if (u == "v")
        {
            kind = SensorKind.Voltage;
            unit = SensorUnit.Volt;
            min = 0;
            max = 24;
            capability = HardwareCapability.Voltage;
            return true;
        }

        if (u == "a")
        {
            kind = SensorKind.Current;
            unit = SensorUnit.Ampere;
            min = 0;
            max = 200;
            capability = HardwareCapability.Telemetry;
            return true;
        }

        kind = default;
        unit = default;
        min = 0;
        max = 0;
        capability = HardwareCapability.None;
        return false;
    }

    private static string SanitizeSlug(string text, string fallback)
    {
        var slug = Regex.Replace(text.ToLowerInvariant(), @"[^a-z0-9]+", "-").Trim('-');
        if (slug.Length == 0) return fallback;
        return slug.Length > 36 ? slug[..36].TrimEnd('-') : slug;
    }

    private static string? ResolveLiquidctlExecutable()
    {
        var exeName = OperatingSystem.IsWindows() ? "liquidctl.exe" : "liquidctl";
        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                var candidate = Path.Combine(dir, exeName);
                if (File.Exists(candidate)) return candidate;
            }
            catch
            {
            }
        }

        if (OperatingSystem.IsWindows())
        {
            string[] winCandidates =
            [
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "liquidctl", "liquidctl.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "liquidctl", "liquidctl.exe"),
            ];
            return winCandidates.FirstOrDefault(File.Exists);
        }

        string[] linuxCandidates = ["/usr/bin/liquidctl", "/usr/local/bin/liquidctl"];
        return linuxCandidates.FirstOrDefault(File.Exists);
    }

    private static async Task<(bool Installed, string? Json, string? Diagnostic)> RunLiquidctlStatusAsync(CancellationToken cancellationToken)
    {
        var exe = ResolveLiquidctlExecutable();
        if (exe is null)
        {
            return (false, null, "liquidctl not installed (optional external AIO liquid-cooling bridge).");
        }

        var psi = new ProcessStartInfo
        {
            FileName = exe,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        psi.ArgumentList.Add("status");
        psi.ArgumentList.Add("--json");

        using var proc = Process.Start(psi);
        if (proc is null)
        {
            return (true, null, "liquidctl process failed to start.");
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromMilliseconds(1500));

        try
        {
            // Drain stderr concurrently so a verbose driver error cannot deadlock stdout reads.
            var errTask = proc.StandardError.ReadToEndAsync(timeoutCts.Token);
            var sb = new StringBuilder(4096);
            var buffer = new char[4096];
            var truncated = false;
            while (true)
            {
                var read = await proc.StandardOutput.ReadAsync(buffer.AsMemory(), timeoutCts.Token).ConfigureAwait(false);
                if (read <= 0) break;
                var remaining = MaxJsonBytes - sb.Length;
                if (remaining <= 0)
                {
                    truncated = true;
                    break;
                }
                if (read > remaining)
                {
                    sb.Append(buffer, 0, remaining);
                    truncated = true;
                    break;
                }
                sb.Append(buffer, 0, read);
            }
            if (truncated)
            {
                try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
                _ = errTask.ContinueWith(static t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                return (true, null, $"liquidctl output exceeded {MaxJsonBytes / 1024} KiB limit.");
            }
            await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            var err = await errTask.ConfigureAwait(false);
            if (proc.ExitCode != 0)
            {
                var msg = string.IsNullOrWhiteSpace(err) ? $"exit code {proc.ExitCode}" : err.Trim();
                if (msg.Length > 180) msg = msg[..180];
                return (true, null, $"liquidctl status exited ({msg}).");
            }
            return (true, sb.ToString(), null);
        }
        catch (OperationCanceledException)
        {
            try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { }
            if (cancellationToken.IsCancellationRequested) throw;
            return (true, null, "liquidctl status timed out after 1.5 s.");
        }
    }
}
