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

    private void OnCategoryClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        SettingsContentScroll.Offset = default;
    }

    private void OnPreferenceMenuClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is Button button) button.Flyout?.ShowAt(button);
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
}
