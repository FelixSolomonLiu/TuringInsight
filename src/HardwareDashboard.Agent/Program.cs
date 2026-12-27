// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Text;
using HardwareDashboard.Application;
using HardwareDashboard.Contracts;
using HardwareDashboard.Domain;

namespace HardwareDashboard.Agent;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        if (args.Length > 0 && args[0].StartsWith("--fan-", StringComparison.Ordinal))
            return await FanControlHost.RunAsync(args);

        if (!AgentOptions.TryParse(args, out var options, out var error))
        {
            Console.Error.WriteLine(error);
            PrintUsage(Console.Error);
            return 2;
        }

        if (options.ShowHelp)
        {
            PrintUsage(Console.Out);
            return 0;
        }

        // `--once` and the normal console stream are short-lived diagnostic commands. Only the
        // long-running pipe service needs a session-wide lease. The lease is held by the Agent,
        // rather than by a UI window, so concurrent launches cannot create duplicate elevated
        // processes or contend for the fixed pipe name.
        using var serviceLease = options.PipeName is null ? null : TryAcquirePipeServiceLease(options.PipeName);
        if (options.PipeName is not null && serviceLease is null)
        {
            Console.Error.WriteLine($"{ProductBrand.AgentEnglishName} is already serving this session.");
            return 0;
        }

        using var shutdown = new CancellationTokenSource();
        if (options.ParentProcessId is { } parentProcessId)
        {
            _ = WatchParentAsync(parentProcessId, shutdown);
        }
        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            shutdown.Cancel();
        };

        if (options.ReplayPath is { } replayPath)
        {
            return await ReplayAsync(replayPath, options.Once, shutdown.Token);
        }

        if (options.ConnectPipeName is { } connectPipeName)
        {
            return await ReadLocalAgentAsync(connectPipeName, options.Once, shutdown.Token);
        }

        var providers = options.Local
            ? CreateLocalProviders()
            : new IHardwareProvider[] { new SimulatedHardwareProvider(options.Seed) };
        var coordinator = new SamplingCoordinator(
            providers,
            TimeSpan.FromMilliseconds(options.IntervalMilliseconds));

        Console.Error.WriteLine(
            $"{ProductBrand.AgentEnglishName} protocol {HardwareProtocol.Current} " +
            $"started in read-only {(options.Local ? "local telemetry" : "simulation")} mode " +
            $"({options.IntervalMilliseconds} ms).");

        try
        {
            if (options.Once)
            {
                if (options.Local)
                {
                    _ = await coordinator.CaptureOnceAsync(shutdown.Token);
                    await Task.Delay(options.IntervalMilliseconds, shutdown.Token);
                }

                var snapshot = await coordinator.CaptureOnceAsync(shutdown.Token);
                WriteSnapshot(snapshot.ToDto());
                return 0;
            }

            if (options.PipeName is not null)
            {
                Console.Error.WriteLine(
                    $"{ProductBrand.AgentEnglishName} serving current-user read-only IPC on '{options.PipeName}'.");
                var pipeServer = new LocalAgentPipeServer(
                    options.PipeName,
                    idleShutdownTimeout: TimeSpan.FromMilliseconds(options.IdleExitMilliseconds));
                await pipeServer
                    .RunAsync(token => coordinator.StreamAsync(token), shutdown.Token)
                    .ConfigureAwait(false);
                return 0;
            }

            await foreach (var snapshot in coordinator.StreamAsync(shutdown.Token))
            {
                WriteSnapshot(snapshot.ToDto());
            }

            return 0;
        }
        catch (OperationCanceledException) when (shutdown.IsCancellationRequested)
        {
            Console.Error.WriteLine($"{ProductBrand.AgentEnglishName} stopped.");
            return 0;
        }
        finally
        {
            try
            {
                await coordinator.DisposeProvidersWhenIdleAsync().WaitAsync(TimeSpan.FromMilliseconds(500));
            }
            catch (TimeoutException)
            {
                // The process owns these adapters. Windows releases native handles
                // when the process exits if a provider never returns.
                Console.Error.WriteLine("A provider was still finishing a capture at shutdown.");
            }
        }
    }

    private static async Task<int> ReadLocalAgentAsync(
        string pipeName, bool once, CancellationToken cancellationToken)
    {
        try
        {
            await using var client = new LocalAgentPipeClient(pipeName, "TuringInsight.Agent CLI");
            do
            {
                var snapshot = await client.ReadSnapshotAsync(cancellationToken);
                WriteSnapshot(snapshot.ToDto());
            }
            while (!once && !cancellationToken.IsCancellationRequested);

            return 0;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return 0;
        }
        catch (Exception error) when (error is IOException or ArgumentException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine("The local read-only Agent connection failed.");
            return 2;
        }
    }

    private static async Task<int> ReplayAsync(string path, bool once, CancellationToken cancellationToken)
    {
        try
        {
            await using var stream = File.OpenRead(path);
            var emitted = false;
            Console.Error.WriteLine("Offline replay. Snapshot timestamps are from the recording.");
            await foreach (var snapshot in SnapshotReplay.ReadRecordingAsync(stream, cancellationToken))
            {
                WriteSnapshot(snapshot.ToDto());
                emitted = true;
                if (once)
                {
                    break;
                }
            }

            if (!emitted)
            {
                throw new InvalidDataException("The recording did not contain a snapshot.");
            }

            return 0;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return 0;
        }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException
            or ArgumentException or NotSupportedException or System.Text.Json.JsonException)
        {
            Console.Error.WriteLine(error is InvalidDataException ? error.Message : "Cannot open the recording.");
            return 2;
        }
    }

    private static IHardwareProvider[] CreateLocalProviders()
    {
        var providers = new List<IHardwareProvider>
        {
            new RuntimeSystemTelemetryProvider(),
        };
        if (OperatingSystem.IsWindows())
        {
            providers.Add(new RuntimeProcessorClockTelemetryProvider());
            providers.Add(new RuntimeGpuTelemetryProvider());
            providers.Add(new RuntimeMemoryModuleTelemetryProvider());
            providers.Add(new RuntimeStorageTelemetryProvider());
            providers.Add(new RuntimeStorageHealthTelemetryProvider());
            providers.Add(new RuntimeLenovoLegionTelemetryProvider());
            providers.Add(new RuntimeLibreHardwareMonitorProvider());
            providers.Add(new LibreHardwareMonitorLoopbackProvider());
            providers.Add(new LiquidctlExternalProvider());
        }
        else if (OperatingSystem.IsLinux())
        {
            providers.Add(new RuntimeProcessorClockTelemetryProvider());
            providers.Add(new RuntimeGpuTelemetryProvider());
            providers.Add(new RuntimeStorageTelemetryProvider());
            providers.Add(new HardwareDashboard.Application.Linux.LinuxStorageHealthProvider());
            providers.Add(new HardwareDashboard.Application.Linux.LinuxHwmonTelemetryProvider());
            providers.Add(new LiquidctlExternalProvider());
        }

        return [.. providers];
    }

    private static async Task WatchParentAsync(int parentProcessId, CancellationTokenSource shutdown)
    {
        try
        {
            using var parent = Process.GetProcessById(parentProcessId);
            if (!parent.HasExited)
            {
                await parent.WaitForExitAsync(shutdown.Token).ConfigureAwait(false);
            }
            shutdown.Cancel();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or ObjectDisposedException or System.ComponentModel.Win32Exception)
        {
            try { shutdown.Cancel(); } catch (ObjectDisposedException) { }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private static IDisposable? TryAcquirePipeServiceLease(string pipeName)
    {
        if (!OperatingSystem.IsWindows())
        {
            try
            {
                var safeName = new string(pipeName.Select(static c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray());
                var runtimeDir = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
                var baseDir = !string.IsNullOrWhiteSpace(runtimeDir) && Directory.Exists(runtimeDir)
                    ? runtimeDir
                    : Path.GetTempPath();
                var lockPath = Path.Combine(baseDir, $"{ProductBrand.AgentInstanceId}.{safeName}.lock");
                return new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException)
            {
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }
        }

        Mutex? lease = null;
        try
        {
            lease = new Mutex(
                initiallyOwned: true,
                name: $"Local\\{ProductBrand.AgentInstanceId}.{pipeName}",
                createdNew: out var createdNew);
            if (createdNew)
            {
                return lease;
            }
        }
        catch (UnauthorizedAccessException)
        {
            // A second service must never be started when the existing lease is protected by a
            // different integrity level. Treat it as already owned and let the UI reuse its pipe.
        }

        lease?.Dispose();
        return null;
    }

    private static void WriteSnapshot(HardwareSnapshotDto snapshot) =>
        Console.Out.WriteLine(HardwareJsonCodec.SerializeSnapshot(snapshot));

    private static void PrintUsage(TextWriter writer)
    {
        writer.WriteLine($"{ProductBrand.AgentEnglishName} — safe read-only development agent");
        writer.WriteLine();
        writer.WriteLine("Usage:");
        writer.WriteLine($"  {ProductBrand.AgentEnglishName} [--stream] [--interval-ms 1000] [--seed 0]");
        writer.WriteLine($"  {ProductBrand.AgentEnglishName} --once [--seed 0]");
        writer.WriteLine($"  {ProductBrand.AgentEnglishName} --local --once [--interval-ms 1000]");
        writer.WriteLine($"  {ProductBrand.AgentEnglishName} --local --pipe {ProductBrand.AgentPipeName} [--parent-pid PID] [--interval-ms 1000]");
        writer.WriteLine();
        writer.WriteLine("Options:");
        writer.WriteLine("  --once              Emit one JSON snapshot and exit.");
        writer.WriteLine("  --stream            Emit newline-delimited JSON until cancelled (default).");
        writer.WriteLine("  --replay PATH       Read a local JSON/NDJSON recording and emit its original snapshots.");
        writer.WriteLine("  --connect NAME      Read the named local Agent pipe and emit JSON snapshots.");
        writer.WriteLine("  --interval-ms N     Sampling interval from 200 to 60000 ms.");
        writer.WriteLine("  --seed N            Deterministic simulator seed.");
        writer.WriteLine("  --local             Use supported local read-only providers instead of simulation.");
        writer.WriteLine("  --pipe NAME         Serve a current-user Windows named-pipe snapshot stream.");
        writer.WriteLine("  --parent-pid PID    Exit automatically when this parent process exits.");
        writer.WriteLine("  --idle-exit-ms N    Exit when no dashboard reconnects within N ms (5000-300000).");
        writer.WriteLine("  -h, --help          Show this help text.");
        writer.WriteLine("  --fan-probe         Read actual fan-control capabilities (Windows only).");
        writer.WriteLine("  --fan-control-session  Explicit optional control protocol over private inherited streams.");
        writer.WriteLine();
        writer.WriteLine(
            "Normal snapshot/pipe modes remain read-only. The separate --fan-control-session mode " +
            "accepts explicit bounded writes only after per-channel validation and recovery-guardian startup.");
    }

    private sealed record AgentOptions(
        bool Once,
        bool ShowHelp,
        bool Local,
        string? PipeName,
        string? ReplayPath,
        string? ConnectPipeName,
        int? ParentProcessId,
        int IntervalMilliseconds,
        int IdleExitMilliseconds,
        int Seed)
    {
        public static bool TryParse(
            IReadOnlyList<string> args,
            out AgentOptions options,
            out string? error)
        {
            var once = false;
            var showHelp = false;
            var local = false;
            string? pipeName = null;
            string? replayPath = null;
            string? connectPipeName = null;
            int? parentProcessId = null;
            var intervalMilliseconds = 1_000;
            var idleExitMilliseconds = 30_000;
            var seed = 0;

            for (var index = 0; index < args.Count; index++)
            {
                switch (args[index])
                {
                    case "--once":
                        once = true;
                        break;
                    case "--stream":
                        once = false;
                        break;
                    case "--local":
                        local = true;
                        break;
                    case "--replay":
                        if (index + 1 >= args.Count || string.IsNullOrWhiteSpace(args[index + 1]))
                        {
                            options = Default;
                            error = "--replay requires a file path.";
                            return false;
                        }
                        replayPath = args[++index];
                        break;
                    case "--pipe":
                        if (index + 1 >= args.Count || string.IsNullOrWhiteSpace(args[index + 1]))
                        {
                            options = Default;
                            error = "--pipe requires a non-empty local pipe name.";
                            return false;
                        }

                        pipeName = args[++index];
                        break;
                    case "--connect":
                        if (index + 1 >= args.Count || string.IsNullOrWhiteSpace(args[index + 1]))
                        {
                            options = Default;
                            error = "--connect requires a non-empty local pipe name.";
                            return false;
                        }
                        connectPipeName = args[++index];
                        break;
                    case "--parent-pid":
                        if (!TryReadInt(args, ref index, out var parentId) || parentId <= 0)
                        {
                            options = Default;
                            error = "--parent-pid requires a positive process identifier.";
                            return false;
                        }

                        parentProcessId = parentId;
                        break;
                    case "-h":
                    case "--help":
                        showHelp = true;
                        break;
                    case "--interval-ms":
                        if (!TryReadInt(args, ref index, out intervalMilliseconds))
                        {
                            options = Default;
                            error = "--interval-ms requires an integer value.";
                            return false;
                        }

                        if (intervalMilliseconds is < 200 or > 60_000)
                        {
                            options = Default;
                            error = "--interval-ms must be between 200 and 60000.";
                            return false;
                        }

                        break;
                    case "--idle-exit-ms":
                        if (!TryReadInt(args, ref index, out idleExitMilliseconds) ||
                            idleExitMilliseconds is < 5_000 or > 300_000)
                        {
                            options = Default;
                            error = "--idle-exit-ms must be between 5000 and 300000.";
                            return false;
                        }

                        break;
                    case "--seed":
                        if (!TryReadInt(args, ref index, out seed))
                        {
                            options = Default;
                            error = "--seed requires an integer value.";
                            return false;
                        }

                        break;
                    default:
                        options = Default;
                        error = $"Unknown option: {args[index]}";
                        return false;
                }
            }

            if (once && pipeName is not null)
            {
                options = Default;
                error = "--once and --pipe cannot be used together.";
                return false;
            }

            if (replayPath is not null && (local || pipeName is not null))
            {
                options = Default;
                error = "--replay cannot be combined with live providers or a named pipe.";
                return false;
            }

            if (connectPipeName is not null && (local || pipeName is not null || replayPath is not null))
            {
                options = Default;
                error = "--connect cannot be combined with a local provider, pipe server, or replay.";
                return false;
            }

            if ((pipeName is not null || connectPipeName is not null) && !OperatingSystem.IsWindows() && !OperatingSystem.IsLinux())
            {
                options = Default;
                error = "Local Agent IPC pipes are available on Windows and Linux.";
                return false;
            }

            options = new AgentOptions(once, showHelp, local, pipeName, replayPath, connectPipeName, parentProcessId, intervalMilliseconds, idleExitMilliseconds, seed);
            error = null;
            return true;
        }

        private static AgentOptions Default { get; } = new(false, false, false, null, null, null, null, 1_000, 30_000, 0);

        private static bool TryReadInt(
            IReadOnlyList<string> args,
            ref int index,
            out int value)
        {
            value = default;
            if (index + 1 >= args.Count || !int.TryParse(args[index + 1], out value))
            {
                return false;
            }

            index++;
            return true;
        }
    }
}
