using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using HardwareDashboard.UI.ViewModels;

namespace HardwareDashboard.UI.Views.Pages;

public partial class HardwarePage : UserControl
{
    public HardwarePage()
    {
        InitializeComponent();
    }

    private async void OnCopyHardwareSpecClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel viewModel ||
            TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard)
        {
            return;
        }

        var spec = viewModel.BuildSanitizedHardwareSpecSheet();
        await clipboard.SetTextAsync(spec);
        viewModel.MarkHardwareSpecCopied();
    }
}
