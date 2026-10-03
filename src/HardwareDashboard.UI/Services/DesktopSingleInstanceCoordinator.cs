// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Pipes;
using HardwareDashboard.Contracts;

namespace HardwareDashboard.UI.Services;

/// <summary>
/// Coordinates one dashboard UI process per interactive Windows session. A later launch asks
/// the first process to show its window, then exits before it can contend for shared settings,
/// history storage, or the fixed local Agent pipe.
/// </summary>
public sealed class DesktopSingleInstanceCoordinator : IDisposable
{
    public const string DefaultInstanceId = ProductBrand.InstanceId;

    private const byte ActivationRequest = 1;
    private static readonly TimeSpan DefaultActivationTimeout = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan ActivationRequestTimeout = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(75);
    private static readonly ConcurrentDictionary<string, byte> ProcessLeases = new(StringComparer.Ordinal);

    private readonly object _listenerGate = new();
    private readonly string _instanceId;
    private readonly bool _ownsMutex;
    private readonly string? _activationPipeName;
    private Mutex? _mutex;
    private CancellationTokenSource? _listenerCancellation;
    private Task? _listenerTask;
    private int _disposed;

    private DesktopSingleInstanceCoordinator(
        string instanceId,
        Mutex? mutex,
        string? activationPipeName,
        bool ownsMutex,
        bool existingInstanceActivationRequested)
    {
        _instanceId = instanceId;
        _mutex = mutex;
        _activationPipeName = activationPipeName;
        _ownsMutex = ownsMutex;
        ExistingInstanceActivationRequested = existingInstanceActivationRequested;
    }

    /// <summary>
    /// True only for the process that owns the per-session mutex and may create the main window.
    /// </summary>
    public bool IsPrimaryInstance => _ownsMutex;

    /// <summary>
    /// True when this non-primary launch delivered a best-effort activation request to the owner.
    /// </summary>
    public bool ExistingInstanceActivationRequested { get; }

