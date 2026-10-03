// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.Contracts;

namespace HardwareDashboard.UI.Services;

/// <summary>
/// Resolves branded per-user data locations and performs a one-time, recoverable
/// migration from the former HardwareDashboard directory.
/// </summary>
internal static class ProductDataPaths
{
    public static string LocalFile(string fileName, bool includeSqliteSidecars = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);

        var localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localData))
        {
            localData = AppContext.BaseDirectory;
        }

        var brandedRoot = Path.Combine(localData, ProductBrand.DataDirectoryName);
        var destination = Path.Combine(brandedRoot, fileName);
        var legacyRoot = Path.Combine(localData, ProductBrand.LegacyDataDirectoryName);
        var legacy = Path.Combine(legacyRoot, fileName);
        TryMigrate(legacy, destination);

        if (includeSqliteSidecars)
        {
            TryMigrate(legacy + "-wal", destination + "-wal");
            TryMigrate(legacy + "-shm", destination + "-shm");
        }

        return destination;
    }

    public static string DocumentsExportDirectory()
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (string.IsNullOrWhiteSpace(documents))
        {
            documents = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        }

        if (string.IsNullOrWhiteSpace(documents))
        {
            documents = AppContext.BaseDirectory;
        }

        return Path.Combine(documents, ProductBrand.DataDirectoryName, "Exports");
    }

    private static void TryMigrate(string legacyPath, string destinationPath)
    {
        if (File.Exists(destinationPath) || !File.Exists(legacyPath))
        {
            return;
        }

        try
        {
            var directory = Path.GetDirectoryName(destinationPath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.Copy(legacyPath, destinationPath, overwrite: false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Keep the renamed app usable when the old directory is unavailable.
        }
    }
}
