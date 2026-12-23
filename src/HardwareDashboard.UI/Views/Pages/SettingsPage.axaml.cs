using Avalonia.Controls;
using Avalonia.Input.Platform;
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

    private void OnProfileProcessKeyDown(object? sender, Avalonia.Input.KeyEventArgs e)
    {
        if (e.Key == Avalonia.Input.Key.Enter && DataContext is MainViewModel viewModel)
        {
            viewModel.SaveGameHudProcessProfileCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnPickRunningProcessClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is not Button button || DataContext is not MainViewModel viewModel)
        {
            return;
        }

        var flyout = new MenuFlyout
        {
            Placement = PlacementMode.BottomEdgeAlignedRight,
        };
        var candidates = new List<string>();
        try
        {
            foreach (var proc in System.Diagnostics.Process.GetProcesses())
            {
                using (proc)
                {
                    if (proc.MainWindowHandle == IntPtr.Zero || string.IsNullOrWhiteSpace(proc.ProcessName))
                    {
                        continue;
                    }

                    var exeName = proc.ProcessName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                        ? proc.ProcessName
                        : proc.ProcessName + ".exe";
                    if (exeName.StartsWith("TuringInsight", StringComparison.OrdinalIgnoreCase) ||
                        exeName.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase) ||
                        exeName.Equals("TextInputHost.exe", StringComparison.OrdinalIgnoreCase) ||
                        exeName.Equals("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    candidates.Add(exeName);
                }
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
        }

        var unique = candidates
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(static n => n, StringComparer.OrdinalIgnoreCase)
            .Take(16)
            .ToArray();
        if (unique.Length == 0)
        {
            flyout.Items.Add(new MenuItem
            {
                Header = viewModel.IsEnglishLanguage ? "No windowed applications found" : "当前无其他可见桌面进程",
                IsEnabled = false,
            });
        }
        else
        {
            foreach (var exe in unique)
            {
                var captured = exe;
                var item = new MenuItem { Header = captured };
                item.Click += (_, _) => viewModel.GameHudProfileProcess = captured;
                flyout.Items.Add(item);
            }
        }

        flyout.ShowAt(button);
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

    private async void OnImportEnvironmentFileClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel viewModel ||
            sender is not Control { DataContext: EnvironmentCheckItemViewModel item } ||
            item.DownloadSpec is not { } spec ||
            TopLevel.GetTopLevel(this)?.StorageProvider is not { CanOpen: true } storageProvider)
        {
            return;
        }

        var files = await storageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = item.IsEnglish ? $"Select {spec.FileName}" : $"选择本地文件：{spec.FileName}",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType(spec.FileName)
                {
                    Patterns = [spec.FileName, "*.exe", "*.zip"],
                },
            ],
        });
        var path = files.Count == 1 ? files[0].TryGetLocalPath() : null;
        if (!string.IsNullOrWhiteSpace(path))
        {
            await viewModel.ImportEnvironmentDependencyFileAsync(item, path);
        }
    }

    private async void OnCopyAboutInfoClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel viewModel ||
            TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard)
        {
            return;
        }

        try
        {
            await clipboard.SetTextAsync(viewModel.BuildSanitizedAboutInfoText());
            AboutCopyInfoLabel.Text = viewModel.Text["AboutCopied"];
            await Task.Delay(1800);
            AboutCopyInfoLabel.Text = viewModel.Text["AboutCopyInfo"];
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or System.TimeoutException)
        {
        }
    }
}