    /// <summary>
    /// Acquires the UI instance lease, or asks the lease owner to present its existing window.
    /// Non-Windows builds remain usable for development and do not apply this Windows-only lease.
    /// </summary>
    public static DesktopSingleInstanceCoordinator AcquireOrActivateExisting(
        string instanceId = DefaultInstanceId,
        TimeSpan? activationTimeout = null)
    {
        ValidateInstanceId(instanceId);
        var timeout = ValidateActivationTimeout(activationTimeout ?? DefaultActivationTimeout);
        if (!OperatingSystem.IsWindows())
        {
            return new DesktopSingleInstanceCoordinator(instanceId, null, null, ownsMutex: true, false);
        }

        Mutex? mutex = null;
        try
        {
            mutex = new Mutex(initiallyOwned: false, $"Local\\{instanceId}", out _);
            // Mutex ownership is recursive for the same thread. The process-local lease guard
            // keeps an in-process second launch from accidentally acquiring the same lease again
            // (the integration test and designer can both instantiate Program on one thread).
            if (!ProcessLeases.ContainsKey(instanceId) && TryAcquireMutex(mutex))
            {
                ProcessLeases[instanceId] = 0;
                return new DesktopSingleInstanceCoordinator(
                    instanceId,
                    mutex,
                    CreateActivationPipeName(instanceId),
                    ownsMutex: true,
                    existingInstanceActivationRequested: false);
            }

            var activationRequested = TryRequestActivation(
                CreateActivationPipeName(instanceId),
                timeout);
            return new DesktopSingleInstanceCoordinator(
                instanceId,
                mutex,
                activationPipeName: null,
                ownsMutex: false,
                existingInstanceActivationRequested: activationRequested);
        }
        catch
        {
            mutex?.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Starts the local activation endpoint after the primary process has a window that can be
    /// shown. It is intentionally unavailable to secondary launches.
    /// </summary>
    public void StartActivationListener(Action activationRequested)
    {
        ArgumentNullException.ThrowIfNull(activationRequested);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (!IsPrimaryInstance || !OperatingSystem.IsWindows() || _activationPipeName is null)
        {
            return;
        }

        lock (_listenerGate)
        {
            if (_listenerTask is not null)
            {
                return;
            }

            var cancellation = new CancellationTokenSource();
            _listenerCancellation = cancellation;
            _listenerTask = Task.Run(() => ListenAsync(_activationPipeName, activationRequested, cancellation.Token));
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        CancellationTokenSource? listenerCancellation;
        Task? listenerTask;
        lock (_listenerGate)
        {
            listenerCancellation = _listenerCancellation;
            listenerTask = _listenerTask;
            _listenerCancellation = null;
            _listenerTask = null;
        }

        if (listenerCancellation is not null)
        {
            listenerCancellation.Cancel();
            if (listenerTask is null)
            {
                listenerCancellation.Dispose();
            }
            else
            {
                _ = listenerTask.ContinueWith(
                    static (_, state) => ((CancellationTokenSource)state!).Dispose(),
                    listenerCancellation,
                    CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default);
            }
        }

        var mutex = Interlocked.Exchange(ref _mutex, null);
        if (mutex is null)
        {
            return;
        }

        if (_ownsMutex)
        {
            try
            {
                mutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // The owner thread already released the mutex during process shutdown.
            }
        }

        mutex.Dispose();
        if (_ownsMutex)
        {
            ProcessLeases.TryRemove(_instanceId, out _);
        }
    }

    private static async Task ListenAsync(
        string pipeName,
        Action activationRequested,
        CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            await using var pipe = new NamedPipeServerStream(
                pipeName,
                PipeDirection.In,
                1,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

            try
            {
                await pipe.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
                using var requestCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                requestCancellation.CancelAfter(ActivationRequestTimeout);
                var request = new byte[1];
                var received = await pipe.ReadAsync(request, requestCancellation.Token).ConfigureAwait(false);
                if (received == 1 && request[0] == ActivationRequest)
                {
                    try
                    {
                        activationRequested();
                    }
                    catch (Exception)
                    {
                        // A shutdown race in the UI must not disable future activation requests.
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (OperationCanceledException)
            {
                // A malformed or incomplete activation request is discarded.
            }
            catch (Exception exception) when (IsExpectedPipeException(exception))
            {
                // A secondary launch can exit while its activation byte is in transit.
            }
        }
    }

    private static bool TryAcquireMutex(Mutex mutex)
    {
        try
        {
            return mutex.WaitOne(0);
        }
        catch (AbandonedMutexException)
        {
            // Windows grants ownership to this caller after abandonment, so it is safe to
            // recover the lease rather than leave the application unable to launch.
            return true;
        }
    }

    private static bool TryRequestActivation(string pipeName, TimeSpan timeout)
    {
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < timeout)
        {
            var remaining = timeout - stopwatch.Elapsed;
            var attemptMilliseconds = Math.Max(1, (int)Math.Min(250, Math.Ceiling(remaining.TotalMilliseconds)));
            try
            {
                using var pipe = new NamedPipeClientStream(
                    ".",
                    pipeName,
                    PipeDirection.Out,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                pipe.Connect(attemptMilliseconds);
                pipe.WriteByte(ActivationRequest);
                pipe.Flush();
                return true;
            }
            catch (Exception exception) when (IsExpectedPipeException(exception))
            {
                if (stopwatch.Elapsed >= timeout)
                {
                    break;
                }

                var delayMilliseconds = Math.Max(
                    1,
                    (int)Math.Min(RetryDelay.TotalMilliseconds, (timeout - stopwatch.Elapsed).TotalMilliseconds));
                Thread.Sleep(delayMilliseconds);
            }
        }

        return false;
    }

    private static bool IsExpectedPipeException(Exception exception) => exception is IOException
        or EndOfStreamException
        or TimeoutException
        or UnauthorizedAccessException
        or ObjectDisposedException;

    private static string CreateActivationPipeName(string instanceId) => $"{instanceId}.Activate";

    private static TimeSpan ValidateActivationTimeout(TimeSpan timeout)
    {
        if (timeout <= TimeSpan.Zero || timeout > TimeSpan.FromSeconds(10))
        {
            throw new ArgumentOutOfRangeException(
                nameof(timeout),
                timeout,
                "The activation timeout must be greater than zero and no longer than ten seconds.");
        }

        return timeout;
    }

    private static void ValidateInstanceId(string instanceId)
    {
        if (string.IsNullOrWhiteSpace(instanceId) || instanceId.Length > 96 ||
            instanceId.Any(static character => !(char.IsAsciiLetterOrDigit(character) ||
                character is '.' or '-' or '_')))
        {
            throw new ArgumentException(
                "The instance id must be 1-96 ASCII letters, digits, dots, hyphens, or underscores.",
                nameof(instanceId));
        }
    }
}
