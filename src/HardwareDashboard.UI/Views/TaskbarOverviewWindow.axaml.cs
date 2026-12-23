// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using HardwareDashboard.UI.Services;
using HardwareDashboard.UI.ViewModels;

namespace HardwareDashboard.UI.Views;

/// <summary>A small, live taskbar flyout. It does not move or reconfigure the
/// independently docked edge overview.</summary>
public partial class TaskbarOverviewWindow : Window
{
    private long _lastDeactivated;

    public TaskbarOverviewWindow()
    {
        InitializeComponent();
        Deactivated += (_, _) =>
        {
            _lastDeactivated = Stopwatch.GetTimestamp();
            Hide();
        };
    }

    public TaskbarOverviewWindow(MainViewModel viewModel) : this()
    {
        DataContext = viewModel;
    }

    public event EventHandler? OpenFullDashboardRequested;

    public event EventHandler? OpenEdgeOverviewRequested;

    public event EventHandler? ExitApplicationRequested;

    public void ToggleAt(TaskbarOverviewAnchor anchor)
    {
        if (IsVisible)
        {
            Hide();
            return;
        }

        // Clicking an already-open tray icon first deactivates this flyout.
        // Ignore the immediately following click instead of reopening it.
        if (_lastDeactivated != 0 &&
            Stopwatch.GetElapsedTime(_lastDeactivated) < TimeSpan.FromMilliseconds(180))
        {
            return;
        }

        var point = new PixelPoint(anchor.X, anchor.Y);
        var screen = (anchor.X == 0 && anchor.Y == 0
            ? Screens.Primary : Screens.ScreenFromPoint(point)) ?? Screens.Primary;
        if (screen is not null)
        {
            if (anchor.X == 0 && anchor.Y == 0)
            {
                point = new PixelPoint(screen.WorkingArea.Right - 24,
                    screen.Bounds.Bottom - 4);
            }
            Height = Math.Min(462d, Math.Max(320d,
                (screen.WorkingArea.Height - 16d) / Math.Max(1d, screen.Scaling)));
            var size = new PixelSize(
                (int)Math.Ceiling(Width * screen.Scaling),
                (int)Math.Ceiling(Height * screen.Scaling));
            Position = TaskbarOverviewPlacement.Calculate(
                screen.Bounds, screen.WorkingArea, point, size);
        }

        Show();
        Activate();
    }

    private void OnOpenFullClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        Hide();
        OpenFullDashboardRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnOpenEdgeClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        Hide();
        OpenEdgeOverviewRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnExitClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
    {
        Hide();
        ExitApplicationRequested?.Invoke(this, EventArgs.Empty);
    }

    private void OnCloseClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs args) =>
        Hide();
}
