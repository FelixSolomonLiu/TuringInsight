// SPDX-License-Identifier: GPL-3.0-or-later

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using HardwareDashboard.Overlay.ViewModels;
using HardwareDashboard.Overlay.Views;

namespace HardwareDashboard.Overlay;

public partial class App : Application
{
    private const long MaximumRuntimeLogBytes = 512 * 1024;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        InstallRuntimeFaultLogging();
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var arguments = Environment.GetCommandLineArgs();
            var pipeName = ReadArgument(arguments, "--pipe") ?? "TuringInsight.Overlay.v1";
            var parentProcessId = int.TryParse(ReadArgument(arguments, "--parent"), out var parsed)
                ? parsed
                : 0;
            var viewModel = new OverlayViewModel(pipeName, parentProcessId, desktop);
            var window = new GameOverlayWindow { DataContext = viewModel };
            viewModel.Attach(window);
            desktop.MainWindow = window;
            window.Show();
            window.Hide();
            viewModel.Start();
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static void InstallRuntimeFaultLogging()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception exception)
            {
                WriteRuntimeFault("AppDomain", exception);
            }
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            WriteRuntimeFault("TaskScheduler", args.Exception);
            args.SetObserved();
        };
    }

    private static void WriteRuntimeFault(string source, Exception exception)
    {
        try
        {
            var directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "TuringInsight");
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, "overlay.log");
            if (File.Exists(path) && new FileInfo(path).Length > MaximumRuntimeLogBytes)
            {
                File.Move(path, path + ".previous", overwrite: true);
            }
            File.AppendAllText(
                path,
                $"{DateTimeOffset.UtcNow:O} [{source}] {exception.GetType().Name}: {exception.Message}{Environment.NewLine}");
        }
        catch (Exception logFailure) when (logFailure is IOException or UnauthorizedAccessException)
        {
            // A diagnostic sink must not affect the transparent overlay process.
        }
    }

    private static string? ReadArgument(IReadOnlyList<string> arguments, string name)
    {
        for (var index = 0; index + 1 < arguments.Count; index++)
        {
            if (string.Equals(arguments[index], name, StringComparison.OrdinalIgnoreCase))
            {
                return arguments[index + 1];
            }
        }

        return null;
    }
}
