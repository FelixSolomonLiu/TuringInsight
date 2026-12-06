// SPDX-License-Identifier: GPL-3.0-or-later

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using HardwareDashboard.UI.Services;
using HardwareDashboard.UI.ViewModels;

namespace HardwareDashboard.UI.Views;

public sealed class MinimizeToTrayPromptWindow : Window
{
    private readonly CheckBox _rememberCheckBox;
    private bool _hasResult;

    public MinimizeToTrayPromptWindow(UiTextCatalog text)
    {
        ArgumentNullException.ThrowIfNull(text);

        Width = 500;
        Height = 286;
        MinWidth = Width;
        MinHeight = Height;
        MaxWidth = Width;
        MaxHeight = Height;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = new SolidColorBrush(Color.Parse("#070B0E"));
        Icon = new WindowIcon("avares://TuringInsight/Assets/turing-insight-logo.ico");
        Title = text.Get("MinimizePromptTitle");
        KeyDown += OnKeyDown;
        Closing += OnClosing;

        _rememberCheckBox = new CheckBox
        {
            Content = text.Get("MinimizePromptRemember"),
            FontSize = 13,
            Foreground = new SolidColorBrush(Color.Parse("#E8F4F8")),
            Margin = new Thickness(0, 2, 0, 0),
        };

        var trayButton = new Button
        {
            Content = text.Get("MinimizePromptTray"),
            MinWidth = 128,
            Height = 36,
            Padding = new Thickness(14, 0),
            Background = new SolidColorBrush(Color.Parse("#50DDF8")),
            Foreground = new SolidColorBrush(Color.Parse("#061015")),
            BorderBrush = new SolidColorBrush(Color.Parse("#50DDF8")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
        };
        trayButton.Click += (_, _) => Complete(new MinimizeToTrayPromptResult(
            MinimizeToTrayPromptAction.MinimizeToTray,
            _rememberCheckBox.IsChecked == true));

        var taskbarButton = new Button
        {
            Content = text.Get("MinimizePromptTaskbar"),
            MinWidth = 128,
            Height = 36,
            Padding = new Thickness(14, 0),
            Background = Brushes.Transparent,
            Foreground = new SolidColorBrush(Color.Parse("#B8D0D9")),
            BorderBrush = new SolidColorBrush(Color.Parse("#1B2A33")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
        };
        taskbarButton.Click += (_, _) => Complete(new MinimizeToTrayPromptResult(
            MinimizeToTrayPromptAction.MinimizeToTaskbar,
            _rememberCheckBox.IsChecked == true));

        var cancelButton = new Button
        {
            Content = text.Get("MinimizePromptCancel"),
            MinWidth = 72,
            Height = 36,
            Padding = new Thickness(12, 0),
            Background = Brushes.Transparent,
            Foreground = new SolidColorBrush(Color.Parse("#7695A4")),
            BorderThickness = new Thickness(0),
        };
        cancelButton.Click += (_, _) => Complete(new MinimizeToTrayPromptResult(
            MinimizeToTrayPromptAction.Cancel,
            false));

        Content = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#0B1217")),
            BorderBrush = new SolidColorBrush(Color.Parse("#1B2A33")),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(24),
            Child = new StackPanel
            {
                Spacing = 16,
                Children =
                {
                    new TextBlock
                    {
                        Text = text.Get("MinimizePromptTitle"),
                        FontSize = 20,
                        FontWeight = FontWeight.SemiBold,
                        Foreground = new SolidColorBrush(Color.Parse("#E8F4F8")),
                    },
                    new TextBlock
                    {
                        Text = text.Get("MinimizePromptMessage"),
                        FontSize = 13,
                        LineHeight = 20,
                        TextWrapping = TextWrapping.Wrap,
                        Foreground = new SolidColorBrush(Color.Parse("#7695A4")),
                    },
                    _rememberCheckBox,
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Spacing = 8,
                        Children = { cancelButton, taskbarButton, trayButton },
                    },
                },
            },
        };
    }

    private void Complete(MinimizeToTrayPromptResult result)
    {
        _hasResult = true;
        Close(result);
    }

    private void OnKeyDown(object? sender, KeyEventArgs args)
    {
        if (args.Key == Key.Escape)
        {
            args.Handled = true;
            Complete(new MinimizeToTrayPromptResult(
                MinimizeToTrayPromptAction.Cancel,
                false));
        }
    }

    private void OnClosing(object? sender, WindowClosingEventArgs args)
    {
        if (!_hasResult)
        {
            args.Cancel = true;
            Complete(new MinimizeToTrayPromptResult(
                MinimizeToTrayPromptAction.Cancel,
                false));
        }
    }
}
