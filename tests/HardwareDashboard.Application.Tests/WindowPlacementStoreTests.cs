// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.UI.Services;

namespace HardwareDashboard.Application.Tests;

public sealed class WindowPlacementStoreTests
{
    [Fact]
    public void SaveThenLoad_RoundTripsPlacementWithoutScreenAssumptions()
    {
        var path = TemporaryFilePath();
        try
        {
            var expected = new WindowPlacement(
                WindowPlacement.CurrentSchemaVersion,
                -1800,
                42,
                1440,
                900,
                true);
            var store = new WindowPlacementStore(path);

            var saved = store.Save(expected);
            var loaded = store.Load();

            Assert.True(saved.Saved, saved.Diagnostic);
            Assert.True(loaded.LoadedFromDisk, loaded.Diagnostic);
            Assert.Equal(expected, loaded.Placement);
        }
        finally
        {
            Delete(path);
        }
    }

    [Theory]
    [InlineData(double.NaN, 900)]
    [InlineData(319, 900)]
    [InlineData(1440, 239)]
    public void Save_RejectsUnsafeDimensions(double width, double height)
    {
        var result = new WindowPlacementStore(TemporaryFilePath()).Save(new WindowPlacement(
            WindowPlacement.CurrentSchemaVersion,
            0,
            0,
            width,
            height,
            false));

        Assert.False(result.Saved);
    }

    [Fact]
    public void Load_CorruptPlacementIsIgnoredWithoutThrowing()
    {
        var path = TemporaryFilePath();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "{ invalid json }");

            var result = new WindowPlacementStore(path).Load();

            Assert.False(result.LoadedFromDisk);
            Assert.Null(result.Placement);
            Assert.Contains("JsonException", result.Diagnostic, StringComparison.Ordinal);
        }
        finally
        {
            Delete(path);
        }
    }

    private static string TemporaryFilePath() => Path.Combine(
        Path.GetTempPath(),
        "HardwareDashboard.Tests",
        Guid.NewGuid().ToString("N"),
        "window-placement.json");

    private static void Delete(string filePath)
    {
        var directory = Path.GetDirectoryName(filePath);
        if (directory is not null && Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
