using Avalonia.Controls;
using Avalonia.Platform.Storage;
using HardwareDashboard.UI.ViewModels;

namespace HardwareDashboard.UI.Views.Pages;

public partial class SettingsPage : UserControl
{
    public SettingsPage()
    {
        InitializeComponent();
    }

    private void OnSettingsSectionClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var section = ((sender as Button)?.Tag as string) switch
        {
            "Language" => SettingsLanguage,
            "QuickOverview" => SettingsQuickOverview,
            "GameHud" => SettingsGameHud,
            "Sampling" => SettingsSampling,
            "Desktop" => SettingsDesktop,
            "Diagnostics" => SettingsDiagnostics,
            "Runtime" => SettingsRuntime,
            _ => null,
        };
        section?.BringIntoView(new Avalonia.Rect(0, 0, 1, 1));
    }

    private async void OnImportConfigurationBackupClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel viewModel ||
            TopLevel.GetTopLevel(this)?.StorageProvider is not { CanOpen: true } storageProvider)
        {
            return;
        }

        var files = await storageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "TuringInsight settings backup",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("TuringInsight settings backup")
                {
                    Patterns = ["*.json"],
                    MimeTypes = ["application/json"],
                },
            ],
        });
        var path = files.Count == 1 ? files[0].TryGetLocalPath() : null;
        if (!string.IsNullOrWhiteSpace(path))
        {
            await viewModel.ImportConfigurationBackupAsync(path);
        }
    }

    private async void OnImportComparisonReferenceClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel viewModel ||
            TopLevel.GetTopLevel(this)?.StorageProvider is not { CanOpen: true } storageProvider)
        {
            return;
        }

        var files = await storageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "TuringInsight same-window reference values",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("TuringInsight reference template")
                {
                    Patterns = ["*-reference-template.csv", "*.csv"],
                    MimeTypes = ["text/csv", "text/plain"],
                },
            ],
        });
        var path = files.Count == 1 ? files[0].TryGetLocalPath() : null;
        if (!string.IsNullOrWhiteSpace(path))
        {
            await viewModel.ImportTelemetryReferenceAsync(path);
        }
    }
}
