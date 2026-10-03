// SPDX-License-Identifier: GPL-3.0-or-later

using System.Buffers.Binary;
using System.Text.Json;

namespace HardwareDashboard.Contracts;

/// <summary>
/// Versioned, local-only handshake used before a hardware snapshot stream begins.
/// This transport has no write-command frame type by design.
/// </summary>
public sealed record AgentPipeHelloDto(ProtocolVersion ProtocolVersion, string ClientName);

/// <summary>
/// Returned by a local Agent after it accepts a compatible read-only client.
/// </summary>
public sealed record AgentPipeWelcomeDto(
    ProtocolVersion ProtocolVersion,
    string ServerName,
    bool ReadOnly,
    DateTimeOffset ConnectedAtUtc);

/// <summary>
/// Bounded, length-prefixed JSON framing for local Agent IPC. Each endpoint knows the frame
/// order from the handshake, so arbitrary polymorphic payload types are never accepted.
/// </summary>
public static class AgentPipeFrameCodec
{
    public const int MaximumFrameBytes = 1_048_576;

    public static async ValueTask WriteAsync<T>(
        Stream stream,
        T payload,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(payload);

        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload, HardwareJsonCodec.Options);
        if (bytes.Length is 0 or > MaximumFrameBytes)
        {
            throw new InvalidOperationException($"IPC frame size must be between 1 and {MaximumFrameBytes} bytes.");
        }

        Span<byte> header = stackalloc byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(header, bytes.Length);
        await stream.WriteAsync(header.ToArray(), cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    public static async ValueTask<T> ReadAsync<T>(
        Stream stream,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);

        var header = new byte[sizeof(int)];
        await ReadExactlyAsync(stream, header, cancellationToken).ConfigureAwait(false);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length is <= 0 or > MaximumFrameBytes)
        {
            throw new InvalidDataException($"IPC frame length {length} is outside the allowed range.");
        }

        var bytes = GC.AllocateUninitializedArray<byte>(length);
        await ReadExactlyAsync(stream, bytes, cancellationToken).ConfigureAwait(false);
        return JsonSerializer.Deserialize<T>(bytes, HardwareJsonCodec.Options)
            ?? throw new JsonException("The IPC frame did not contain a payload.");
    }

    private static async ValueTask ReadExactlyAsync(
        Stream stream,
        Memory<byte> buffer,
        CancellationToken cancellationToken)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer[offset..], cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                throw new EndOfStreamException("The local Agent closed its IPC stream.");
            }

            offset += read;
        }
    }
}
