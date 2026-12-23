// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using HardwareDashboard.Contracts;
using HardwareDashboard.Domain;

namespace HardwareDashboard.Application;

/// <summary>
/// Hosts a read-only hardware snapshot stream on a current-user Windows named pipe.
/// The server never accepts control commands and each client must complete a bounded handshake.
/// </summary>
public sealed class LocalAgentPipeServer
{
    private static readonly TimeSpan DefaultHandshakeTimeout = TimeSpan.FromSeconds(5);

    private readonly string _pipeName;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _handshakeTimeout;
    private readonly TimeSpan? _idleShutdownTimeout;

    public LocalAgentPipeServer(
        string pipeName,
        TimeProvider? timeProvider = null,
        TimeSpan? handshakeTimeout = null,
        TimeSpan? idleShutdownTimeout = null)
    {
        _pipeName = ValidatePipeName(pipeName);
        _timeProvider = timeProvider ?? TimeProvider.System;
        _handshakeTimeout = ValidateHandshakeTimeout(handshakeTimeout ?? DefaultHandshakeTimeout);
        _idleShutdownTimeout = idleShutdownTimeout is null
            ? null
            : ValidateIdleShutdownTimeout(idleShutdownTimeout.Value);
    }

    public string PipeName => _pipeName;

    public async Task RunAsync(
        Func<CancellationToken, IAsyncEnumerable<HardwareSnapshot>> snapshotSource,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshotSource);
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux())
        {
            throw new PlatformNotSupportedException("The local Agent pipe server is supported on Windows and Linux.");
        }

        while (!cancellationToken.IsCancellationRequested)
        {
            await using var pipe = CreatePipeServer(_pipeName);

            try
            {
                if (_idleShutdownTimeout is { } idleTimeout)
                {
                    using var connectCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    connectCancellation.CancelAfter(idleTimeout);
                    try
                    {
                        await pipe.WaitForConnectionAsync(connectCancellation.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                    {
                        // This Agent is intentionally scoped to one dashboard session. Once its
                        // dashboard has gone away, exit instead of leaving an elevated orphan
                        // process behind after a live sampling-interval restart.
                        return;
                    }
                }
                else
                {
                    await pipe.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
                }
                await ServeClientAsync(pipe, snapshotSource, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (OperationCanceledException)
            {
                // A client that connects but does not finish HELLO is discarded after the
                // handshake deadline. It must never terminate the long-running Agent.
            }
            catch (Exception exception) when (IsExpectedDisconnect(exception))
            {
                // A dashboard restart must not terminate the long-running Agent.
            }
        }
    }

    private static NamedPipeServerStream CreatePipeServer(string pipeName)
    {
        if (OperatingSystem.IsWindows())
        {
            return CreateWindowsPipeServer(pipeName);
        }

        return new NamedPipeServerStream(
            pipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
    }

    [SupportedOSPlatform("windows")]
    private static NamedPipeServerStream CreateWindowsPipeServer(string pipeName)
    {
        // Windows creates the desktop and elevated Agent tokens with different integrity SIDs, so
        // CurrentUserOnly cannot be used. An explicit account-only DACL keeps the pipe scoped to
        // this user; the client still has to pass the versioned read-only handshake.
        var security = new PipeSecurity();
        var userSid = WindowsIdentity.GetCurrent().User
            ?? throw new InvalidOperationException("The current Windows identity has no user SID.");
        security.SetSecurityDescriptorSddlForm($"D:(A;;GA;;;{userSid.Value})");
        return NamedPipeServerStreamAcl.Create(
            pipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,
            16 * 1024,
            16 * 1024,
            security,
            HandleInheritability.None,
            (PipeAccessRights)0);
    }

    private async Task ServeClientAsync(
        Stream pipe,
        Func<CancellationToken, IAsyncEnumerable<HardwareSnapshot>> snapshotSource,
        CancellationToken shutdownToken)
    {
        using var handshakeCancellation = CancellationTokenSource.CreateLinkedTokenSource(shutdownToken);
        handshakeCancellation.CancelAfter(_handshakeTimeout);
        var hello = await AgentPipeFrameCodec
            .ReadAsync<AgentPipeHelloDto>(pipe, handshakeCancellation.Token)
            .ConfigureAwait(false);
        EnsureHello(hello);

        var welcome = new AgentPipeWelcomeDto(
            HardwareProtocol.Current,
            ProductBrand.AgentEnglishName,
            ReadOnly: true,
            _timeProvider.GetUtcNow());
        await AgentPipeFrameCodec.WriteAsync(pipe, welcome, shutdownToken).ConfigureAwait(false);

        await foreach (var snapshot in snapshotSource(shutdownToken).WithCancellation(shutdownToken)
                           .ConfigureAwait(false))
        {
            await AgentPipeFrameCodec
                .WriteAsync(pipe, snapshot.ToDto(), shutdownToken)
                .ConfigureAwait(false);
        }
    }

    private static void EnsureHello(AgentPipeHelloDto hello)
    {
        ArgumentNullException.ThrowIfNull(hello);
        HardwareProtocol.EnsureCanRead(hello.ProtocolVersion);
        if (string.IsNullOrWhiteSpace(hello.ClientName) || hello.ClientName.Length > 128)
        {
            throw new InvalidDataException("The IPC client name is invalid.");
        }
    }

    private static bool IsExpectedDisconnect(Exception exception) => exception is IOException
        or EndOfStreamException
        or InvalidDataException
        or System.Text.Json.JsonException
        or NotSupportedException;

    private static TimeSpan ValidateHandshakeTimeout(TimeSpan timeout)
    {
        if (timeout <= TimeSpan.Zero || timeout > TimeSpan.FromMinutes(1))
        {
            throw new ArgumentOutOfRangeException(
                nameof(timeout),
                timeout,
                "The handshake timeout must be greater than zero and no longer than one minute.");
        }

        return timeout;
    }

    private static TimeSpan ValidateIdleShutdownTimeout(TimeSpan timeout)
    {
        if (timeout < TimeSpan.FromSeconds(5) || timeout > TimeSpan.FromMinutes(5))
        {
            throw new ArgumentOutOfRangeException(
                nameof(timeout),
                timeout,
                "The idle Agent shutdown timeout must be between 5 seconds and 5 minutes.");
        }

        return timeout;
    }

    internal static string ValidatePipeName(string pipeName)
    {
        if (string.IsNullOrWhiteSpace(pipeName) || pipeName.Length > 128 ||
            pipeName.IndexOfAny(['\\', '/', '\0']) >= 0)
        {
            throw new ArgumentException("The pipe name must be a non-empty local name no longer than 128 characters.", nameof(pipeName));
        }

        return pipeName;
    }
}

/// <summary>
/// Reads read-only snapshots from a local Agent. A broken connection is discarded so the next
/// caller can reconnect after the Agent or dashboard restarts.
/// </summary>
public sealed class LocalAgentPipeClient : IAsyncDisposable
{
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(5);

    private readonly string _pipeName;
    private readonly string _clientName;
    private readonly TimeSpan _snapshotTimeout;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private NamedPipeClientStream? _pipe;
    private long? _lastSequence;
    private bool _disposed;

    public LocalAgentPipeClient(
        string pipeName,
        string clientName = ProductBrand.UiEnglishName,
        TimeSpan? snapshotTimeout = null)
    {
        _pipeName = LocalAgentPipeServer.ValidatePipeName(pipeName);
        if (string.IsNullOrWhiteSpace(clientName) || clientName.Length > 128)
        {
            throw new ArgumentException("The client name must be between 1 and 128 characters.", nameof(clientName));
        }

        _clientName = clientName;
        // The standalone Agent allows intervals up to sixty seconds.
        _snapshotTimeout = snapshotTimeout ?? TimeSpan.FromSeconds(65);
        if (_snapshotTimeout <= TimeSpan.Zero || _snapshotTimeout > TimeSpan.FromMinutes(2))
        {
            throw new ArgumentOutOfRangeException(nameof(snapshotTimeout));
        }
    }

    public string PipeName => _pipeName;

    public async ValueTask<HardwareSnapshot> ReadSnapshotAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            operation.CancelAfter(HandshakeTimeout);
            try
            {
                await EnsureConnectedAsync(operation.Token).ConfigureAwait(false);
                operation.CancelAfter(_snapshotTimeout);
                var dto = await AgentPipeFrameCodec
                    .ReadAsync<HardwareSnapshotDto>(_pipe!, operation.Token)
                    .ConfigureAwait(false);
                var snapshot = dto.ToDomain();
                var age = DateTimeOffset.UtcNow - snapshot.CapturedAt;
                if (age > TimeSpan.FromSeconds(15) || age < TimeSpan.FromSeconds(-5) ||
                    (_lastSequence.HasValue && snapshot.Sequence <= _lastSequence.Value))
                {
                    throw new InvalidDataException("The local Agent returned a stale or out-of-order snapshot.");
                }

                _lastSequence = snapshot.Sequence;
                return snapshot;
            }
            catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
            {
                await DisconnectAsync().ConfigureAwait(false);
                throw new IOException(
                    "The local Agent did not complete a pipe operation before its deadline.",
                    new TimeoutException("Timed out waiting for the local Agent.", exception));
            }
            catch (OperationCanceledException)
            {
                // A cancelled partial frame cannot be reused as the start of a new frame.
                await DisconnectAsync().ConfigureAwait(false);
                throw;
            }
            catch (Exception exception) when (IsRecoverable(exception, cancellationToken))
            {
                await DisconnectAsync().ConfigureAwait(false);
                throw new IOException("The local Agent connection was interrupted; the next sample will reconnect.", exception);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            await DisconnectAsync().ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
            // A sampler that already captured this client can still be waiting on the
            // gate during replacement. It must be allowed to observe _disposed.
        }
    }

    private async Task EnsureConnectedAsync(CancellationToken cancellationToken)
    {
        if (_pipe?.IsConnected == true)
        {
            return;
        }

        await DisconnectAsync().ConfigureAwait(false);
        var pipe = new NamedPipeClientStream(
            ".",
            _pipeName,
            PipeDirection.InOut,
            PipeOptions.Asynchronous);
        try
        {
            using var connectCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            connectCancellation.CancelAfter(ConnectTimeout);
            await pipe.ConnectAsync(connectCancellation.Token).ConfigureAwait(false);
            await AgentPipeFrameCodec.WriteAsync(
                    pipe,
                    new AgentPipeHelloDto(HardwareProtocol.Current, _clientName),
                    cancellationToken)
                .ConfigureAwait(false);
            var welcome = await AgentPipeFrameCodec
                .ReadAsync<AgentPipeWelcomeDto>(pipe, cancellationToken)
                .ConfigureAwait(false);
            HardwareProtocol.EnsureCanRead(welcome.ProtocolVersion);
            if (!welcome.ReadOnly)
            {
                throw new InvalidDataException("The Agent did not confirm a read-only session.");
            }

            _pipe = pipe;
        }
        catch
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private async ValueTask DisconnectAsync()
    {
        _lastSequence = null;
        var pipe = Interlocked.Exchange(ref _pipe, null);
        if (pipe is not null)
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
        }
    }

    private static bool IsRecoverable(Exception exception, CancellationToken cancellationToken) =>
        !cancellationToken.IsCancellationRequested &&
        exception is IOException or EndOfStreamException or InvalidDataException or NotSupportedException
            or TimeoutException or System.Text.Json.JsonException;
}
