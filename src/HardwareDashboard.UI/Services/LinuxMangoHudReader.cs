// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;

namespace HardwareDashboard.UI.Services;

public sealed record MangoHudFrameSample(double Fps, double FrameTimeMilliseconds);

/// <summary>
/// Strictly read-only, zero-dependency bridge for optional MangoHud CSV logs on Linux.
/// Reads the latest valid sample without locking or modifying MangoHud files.
/// </summary>
public static class LinuxMangoHudReader
{
    public static MangoHudFrameSample? TryReadLatest(string? overrideDirectory = null)
    {
        var dir = overrideDirectory;
        if (string.IsNullOrWhiteSpace(dir))
        {
            var envFile = Environment.GetEnvironmentVariable("MANGOHUD_OUTPUT");
            if (!string.IsNullOrWhiteSpace(envFile) && File.Exists(envFile))
            {
                return TryParseTail(envFile);
            }

            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            dir = Path.Combine(home, ".local", "share", "MangoHud");
        }

        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
        {
            return null;
        }

        try
        {
            var latestCsv = Directory.GetFiles(dir, "*.csv")
                .Select(static p => new FileInfo(p))
                .Where(static fi => fi.Exists && DateTime.UtcNow - fi.LastWriteTimeUtc < TimeSpan.FromMinutes(2))
                .OrderByDescending(static fi => fi.LastWriteTimeUtc)
                .FirstOrDefault();
            return latestCsv is not null ? TryParseTail(latestCsv.FullName) : null;
        }
        catch
        {
            return null;
        }
    }

    public static MangoHudFrameSample? TryParseTail(string csvPath)
    {
        try
        {
            using var stream = new FileStream(csvPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            string? header = null;
            string? lastData = null;
            string? line;
            while ((line = reader.ReadLine()) is not null)
            {
                if (line.StartsWith("fps,", StringComparison.OrdinalIgnoreCase))
                {
                    header = line;
                }
                else if (header is not null && !string.IsNullOrWhiteSpace(line))
                {
                    lastData = line;
                }
            }

            if (header is null || lastData is null)
            {
                return null;
            }

            var cols = header.Split(',');
            var vals = lastData.Split(',');
            var fpsIdx = Array.FindIndex(cols, static c => c.Trim().Equals("fps", StringComparison.OrdinalIgnoreCase));
            var ftIdx = Array.FindIndex(cols, static c => c.Trim().Equals("frametime", StringComparison.OrdinalIgnoreCase));
            if (fpsIdx < 0 || fpsIdx >= vals.Length)
            {
                return null;
            }

            if (!double.TryParse(vals[fpsIdx].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var fps) ||
                !double.IsFinite(fps) || fps <= 0d)
            {
                return null;
            }

            double frameTime = fps > 0d ? 1000d / fps : 0d;
            if (ftIdx >= 0 && ftIdx < vals.Length &&
                double.TryParse(vals[ftIdx].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedFt) &&
                double.IsFinite(parsedFt) && parsedFt > 0d)
            {
                frameTime = parsedFt;
            }

            return new MangoHudFrameSample(fps, frameTime);
        }
        catch
        {
            return null;
        }
    }
}
