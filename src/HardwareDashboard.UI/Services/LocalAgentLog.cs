// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Text;

namespace HardwareDashboard.UI.Services;

/// <summary>Small bounded lifecycle log for the child process owned by this UI instance.</summary>
public sealed class LocalAgentLog
{
    private const long MaximumBytes = 256 * 1024;
    private readonly object _gate = new();

    public LocalAgentLog(string? path = null)
    {
        Path = path ?? ProductDataPaths.LocalFile("agent.log");
    }

    public string Path { get; }

    public void Write(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        try
        {
            lock (_gate)
            {
                var directory = System.IO.Path.GetDirectoryName(Path);
                if (string.IsNullOrWhiteSpace(directory))
                {
                    return;
                }

                Directory.CreateDirectory(directory);
                RotateIfNeeded();
                var line = string.Concat(
                    DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                    " ",
                    message.Replace('\r', ' ').Replace('\n', ' '),
                    Environment.NewLine);
                File.AppendAllText(Path, line, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Logging must never interrupt sampling or Agent recovery.
        }
    }

    private void RotateIfNeeded()
    {
        if (!File.Exists(Path) || new FileInfo(Path).Length < MaximumBytes)
        {
            return;
        }

        File.Move(Path, Path + ".1", overwrite: true);
    }
}
