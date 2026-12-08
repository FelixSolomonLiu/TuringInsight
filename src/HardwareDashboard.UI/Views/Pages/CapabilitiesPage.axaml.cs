using Avalonia.Controls;
using Avalonia.Platform.Storage;
using HardwareDashboard.UI.ViewModels;

namespace HardwareDashboard.UI.Views.Pages;

public partial class CapabilitiesPage : UserControl
{
    public CapabilitiesPage()
    {
        InitializeComponent();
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
