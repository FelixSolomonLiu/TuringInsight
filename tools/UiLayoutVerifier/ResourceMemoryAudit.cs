using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using HardwareDashboard.UI.Services;
using HardwareDashboard.UI.Views;
using HardwareDashboard.UI.Views.Pages;

internal static class ResourceMemoryAudit
{
    public static void VerifyFontLoadingInFreshProcess(string output)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        if (string.Equals(Path.GetFileNameWithoutExtension(Environment.ProcessPath), "dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(typeof(ResourceMemoryAudit).Assembly.Location);
        start.ArgumentList.Add("--font-memory-check");
        start.ArgumentList.Add(output);
        using var child = Process.Start(start) ?? throw new InvalidOperationException("Could not start the font resource probe.");
        var stdout = child.StandardOutput.ReadToEndAsync();
        var stderr = child.StandardError.ReadToEndAsync();
        if (!child.WaitForExit(30000))
        {
            child.Kill(entireProcessTree: true);
            throw new InvalidOperationException("Font resource probe timed out.");
        }
        Console.Write(stdout.GetAwaiter().GetResult());
        if (child.ExitCode != 0)
            throw new InvalidOperationException("Font resource probe failed: " + stderr.GetAwaiter().GetResult());
    }
    public static void VerifyFonts(string output)
    {
        Collect();
        using var before = Process.GetCurrentProcess();
        var initial = before.PrivateMemorySize64;
        var typography = (ResourceDictionary)AvaloniaXamlLoader.Load(
            new Uri("avares://TuringInsight.Overlay/Styles/Typography.axaml"));
        var family = (FontFamily)typography["MetricFontFamily"]!;
        foreach (var weight in new[] { FontWeight.Normal, FontWeight.Medium, FontWeight.SemiBold })
        {
            var face = new Typeface(family, FontStyle.Normal, weight).GlyphTypeface;
            if (!face.FamilyName.StartsWith("IBM Plex Mono", StringComparison.Ordinal))
                throw new InvalidOperationException($"The product metric family {family} resolved to {face.FamilyName} at {weight}.");
        }
        Collect();
        using var after = Process.GetCurrentProcess();
        var delta = after.PrivateMemorySize64 - initial;
        // Latin resources total less than 1 MiB. Allow backend/JIT overhead, but reject
        // the former 65 MiB CJK collection load during a Latin-only font request.
        var passed = delta < 32L * 1024 * 1024;
        File.WriteAllText(Path.Combine(output, "font-memory-report.json"),
            JsonSerializer.Serialize(new { passed, privateIncreaseBytes = delta, budgetBytes = 32L * 1024 * 1024 }));
        Console.WriteLine($"Latin font resource check: {initial / 1048576d:F2} -> {after.PrivateMemorySize64 / 1048576d:F2} MiB private ({delta / 1048576d:F2} MiB increase).");
        if (!passed) throw new InvalidOperationException("Latin-only font loading eagerly retained the Chinese font collection.");
    }

    public static void VerifyPageLifetimes(string output)
    {
        var window = new MainWindow
        {
            WindowPlacementStore = new WindowPlacementStore(Path.Combine(output, "state", "memory-pages.json")),
        };
        var count = CountPages(window);
        if (count != 1) throw new InvalidOperationException($"Startup constructed {count} dashboard pages.");
        var released = new List<WeakReference>();
        foreach (var key in new[] { "Overview", "Performance", "Thermal", "Hardware", "Sensors", "Capabilities", "History", "Settings" })
        {
            released.Add(Navigate(window, key));
            if (CountPages(window) != 1)
                throw new InvalidOperationException($"Page switch to {key} retained inactive page controls.");
        }
        Navigate(window, "Overview");
        Dispatcher.UIThread.RunJobs();
        Collect();
        var retained = released.Count(reference => reference.IsAlive);
        window.Close();
        var passed = retained == 0;
        File.WriteAllText(Path.Combine(output, "page-memory-report.json"),
            JsonSerializer.Serialize(new { passed, startupPages = count, releasedPages = released.Count - retained, retainedInactivePages = retained }));
        Console.WriteLine($"Page resource check: {count} startup page; {retained} inactive pages retained.");
        if (!passed) throw new InvalidOperationException("An inactive dashboard page still has a strong reference after navigation.");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference Navigate(MainWindow window, string key) => new(window.ShowPage(key));

    private static int CountPages(MainWindow window) => window.GetLogicalDescendants().OfType<UserControl>()
        .Count(control => control.GetType().Namespace == typeof(OverviewPage).Namespace);

    private static void Collect()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }
}

internal sealed class ResourceProbeApp : Application { }

