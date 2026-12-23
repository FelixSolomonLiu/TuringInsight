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
        Height = 312;
        MinWidth = Width;
        MinHeight = Height;
        MaxWidth = Width;
        MaxHeight = Height;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var pack = ThemePackCatalog.Get(ThemeVisualState.CurrentThemeId);
        var bg = Color.Parse(pack.SurfaceColors["AppBackgroundBrush"]);
        var panel = Color.Parse(pack.SurfaceColors["PanelBrush"]);
        var hairline = Color.Parse(pack.SurfaceColors["HairlineBrush"]);
        var accent = Color.Parse(pack.SurfaceColors["AccentBrush"]);
        var accentDim = Color.Parse(pack.SurfaceColors["AccentDimBrush"]);
        var textColor = Color.Parse(pack.SurfaceColors["TextBrush"]);
        var mutedColor = Color.Parse(pack.SurfaceColors["MutedBrush"]);
        var dimColor = Color.Parse(pack.SurfaceColors["DimBrush"]);

        Background = new SolidColorBrush(bg);
        Title = text.Get("MinimizePromptTitle");
        Opened += (_, _) => WindowsTitleBarHelper.Apply(this);
        KeyDown += OnKeyDown;
        Closing += OnClosing;

        _rememberCheckBox = new CheckBox
        {
            Content = text.Get("MinimizePromptRemember"),
            FontSize = 13,
            Margin = new Thickness(0, 2, 0, 0),
        };
        _rememberCheckBox.Classes.Add("settings-check");

        var trayButton = new Button
        {
            Content = text.Get("MinimizePromptTray"),
            MinWidth = 128,
            Height = 36,
            Padding = new Thickness(14, 0),
        };
        trayButton.Classes.Add("profile");
        trayButton.Classes.Add("active");
        trayButton.Click += (_, _) => Complete(new MinimizeToTrayPromptResult(
            MinimizeToTrayPromptAction.MinimizeToTray,
            _rememberCheckBox.IsChecked == true));

        var taskbarButton = new Button
        {
            Content = text.Get("MinimizePromptTaskbar"),
            MinWidth = 128,
            Height = 36,
            Padding = new Thickness(14, 0),
        };
        taskbarButton.Classes.Add("profile");
        taskbarButton.Click += (_, _) => Complete(new MinimizeToTrayPromptResult(
            MinimizeToTrayPromptAction.MinimizeToTaskbar,
            _rememberCheckBox.IsChecked == true));

        var cancelButton = new Button
        {
            Content = text.Get("MinimizePromptCancel"),
            MinWidth = 72,
            Height = 36,
            Padding = new Thickness(12, 0),
        };
        cancelButton.Classes.Add("profile");
        cancelButton.Click += (_, _) => Complete(new MinimizeToTrayPromptResult(
            MinimizeToTrayPromptAction.Cancel,
            false));

        Content = new Border
        {
            Background = new SolidColorBrush(panel),
            BorderBrush = new SolidColorBrush(hairline),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(Math.Clamp(pack.CardCornerRadius, 4, 12)),
            Padding = new Thickness(24),
            Child = new StackPanel
            {
                Spacing = 15,
                Children =
                {
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 12,
                        VerticalAlignment = VerticalAlignment.Center,
                        Children =
                        {
                            new Border
                            {
                                Width = 34,
                                Height = 34,
                                CornerRadius = new CornerRadius(8),
                                Background = new SolidColorBrush(accentDim),
                                BorderBrush = new SolidColorBrush(accent),
                                BorderThickness = new Thickness(1),
                                Child = new Avalonia.Controls.Shapes.Path
                                {
                                    Width = 16,
                                    Height = 16,
                                    Stretch = Stretch.Uniform,
                                    HorizontalAlignment = HorizontalAlignment.Center,
                                    VerticalAlignment = VerticalAlignment.Center,
                                    Fill = new SolidColorBrush(accent),
                                    Data = Geometry.Parse("M64 0C28.7 0 0 28.7 0 64v288c0 35.3 28.7 64 64 64h176l-10.7 32H160c-17.7 0-32 14.3-32 32s14.3 32 32 32h256c17.7 0 32-14.3 32-32s-14.3-32-32-32h-69.3L336 416h176c35.3 0 64-28.7 64-64V64c0-35.3-28.7-64-64-64zm448 64v224H64V64z"),
                                },
                            },
                            new TextBlock
                            {
                                Text = text.Get("MinimizePromptTitle"),
                                FontSize = 20,
                                FontWeight = FontWeight.SemiBold,
                                VerticalAlignment = VerticalAlignment.Center,
                                Foreground = new SolidColorBrush(textColor),
                            },
                        },
                    },
                    new TextBlock
                    {
                        Text = text.Get("MinimizePromptMessage"),
                        FontSize = 13,
                        LineHeight = 20,
                        TextWrapping = TextWrapping.Wrap,
                        Foreground = new SolidColorBrush(mutedColor),
                    },
                    new StackPanel
                    {
                        Spacing = 5,
                        Children =
                        {
                            _rememberCheckBox,
                            new TextBlock
                            {
                                Text = text.Get("MinimizePromptHint"),
                                FontSize = 12,
                                TextWrapping = TextWrapping.Wrap,
                                Margin = new Thickness(26, 0, 0, 0),
                                Foreground = new SolidColorBrush(dimColor),
                            },
                        },
                    },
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
