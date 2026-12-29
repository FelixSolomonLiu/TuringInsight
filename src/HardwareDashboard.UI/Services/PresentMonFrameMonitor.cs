// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace HardwareDashboard.UI.Services;

public sealed record PresentMonMetrics(
    double? Fps,
    double? OnePercentLowFps,
    double? FrameTimeMilliseconds,
    DateTimeOffset? FirstFrameAt,
    DateTimeOffset? LastFrameAt,
    int FrameCount,
    string State,
    string Diagnostic,
    double? PointOnePercentLowFps = null,
    double? P99FrameTimeMilliseconds = null,
    float[]? RecentFrameTimesMilliseconds = null,
    string? PresentMode = null,
    double? GpuBusyMilliseconds = null);

/// <summary>
/// Runs the audited standalone PresentMon console binary for one process and
/// aggregates its real CSV frame events in memory. No value is synthesized
/// while the ETW stream is absent or stale.
/// </summary>
public sealed class PresentMonFrameMonitor : IDisposable
{
    private const int MaximumBufferedFrames = 24_000;
    internal const string CaptureSessionName = "TuringInsight-FrameCapture";
    private static readonly TimeSpan Retention = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);
    private readonly object _gate = new();
    private readonly Queue<FrameSample> _samples = new();
    private Process? _process;
    private CancellationTokenSource? _captureCancellation;
    private Task? _readerTask;
    private string _state = "IDLE";
    private string _diagnostic = string.Empty;
    private string? _lastPresentMode;
    private int _targetProcessId;
    private int _legacyCleanupAttempted;
    private DateTimeOffset _lastStartAttempt = DateTimeOffset.MinValue;

    public string? ExecutablePath { get; } = ResolveExecutablePath();

    public bool IsAvailable => ExecutablePath is not null;

    public int TargetProcessId
    {
        get
        {
            lock (_gate)
            {
                return _targetProcessId;
            }
        }
    }

    public void Start(int processId)
    {
        if (processId <= 0)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        lock (_gate)
        {
            if (processId == _targetProcessId && IsProcessRunningUnsafe())
            {
                return;
            }

            if (processId == _targetProcessId && now - _lastStartAttempt < RetryDelay)
            {
                return;
            }

            _lastStartAttempt = now;
        }

        Stop();
        CleanupLegacyTraceSessionsOnce();
        lock (_gate)
        {
            _samples.Clear();
            _lastPresentMode = null;
            _targetProcessId = processId;
            _state = IsAvailable ? "STARTING" : "DEPENDENCY_MISSING";
            _diagnostic = IsAvailable ? string.Empty : "PresentMon executable was not found.";
        }

        if (ExecutablePath is null)
        {
            return;
        }

        var cancellation = new CancellationTokenSource();
        var startInfo = new ProcessStartInfo
        {
            FileName = ExecutablePath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        startInfo.ArgumentList.Add("--process_id");
        startInfo.ArgumentList.Add(processId.ToString(CultureInfo.InvariantCulture));
        startInfo.ArgumentList.Add("--output_stdout");
        startInfo.ArgumentList.Add("--no_console_stats");
        startInfo.ArgumentList.Add("--v1_metrics");
        // Prefer the frame interval that reached the display. Keeping presented
        // frames as a fallback avoids a blank HUD in titles that do not expose
        // display changes through the compositor. Do not exclude dropped frames:
        // filtering them can leave a real, low-FPS game with no CSV rows at all.
        // Omit --no_track_gpu so GPUBusy / MsGPUActive columns are populated for HUD diagnostic mode.
        startInfo.ArgumentList.Add("--no_track_input");
        startInfo.ArgumentList.Add("--set_circular_buffer_size");
        startInfo.ArgumentList.Add("32768");
        startInfo.ArgumentList.Add("--terminate_on_proc_exit");
        startInfo.ArgumentList.Add("--session_name");
        startInfo.ArgumentList.Add(CaptureSessionName);
        startInfo.ArgumentList.Add("--stop_existing_session");

        try
        {
            var process = Process.Start(startInfo);
            if (process is null)
            {
                SetFailure("ERROR", "PresentMon process could not be created.");
                cancellation.Dispose();
                return;
            }

            lock (_gate)
            {
                _process = process;
                _captureCancellation = cancellation;
                _readerTask = Task.Run(() => ReadAsync(process, cancellation.Token));
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException
            or System.ComponentModel.Win32Exception)
        {
            SetFailure(
                exception is System.ComponentModel.Win32Exception { NativeErrorCode: 5 }
                    ? "PERMISSION_REQUIRED"
                    : "ERROR",
                exception.Message);
            cancellation.Dispose();
        }
    }

    private readonly List<double> _recentScratch = [];
    private readonly List<double> _allScratch = [];
    private readonly List<float> _ringScratch = new(64);
    private readonly List<double> _gpuBusyScratch = [];

    public PresentMonMetrics GetMetrics(DateTimeOffset now)
    {
        lock (_gate)
        {
            TrimUnsafe(now);
            _recentScratch.Clear();
            _allScratch.Clear();
            _ringScratch.Clear();
            _gpuBusyScratch.Clear();
            double recentSum = 0d;
            DateTimeOffset? firstAt = null;
            DateTimeOffset? lastAt = null;
            var count = _samples.Count;
            var oneSecAgo = now - TimeSpan.FromSeconds(1);
            var fiveSecAgo = now - TimeSpan.FromSeconds(5);
            foreach (var sample in _samples)
            {
                firstAt ??= sample.CapturedAt;
                lastAt = sample.CapturedAt;
                var ft = sample.FrameTimeMilliseconds;
                if (ft is > 0.05 and < 1000)
                {
                    _allScratch.Add(ft);
                    if (sample.CapturedAt <= now && sample.CapturedAt >= fiveSecAgo)
                    {
                        _ringScratch.Add((float)ft);
                    }
                    if (sample.CapturedAt <= now && sample.CapturedAt >= oneSecAgo)
                    {
                        _recentScratch.Add(ft);
                        recentSum += ft;
                        if (sample.GpuBusyMilliseconds is > 0.01 and < 1000)
                        {
                            _gpuBusyScratch.Add(sample.GpuBusyMilliseconds.Value);
                        }
                    }
                }
            }

            float[]? recentRing = null;
            if (_ringScratch.Count >= 2)
            {
                var start = Math.Max(0, _ringScratch.Count - 60);
                var len = _ringScratch.Count - start;
                recentRing = new float[len];
                for (var i = 0; i < len; i++) recentRing[i] = _ringScratch[start + i];
            }
            double? gpuBusyAvg = _gpuBusyScratch.Count > 0 ? _gpuBusyScratch.Average() : null;

            var recentCount = _recentScratch.Count;
            var allCount = _allScratch.Count;
            double? frameTime = recentCount == 0 ? null : recentSum / recentCount;
            double? fps = frameTime is > 0 ? 1000d / frameTime.Value : null;
            double? onePercentLow = null;
            double? pointOnePercentLow = null;
            double? p99FrameTime = null;
            if (recentCount > 0 && allCount >= 30)
            {
                _allScratch.Sort();
                var worstCount = Math.Max(1, (int)Math.Ceiling(allCount * 0.01));
                double worstSum = 0d;
                for (var i = allCount - worstCount; i < allCount; i++) worstSum += _allScratch[i];
                var worstAverage = worstSum / worstCount;
                onePercentLow = worstAverage > 0 ? 1000d / worstAverage : null;

                var p99Index = Math.Clamp((int)Math.Floor((allCount - 1) * 0.99), 0, allCount - 1);
                p99FrameTime = _allScratch[p99Index];

                if (allCount >= 100)
                {
                    var worstPointOneCount = Math.Max(1, (int)Math.Ceiling(allCount * 0.001));
                    double worstP1Sum = 0d;
                    for (var i = allCount - worstPointOneCount; i < allCount; i++) worstP1Sum += _allScratch[i];
                    var worstPointOneAverage = worstP1Sum / worstPointOneCount;
                    pointOnePercentLow = worstPointOneAverage > 0 ? 1000d / worstPointOneAverage : null;
                }
            }

            return new PresentMonMetrics(
                fps,
                onePercentLow,
                frameTime,
                firstAt,
                lastAt,
                count,
                DescribeCaptureState(_state, count, recentCount),
                _diagnostic,
                pointOnePercentLow,
                p99FrameTime,
                recentRing,
                _lastPresentMode,
                gpuBusyAvg);
        }
    }

    internal static string DescribeCaptureState(string state, int frameCount, int recentFrameCount) => state switch
    {
        "STARTING" or "CAPTURING" when recentFrameCount == 0 && frameCount > 0 => "FRAME_STREAM_STALE",
        "STARTING" or "CAPTURING" when recentFrameCount == 0 => "WAITING_FOR_FRAMES",
        "ERROR" or "EXITED" => "CAPTURE_STOPPED",
        _ => state,
    };

    public void Stop()
    {
        CancellationTokenSource? cancellation;
        Process? process;
        Task? readerTask;
        lock (_gate)
        {
            cancellation = _captureCancellation;
            _captureCancellation = null;
            process = _process;
            _process = null;
            readerTask = _readerTask;
            _readerTask = null;
            _targetProcessId = 0;
            _samples.Clear();
            if (_state is not "DEPENDENCY_MISSING")
            {
                _state = "IDLE";
            }
        }

        cancellation?.Cancel();
        if (process is not null)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    process.WaitForExit(1500);
                }
            }
            catch (Exception exception) when (exception is InvalidOperationException
                or System.ComponentModel.Win32Exception
                or NotSupportedException)
            {
                // The capture is already stopping; cleanup must not crash the dashboard.
            }
        }

        var completed = true;
        if (readerTask is not null)
        {
            try
            {
                completed = readerTask.Wait(TimeSpan.FromMilliseconds(500));
            }
            catch
            {
                completed = true;
            }
        }

        if (completed)
        {
            process?.Dispose();
            cancellation?.Dispose();
        }
        else if (readerTask is not null)
        {
            _ = readerTask.ContinueWith(
                _ =>
                {
                    process?.Dispose();
                    cancellation?.Dispose();
                },
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
    }

    private async Task ReadAsync(Process process, CancellationToken cancellationToken)
    {
        var errorTask = ReadErrorsAsync(process.StandardError, cancellationToken);
        Dictionary<string, int>? columns = null;
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var line = await process.StandardOutput.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                if (line is null)
                {
                    break;
                }

                var values = ParseCsvLine(line);
                if (columns is null)
                {
                    if (!values.Contains("ProcessID", StringComparer.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    columns = values
                        .Select((value, index) => (value, index))
                        .GroupBy(static pair => pair.value, StringComparer.OrdinalIgnoreCase)
                        .ToDictionary(static group => group.Key, static group => group.First().index, StringComparer.OrdinalIgnoreCase);
                    lock (_gate)
                    {
                        if (cancellationToken.IsCancellationRequested) return;
                        _state = "CAPTURING";
                    }
                    continue;
                }

                if (!TryReadFrameTime(columns, values, out var frameTime))
                {
                    continue;
                }

                var presentMode = TryReadOptionalString(columns, values, PresentModeColumns);
                var gpuBusy = TryReadOptionalDouble(columns, values, GpuBusyColumns);
                var now = DateTimeOffset.UtcNow;
                lock (_gate)
                {
                    if (cancellationToken.IsCancellationRequested) return;
                    if (!string.IsNullOrWhiteSpace(presentMode))
                    {
                        _lastPresentMode = presentMode;
                    }
                    _samples.Enqueue(new FrameSample(now, frameTime, gpuBusy));
                    TrimUnsafe(now);
                    _state = "CAPTURING";
                }
            }

            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            if (!cancellationToken.IsCancellationRequested)
            {
                await errorTask.ConfigureAwait(false);
                var state = process.ExitCode == 0
                    ? "EXITED"
                    : process.ExitCode == 5 || _diagnostic.Contains("access denied", StringComparison.OrdinalIgnoreCase)
                    ? "PERMISSION_REQUIRED"
                    : _diagnostic.Contains("1450", StringComparison.OrdinalIgnoreCase)
                        ? "TRACE_SESSION_CONFLICT"
                        : "ERROR";
                lock (_gate)
                {
                    if (!cancellationToken.IsCancellationRequested) _state = state;
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or ObjectDisposedException)
        {
            lock (_gate)
            {
                if (!cancellationToken.IsCancellationRequested)
                {
                    _state = "ERROR";
                    _diagnostic = exception.Message;
                }
            }
        }
        finally
        {
            try
            {
                await errorTask.ConfigureAwait(false);
            }
            catch
            {
                // Observe stderr reader faults during teardown.
            }
        }
    }

    private async Task ReadErrorsAsync(StreamReader reader, CancellationToken cancellationToken)
    {
        var diagnostic = new StringBuilder();
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                if (line is null)
                {
                    break;
                }

                if (diagnostic.Length < 4096)
                {
                    diagnostic.AppendLine(line);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // Stream may be closed/disposed concurrently during Stop().
        }

        if (diagnostic.Length > 0)
        {
            lock (_gate)
            {
                if (!cancellationToken.IsCancellationRequested) _diagnostic = diagnostic.ToString().Trim();
            }
        }
    }

    private void TrimUnsafe(DateTimeOffset now)
    {
        while (_samples.Count > 0 &&
               (_samples.Count > MaximumBufferedFrames || now - _samples.Peek().CapturedAt > Retention))
        {
            _samples.Dequeue();
        }
    }

    private void SetFailure(string state, string diagnostic)
    {
        lock (_gate)
        {
            _state = state;
            _diagnostic = diagnostic;
        }
    }

    private bool IsProcessRunningUnsafe()
    {
        try
        {
            return _process is { HasExited: false };
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private void CleanupLegacyTraceSessionsOnce()
    {
        if (!OperatingSystem.IsWindows() || Interlocked.Exchange(ref _legacyCleanupAttempted, 1) != 0)
        {
            return;
        }

        var logman = Path.Combine(Environment.SystemDirectory, "logman.exe");
        if (!File.Exists(logman))
        {
            return;
        }

        try
        {
            var queryInfo = new ProcessStartInfo
            {
                FileName = logman,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            queryInfo.ArgumentList.Add("query");
            queryInfo.ArgumentList.Add("-ets");
            using var query = Process.Start(queryInfo);
            if (query is null)
            {
                return;
            }

            var outTask = query.StandardOutput.ReadToEndAsync();
            var errTask = query.StandardError.ReadToEndAsync();
            if (!query.WaitForExit(2000) || query.ExitCode != 0)
            {
                try { if (!query.HasExited) query.Kill(true); } catch { }
                return;
            }
            _ = errTask.GetAwaiter().GetResult();
            var output = outTask.GetAwaiter().GetResult();

            var legacySessions = output
                .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(static line => line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault())
                .Where(static name => name is not null &&
                    name.StartsWith("TuringInsight-", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(name, CaptureSessionName, StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            foreach (var sessionName in legacySessions)
            {
                StopTraceSession(ExecutablePath!, sessionName!);
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException
            or System.ComponentModel.Win32Exception
            or IOException
            or UnauthorizedAccessException)
        {
            // The stable session name and retry path still work even when a
            // legacy elevated trace cannot be cleaned from this user session.
        }
    }

    private static void StopTraceSession(string presentMon, string sessionName)
    {
        var stopInfo = new ProcessStartInfo
        {
            FileName = presentMon,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        stopInfo.ArgumentList.Add("--session_name");
        stopInfo.ArgumentList.Add(sessionName);
        stopInfo.ArgumentList.Add("--terminate_existing_session");
        using var stop = Process.Start(stopInfo);
        if (stop is null)
        {
            return;
        }

        var outTask = stop.StandardOutput.ReadToEndAsync();
        var errTask = stop.StandardError.ReadToEndAsync();
        if (!stop.WaitForExit(2000))
        {
            try { stop.Kill(true); } catch { }
            return;
        }
        _ = outTask.GetAwaiter().GetResult();
        _ = errTask.GetAwaiter().GetResult();
    }

    private static readonly string[] FrameTimeColumns = ["MsBetweenDisplayChange", "MsBetweenPresents", "msBetweenPresents"];
    private static readonly string[] PresentModeColumns = ["PresentMode", "presentMode"];
    private static readonly string[] GpuBusyColumns = ["GPUBusy", "MsGPUActive", "msGPUActive"];

    internal static string? TryReadOptionalString(
        IReadOnlyDictionary<string, int> columns,
        IReadOnlyList<string> values,
        IReadOnlyList<string> candidates)
    {
        foreach (var name in candidates)
        {
            if (columns.TryGetValue(name, out var index) && index < values.Count)
            {
                var raw = values[index].Trim();
                if (raw.Length > 0 && !string.Equals(raw, "NA", StringComparison.OrdinalIgnoreCase))
                {
                    return raw.Length > 31 ? raw[..31] : raw;
                }
            }
        }
        return null;
    }

    internal static double? TryReadOptionalDouble(
        IReadOnlyDictionary<string, int> columns,
        IReadOnlyList<string> values,
        IReadOnlyList<string> candidates)
    {
        foreach (var name in candidates)
        {
            if (columns.TryGetValue(name, out var index) && index < values.Count &&
                double.TryParse(values[index], NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) &&
                double.IsFinite(parsed) && parsed > 0)
            {
                return parsed;
            }
        }
        return null;
    }

    internal static bool TryReadFrameTime(
        IReadOnlyDictionary<string, int> columns,
        IReadOnlyList<string> values,
        out double frameTime)
    {
        foreach (var name in FrameTimeColumns)
        {
            if (columns.TryGetValue(name, out var index) && index < values.Count &&
                double.TryParse(values[index], NumberStyles.Float, CultureInfo.InvariantCulture, out frameTime) &&
                double.IsFinite(frameTime) && frameTime > 0)
            {
                return true;
            }
        }

        frameTime = 0;
        return false;
    }

    internal static IReadOnlyList<string> ParseCsvLine(string line)
    {
        var values = new List<string>();
        var builder = new StringBuilder();
        var quoted = false;
        for (var index = 0; index < line.Length; index++)
        {
            var character = line[index];
            if (character == '"')
            {
                if (quoted && index + 1 < line.Length && line[index + 1] == '"')
                {
                    builder.Append('"');
                    index++;
                }
                else
                {
                    quoted = !quoted;
                }
            }
            else if (character == ',' && !quoted)
            {
                values.Add(builder.ToString());
                builder.Clear();
            }
            else
            {
                builder.Append(character);
            }
        }

        values.Add(builder.ToString());
        return values;
    }

    private static string? ResolveExecutablePath()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "Tools", "PresentMon", "PresentMon-2.6.0-x64.exe"),
            Path.Combine(AppContext.BaseDirectory, "PresentMon-2.6.0-x64.exe"),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "tools", "PresentMon", "PresentMon-2.6.0-x64.exe")),
        };
        return candidates.FirstOrDefault(File.Exists);
    }

    public void Dispose()
    {
        Stop();
        _readerTask = null;
    }

    private readonly record struct FrameSample(
        DateTimeOffset CapturedAt,
        double FrameTimeMilliseconds,
        double? GpuBusyMilliseconds = null);
}
