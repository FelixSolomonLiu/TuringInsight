using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using HardwareDashboard.UI.ViewModels;

namespace HardwareDashboard.UI.Views.Pages;

public partial class HistoryAlertsPage : UserControl
{
    public HistoryAlertsPage()
    {
        InitializeComponent();
    }

    private async void OnOpenReplayClick(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not MainViewModel viewModel || TopLevel.GetTopLevel(this) is not Window owner ||
            owner.StorageProvider is not { CanOpen: true } storage)
        {
            return;
        }

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = viewModel.Text.Get("HistoryReplayOpen"),
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("JSON / NDJSON") { Patterns = ["*.json", "*.ndjson", "*.jsonl"] },
            ],
        });
        if (files.Count == 1 && files[0].TryGetLocalPath() is { Length: > 0 } path)
        {
            await new SnapshotReplayWindow(path, viewModel.IsEnglishLanguage).ShowDialog(owner);
        }
    }
}
