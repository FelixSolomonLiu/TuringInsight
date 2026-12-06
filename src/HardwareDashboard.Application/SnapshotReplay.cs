// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using HardwareDashboard.Contracts;
using HardwareDashboard.Domain;

namespace HardwareDashboard.Application;

/// <summary>Reads a finite, recorded snapshot stream without opening a hardware provider.</summary>
public static class SnapshotReplay
{
    public const long MaximumFileBytes = 32L * 1024 * 1024;

    /// <summary>Accepts the application's JSON array exports as well as line-oriented Agent recordings.</summary>
    public static async IAsyncEnumerable<HardwareSnapshot> ReadRecordingAsync(
        Stream stream,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanSeek || stream.Length > MaximumFileBytes)
        {
            throw new InvalidDataException("Recordings must be seekable and at most 32 MiB.");
        }

        var first = await ReadFirstCharacterAsync(stream, cancellationToken).ConfigureAwait(false);
        stream.Position = 0;
        if (first == '[')
        {
            var item = 0;
            await foreach (var element in JsonSerializer.DeserializeAsyncEnumerable<JsonElement>(
                stream, HardwareJsonCodec.Options, cancellationToken).ConfigureAwait(false))
            {
                yield return ParseFrame(element.GetRawText(), $"array entry {++item}");
            }
            yield break;
        }

        using var reader = new StreamReader(stream, leaveOpen: true);
        await foreach (var frame in ReadAsync(reader, cancellationToken).ConfigureAwait(false))
        {
            yield return frame;
        }
    }

    public static async IAsyncEnumerable<HardwareSnapshot> ReadAsync(
        TextReader reader,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var lineNumber = 0;
        while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
        {
            lineNumber++;
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            yield return ParseFrame(line, $"line {lineNumber}");
        }
    }

    private static HardwareSnapshot ParseFrame(string json, string location)
    {
        try
        {
            if (Encoding.UTF8.GetByteCount(json) > AgentPipeFrameCodec.MaximumFrameBytes)
            {
                throw new InvalidDataException("Snapshot exceeds the frame size limit.");
            }
            return HardwareJsonCodec.DeserializeSnapshot(json).ToDomain();
        }
        catch (Exception error) when (error is JsonException or InvalidDataException
            or ArgumentException or InvalidOperationException or NotSupportedException)
        {
            throw new InvalidDataException($"Invalid recorded snapshot at {location}.", error);
        }
    }

    private static async Task<char?> ReadFirstCharacterAsync(Stream stream, CancellationToken cancellationToken)
    {
        stream.Position = 0;
        using var reader = new StreamReader(stream, leaveOpen: true);
        var buffer = new char[1024];
        while (await reader.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false) is > 0 and var length)
        {
            for (var index = 0; index < length; index++)
            {
                if (!char.IsWhiteSpace(buffer[index])) return buffer[index];
            }
        }
        return null;
    }
}
