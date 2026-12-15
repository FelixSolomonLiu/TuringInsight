using Avalonia.Controls;
using Avalonia.Input;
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

    private void OnAlertRowPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is MainViewModel viewModel &&
            sender is Control { DataContext: AlertEventItemViewModel alert })
        {
            viewModel.FocusAlertRowCommand.Execute(alert);
        }
    }

    private void OnHistoryRangeKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is MainViewModel viewModel)
        {
            viewModel.ApplyHistoryIntervalCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnAlertRuleInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is MainViewModel viewModel && viewModel.HasAlertRuleTarget)
        {
            viewModel.SaveAlertRuleCommand.Execute(null);
            e.Handled = true;
        }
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
