// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text;

namespace HardwareDashboard.UI.Services;

/// <summary>
/// Small, dependency-free fault log for the desktop shell. It deliberately records exception
/// metadata only, never telemetry values, device inventory, or configuration contents.
/// </summary>
internal static class ApplicationRuntimeLog
{
    private const long MaximumBytes = 512 * 1024;
    private static readonly object Gate = new();

    public static void Write(string source, Exception exception)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        ArgumentNullException.ThrowIfNull(exception);
        WriteCore(source, $"{exception.GetType().Name}: {exception.Message}");
    }

    public static void Write(string source, string message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        ArgumentNullException.ThrowIfNull(message);
        WriteCore(source, message);
    }

    private static void WriteCore(string source, string message)
    {
        try
        {
            lock (Gate)
            {
                var path = ProductDataPaths.LocalFile("application.log");
                if (File.Exists(path) && new FileInfo(path).Length > MaximumBytes)
                {
                    File.Move(path, path + ".previous", overwrite: true);
                }

                var line = $"{DateTimeOffset.UtcNow:O} [{source}] {message.Replace('\r', ' ').Replace('\n', ' ')}{Environment.NewLine}";
                File.AppendAllText(path, line, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }
        }
        catch (Exception logFailure) when (logFailure is IOException or UnauthorizedAccessException)
        {
            // Logging must never turn a recoverable application failure into a crash loop.
        }
    }
}
