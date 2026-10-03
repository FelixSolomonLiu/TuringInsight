// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text.Json;

namespace HardwareDashboard.UI.Services;

/// <summary>
/// Persisted coordinates are deliberately screen-agnostic. The window applies
/// them only after clamping to a currently attached working area, so disconnecting
/// a monitor or changing DPI never restores an unreachable window.
/// </summary>
public sealed record WindowPlacement(
    int SchemaVersion,
    int X,
    int Y,
    double Width,
    double Height,
    bool IsMaximized)
{
    public const int CurrentSchemaVersion = 1;

    public static bool TryNormalize(WindowPlacement? placement, out WindowPlacement normalized)
    {
        normalized = null!;
        if (placement is null || placement.SchemaVersion != CurrentSchemaVersion ||
            !double.IsFinite(placement.Width) || !double.IsFinite(placement.Height) ||
            placement.Width is < 320d or > 16_384d || placement.Height is < 240d or > 16_384d ||
            placement.X is < -100_000 or > 100_000 || placement.Y is < -100_000 or > 100_000)
        {
            return false;
        }

        normalized = placement with { SchemaVersion = CurrentSchemaVersion };
        return true;
    }
}

public sealed record WindowPlacementLoadResult(
    WindowPlacement? Placement,
    bool LoadedFromDisk,
    string? Diagnostic = null);

public sealed class WindowPlacementStore
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    private readonly string _filePath;

    public WindowPlacementStore(string? filePath = null)
    {
        _filePath = filePath ?? ProductDataPaths.LocalFile("window-placement.json");
    }

    public string FilePath => _filePath;

    public WindowPlacementLoadResult Load()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return new WindowPlacementLoadResult(null, false);
            }

            var placement = JsonSerializer.Deserialize<WindowPlacement>(
                File.ReadAllText(_filePath),
                SerializerOptions);
            return WindowPlacement.TryNormalize(placement, out var normalized)
                ? new WindowPlacementLoadResult(normalized, true)
                : new WindowPlacementLoadResult(null, false, "The saved window placement was invalid.");
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or JsonException
            or NotSupportedException)
        {
            return new WindowPlacementLoadResult(null, false, exception.GetType().Name);
        }
    }

    public PreferencesSaveResult Save(WindowPlacement placement)
    {
        if (!WindowPlacement.TryNormalize(placement, out var normalized))
        {
            return new PreferencesSaveResult(false, "The window placement was invalid.");
        }

        var directory = Path.GetDirectoryName(_filePath);
        if (string.IsNullOrWhiteSpace(directory))
        {
            return new PreferencesSaveResult(false, "The window placement path has no parent directory.");
        }

        var temporaryPath = _filePath + ".tmp";
        try
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(normalized, SerializerOptions));
            File.Move(temporaryPath, _filePath, overwrite: true);
            return new PreferencesSaveResult(true);
        }
        catch (Exception exception) when (exception is IOException
            or UnauthorizedAccessException
            or NotSupportedException)
        {
            TryDelete(temporaryPath);
            return new PreferencesSaveResult(false, exception.GetType().Name);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Preserve the original save diagnostic.
        }
    }
}
