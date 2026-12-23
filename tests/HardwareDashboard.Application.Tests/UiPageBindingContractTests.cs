using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using HardwareDashboard.UI.ViewModels;

namespace HardwareDashboard.Application.Tests;

public sealed class UiPageBindingContractTests
{
    [Theory]
    [InlineData("OverviewPage")]
    [InlineData("PerformancePage")]
    [InlineData("ThermalPage")]
    [InlineData("HardwarePage")]
    [InlineData("SensorsPage")]
    [InlineData("CapabilitiesPage")]
    [InlineData("HistoryAlertsPage")]
    [InlineData("SettingsPage")]
    public void StaticPageBindingsAndTranslations_ResolveWithoutStartingHardware(string page)
    {
        var source = Source(page);
        var properties = typeof(MainViewModel).GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(property => property.Name).ToHashSet(StringComparer.Ordinal);
        var catalogue = new UiTextCatalog();
        foreach (var attribute in source.Descendants().Where(element => !element.Ancestors().Any(parent => parent.Name.LocalName == "DataTemplate")).SelectMany(element => element.Attributes()))
        {
            var binding = Regex.Match(attribute.Value, @"^\{Binding (\w+)(?:[},])");
            if (binding.Success && !attribute.Parent!.AncestorsAndSelf().Any(element => element.Attribute("DataContext") != null))
            {
                Assert.Contains(binding.Groups[1].Value, properties);
            }

            var textKey = Regex.Match(attribute.Value, @"Text\[(\w+)\]");
            if (!textKey.Success)
            {
                continue;
            }

            var key = textKey.Groups[1].Value;
            Assert.True(catalogue.ContainsKey(key), $"Missing UI translation: {key}");
            foreach (var language in new[] { UiLanguage.Chinese, UiLanguage.English })
            {
                catalogue.SetLanguage(language);
                Assert.False(string.IsNullOrWhiteSpace(catalogue.Get(key)));
            }
        }
    }

    [Fact]
    public void TranslationExistenceCheck_DistinguishesLiteralEnglishFromMissingKeys()
    {
        var catalogue = new UiTextCatalog();
        Assert.True(catalogue.ContainsKey("English"));
        Assert.False(catalogue.ContainsKey("DefinitelyMissingLayoutTestKey"));
    }

    [Fact]
    public void SettingsAndDiagnostics_PreserveEveryManagementAction()
    {
        var commands = Source("SettingsPage").Descendants()
            .Concat(Source("CapabilitiesPage").Descendants())
            .Select(element => element.Attribute("Command")?.Value)
            .Where(value => value != null)
            .ToHashSet();
        foreach (var command in new[]
        {
            "SelectLanguageCommand", "ToggleMinimizeToTrayCommand", "SelectThemeCommand", "SelectSamplingIntervalCommand", "SelectHistoryWindowCommand",
            "ToggleStartWithWindowsCommand", "ToggleDesktopNotificationsCommand", "ToggleNotificationPauseCommand", "ToggleAgentIpcCommand",
            "SelectTelemetryModeCommand", "ExportDiagnosticReportCommand", "ExportComparisonCaptureCommand", "CheckAndRepairHistoryDatabaseCommand",
            "BackupHistoryDatabaseCommand", "CreateConfigurationBackupCommand", "RestoreLatestConfigurationBackupCommand", "RestoreSafeConfigurationDefaultsCommand",
            "SelectSimulationScenarioCommand",
            "ShowGameHudCommand", "HideGameHudCommand", "ToggleGameHudAutoStartCommand", "PreviewGameHudCommand", "SelectGameHudLayoutCommand", "SelectGameHudSizeCommand",
            "SelectGameHudPositionCommand", "SetGameHudOpacityCommand",
            "RequestPresentMonAccessCommand",
        })
        {
            Assert.Contains(commands, c => c != null && (c == "{Binding " + command + "}" || c.EndsWith("." + command + "}", StringComparison.Ordinal)));
        }

        Assert.Contains(Source("SettingsPage").Descendants(), element => element.Attribute("Click")?.Value == "OnImportConfigurationBackupClick");
        Assert.Contains(Source("CapabilitiesPage").Descendants(), element => element.Attribute("Click")?.Value == "OnImportComparisonReferenceClick");
    }

    [Fact]
    public void PerformanceSubsystems_PlotDeepSeriesWithoutOverviewClone()
    {
        var source = Source("PerformancePage");
        var points = source.Descendants()
            .Where(element => element.Name.LocalName == "GapAwarePolyline")
            .Select(element => element.Attribute("Points")?.Value)
            .ToArray();
        Assert.Equal(11, points.Length);
        foreach (var series in new[]
        {
            "LiveCpuTrendPoints",
            "GpuEngine3DTrendPoints",
            "GpuEngineCopyTrendPoints",
            "GpuEngineDecodeTrendPoints",
            "GpuEngineEncodeTrendPoints",
            "LiveMemoryTrendPoints",
            "LiveStorageActivityTrendPoints",
            "StorageReadTrendPoints",
            "StorageWriteTrendPoints",
            "NetworkReceiveTrendPoints",
            "NetworkTransmitTrendPoints",
        })
        {
            Assert.Single(points, point => point == "{Binding " + series + "}");
        }
    }

    private static XDocument Source(string page)
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        return XDocument.Load(Path.Combine(root, "src", "HardwareDashboard.UI", "Views", "Pages", page + ".axaml"));
    }
}
