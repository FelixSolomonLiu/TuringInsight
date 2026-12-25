// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using HardwareDashboard.UI.Services;
using HardwareDashboard.UI.ViewModels;

namespace HardwareDashboard.Application.Tests;

public sealed class EnvironmentReadinessAndDownloadTests
{
    [Fact]
    public void Catalog_WhitelistsOnlyOfficialHttpsOriginsAndPinsPresentMonHash()
    {
        Assert.Equal(
            "B2A706BC6AD475749E3B7E3409263AA1E6906D45BDCF993F6DBC0F660188F1AF",
            DependencyDownloadCatalog.PresentMon260Sha256);

        foreach (var spec in DependencyDownloadCatalog.All.Values)
        {
            Assert.True(Uri.TryCreate(spec.DirectUrl, UriKind.Absolute, out var directUri));
            Assert.True(DependencyDownloadCatalog.IsAllowedHttpsUrl(directUri), $"Disallowed direct URL: {spec.DirectUrl}");

            Assert.True(Uri.TryCreate(spec.OfficialPageUrl, UriKind.Absolute, out var pageUri));
            Assert.True(DependencyDownloadCatalog.IsAllowedHttpsUrl(pageUri), $"Disallowed official page URL: {spec.OfficialPageUrl}");
        }

        Assert.False(DependencyDownloadCatalog.IsAllowedHttpsUrl(new Uri("http://github.com/namazso/PawnIO.Setup/releases/latest")));
        Assert.False(DependencyDownloadCatalog.IsAllowedHttpsUrl(new Uri("https://untrusted-mirror.example.com/PawnIO_setup.exe")));
    }

    [Fact]
    public async Task DownloadService_DeploysSingleFileWhenSha256Matches_AndRejectsHashMismatch()
    {
        var tempRoot = CreateTempDirectory();
        try
        {
            var payload = Encoding.UTF8.GetBytes("verified-binary-payload-for-test");
            var expectedSha = Convert.ToHexString(SHA256.HashData(payload));

            var spec = new DependencyDownloadSpec(
                "test-presentmon",
                "测试组件",
                "Test Binary",
                "https://github.com/GameTechDev/PresentMon/releases/download/v2.6.0/PresentMon-2.6.0-x64.exe",
                "https://github.com/GameTechDev/PresentMon/releases/tag/v2.6.0",
                "PresentMon-2.6.0-x64.exe",
                DependencyInstallMode.AutoDeploySingleFile,
                ExpectedSha256: expectedSha,
                TargetRelativePath: @"Tools\PresentMon\PresentMon-2.6.0-x64.exe");

            using var okClient = new HttpClient(new StubHttpHandler(_ =>
                new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(payload),
                }));
            using var service = new DependencyDownloadService(okClient, tempRoot, Path.Combine(tempRoot, "Downloads"));

            var okResult = await service.DownloadAsync(spec);
            Assert.True(okResult.Succeeded);
            Assert.True(okResult.AutoDeployed);
            var deployedPath = Path.Combine(tempRoot, "Tools", "PresentMon", "PresentMon-2.6.0-x64.exe");
            Assert.True(File.Exists(deployedPath));
            Assert.Equal(payload, await File.ReadAllBytesAsync(deployedPath));

            // Now serve tampered bytes; existing verified file must remain untouched and no .part file may remain.
            var tampered = Encoding.UTF8.GetBytes("tampered-payload");
            using var badClient = new HttpClient(new StubHttpHandler(_ =>
                new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(tampered),
                }));
            using var badService = new DependencyDownloadService(badClient, tempRoot, Path.Combine(tempRoot, "Downloads"));

            var badResult = await badService.DownloadAsync(spec);
            Assert.False(badResult.Succeeded);
            Assert.Equal(payload, await File.ReadAllBytesAsync(deployedPath));
            Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(deployedPath)!, "*.part"));
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public async Task DownloadService_RestoresMissingCompanionFromVerifiedReleaseZip()
    {
        var tempRoot = CreateTempDirectory();
        try
        {
            var agentBytes = Encoding.UTF8.GetBytes("mock-agent-binary-v1.3.3");
            byte[] zipBytes;
            using (var ms = new MemoryStream())
            {
                using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
                {
                    var entry = zip.CreateEntry("TuringInsight.Agent.exe");
                    await using var entryStream = entry.Open();
                    await entryStream.WriteAsync(agentBytes);
                }

                zipBytes = ms.ToArray();
            }

            var zipSha = Convert.ToHexString(SHA256.HashData(zipBytes));
            const string zipName = "TuringInsight-1.3.3-win-x64-portable-r169.zip";
            var sumsText = $"{zipSha}  {zipName}\n";
            var releaseJson = $$"""
            {
              "assets": [
                {
                  "name": "{{zipName}}",
                  "browser_download_url": "https://github.com/FelixSolomonLiu/TuringInsight/releases/download/v1.3.3-r169/{{zipName}}"
                },
                {
                  "name": "TuringInsight-1.3.3-win-x64-portable-r169-SHA256SUMS.txt",
                  "browser_download_url": "https://github.com/FelixSolomonLiu/TuringInsight/releases/download/v1.3.3-r169/SHA256SUMS.txt"
                }
              ]
            }
            """;

            using var client = new HttpClient(new StubHttpHandler(request =>
            {
                var url = request.RequestUri!.AbsoluteUri;
                if (url == DependencyDownloadCatalog.TuringInsightReleasesLatestApi)
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(releaseJson, Encoding.UTF8, "application/json"),
                    };
                }

                if (url.EndsWith("SHA256SUMS.txt", StringComparison.Ordinal))
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(sumsText, Encoding.UTF8, "text/plain"),
                    };
                }

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(zipBytes),
                };
            }));

            using var service = new DependencyDownloadService(client, tempRoot, Path.Combine(tempRoot, "Downloads"));
            var spec = DependencyDownloadCatalog.TryGet("companion-agent")!;
            var result = await service.DownloadAsync(spec);

            Assert.True(result.Succeeded, result.MessageEn);
            Assert.True(result.AutoDeployed);
            var restoredAgent = Path.Combine(tempRoot, "TuringInsight.Agent.exe");
            Assert.True(File.Exists(restoredAgent));
            Assert.Equal(agentBytes, await File.ReadAllBytesAsync(restoredAgent));
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public async Task ReadinessService_InspectsAll14ItemsAndExcludesNotApplicableFromMissingCount()
    {
        var entries = new[]
        {
            new EnvironmentCheckEntry("a1", EnvironmentCheckCategory.Companion, EnvironmentItemHealth.Ready, "A1", "A1", "OK", "OK", "I1", "I1", EnvironmentActionKind.None),
            new EnvironmentCheckEntry("b1", EnvironmentCheckCategory.Drivers, EnvironmentItemHealth.ActionRequired, "PawnIO 驱动", "PawnIO Driver", "Missing", "Missing", "CPU 温度", "CPU Temp", EnvironmentActionKind.DirectDownload, "pawnio-setup"),
            new EnvironmentCheckEntry("b3", EnvironmentCheckCategory.Drivers, EnvironmentItemHealth.NotApplicable, "联想固件", "Lenovo WMI", "N/A", "N/A", "拯救者温度", "Legion Temp", EnvironmentActionKind.None),
            new EnvironmentCheckEntry("c1", EnvironmentCheckCategory.Permissions, EnvironmentItemHealth.SignOutRequired, "ETW 权限组", "ETW Group", "Sign-out", "Sign-out", "游戏 FPS", "Game FPS", EnvironmentActionKind.None),
            new EnvironmentCheckEntry("d1", EnvironmentCheckCategory.Optional, EnvironmentItemHealth.OptionalInactive, "外部 LHM", "External LHM", "Optional", "Optional", "8085 回环", "8085 Loopback", EnvironmentActionKind.DirectDownload, "lhm-0.9.6"),
        };

        var report = EnvironmentReadinessService.BuildReport(DateTimeOffset.UtcNow, entries);
        Assert.Equal(1, report.ReadyCount);
        Assert.Equal(2, report.ActionRequiredCount);
        Assert.Equal(1, report.OptionalCount);
        Assert.Contains("PawnIO", report.ImpactHeadlineZh, StringComparison.Ordinal);
        Assert.DoesNotContain("联想固件", report.ImpactHeadlineZh, StringComparison.Ordinal);

        var emptyDir = CreateTempDirectory();
        try
        {
            var liveService = new EnvironmentReadinessService(emptyDir);
            var liveReport = await liveService.InspectAsync(new EnvironmentRuntimeContext(
                AgentEnabled: false,
                AgentConnectionState: "IN-PROCESS",
                AgentIsElevated: false,
                HistoryDatabasePath: Path.Combine(emptyDir, "history.db")));

            var expectedCount = OperatingSystem.IsWindows() ? 14 : 6;
            Assert.Equal(expectedCount, liveReport.Entries.Count);
            Assert.Equal(expectedCount, liveReport.Entries.Select(static e => e.Id).Distinct(StringComparer.Ordinal).Count());
            if (OperatingSystem.IsWindows())
            {
                var agent = Assert.Single(liveReport.Entries, static e => e.Id == "companion-agent");
                Assert.Equal(EnvironmentItemHealth.ActionRequired, agent.Health);
            }
            else
            {
                Assert.Single(liveReport.Entries, static e => e.Id == "linux-os-runtime");
            }
        }
        finally
        {
            TryDeleteDirectory(emptyDir);
        }
    }

    [Fact]
    public async Task ViewModel_NavigatesToEnvironmentTab_FiltersMissingItems_AndSwitchesLanguage()
    {
        var tempRoot = CreateTempDirectory();
        try
        {
            var vm = HardwareDashboard.TestSupport.PresentationViewModelFixture.Create();
            var fakeService = new StubEnvironmentReadinessService();
            using var downloadService = new DependencyDownloadService(
                new HttpClient(new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound))),
                tempRoot,
                Path.Combine(tempRoot, "Downloads"));
            vm.ConfigureEnvironmentServices(fakeService, downloadService);

            vm.OpenEnvironmentSettingsCommand.Execute(null);
            await vm.RefreshEnvironmentChecksAsync();

            Assert.Equal("Settings", vm.SelectedPage);
            Assert.True(vm.IsSettingsTabEnvironment);
            Assert.True(vm.HasEnvironmentActionRequired);
            Assert.Equal(1, vm.EnvironmentActionRequiredCount);
            Assert.Single(vm.EnvironmentCompanionItems);
            Assert.Single(vm.EnvironmentDriverItems);

            vm.ToggleMissingEnvironmentItemsOnlyCommand.Execute(null);
            Assert.True(vm.ShowMissingEnvironmentItemsOnly);
            Assert.Empty(vm.EnvironmentCompanionItems);
            Assert.Single(vm.EnvironmentDriverItems);

            vm.Text.SetLanguage(UiLanguage.English);
            HardwareDashboard.TestSupport.PresentationViewModelFixture.Invoke(vm, "RefreshEnvironmentLanguage");
            Assert.Contains("Ready", vm.EnvironmentSummaryCountsText, StringComparison.Ordinal);
            Assert.Equal("ACTION NEEDED", vm.EnvironmentDriverItems[0].HealthBadgeText);
        }
        finally
        {
            TryDeleteDirectory(tempRoot);
        }
    }

    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "TuringInsight-EnvTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
        }
    }

    private sealed class StubEnvironmentReadinessService : IEnvironmentReadinessService
    {
        public Task<EnvironmentReadinessReport> InspectAsync(
            EnvironmentRuntimeContext context,
            CancellationToken cancellationToken = default)
        {
            var entries = new[]
            {
                new EnvironmentCheckEntry(
                    "companion-presentmon",
                    EnvironmentCheckCategory.Companion,
                    EnvironmentItemHealth.Ready,
                    "PresentMon 帧率采集器",
                    "PresentMon Frame Monitor",
                    "已就绪",
                    "Ready",
                    "游戏 FPS",
                    "Game FPS",
                    EnvironmentActionKind.None,
                    "presentmon-2.6.0"),
                new EnvironmentCheckEntry(
                    "driver-pawnio",
                    EnvironmentCheckCategory.Drivers,
                    EnvironmentItemHealth.ActionRequired,
                    "PawnIO 硬件访问驱动",
                    "PawnIO Hardware Driver",
                    "未安装",
                    "Not detected",
                    "CPU 温度与主板风扇",
                    "CPU temperature and motherboard fans",
                    EnvironmentActionKind.DirectDownload,
                    "pawnio-setup"),
            };
            return Task.FromResult(EnvironmentReadinessService.BuildReport(DateTimeOffset.Now, entries));
        }

        public Task<(bool Succeeded, string MessageZh, string MessageEn)> RebuildPdhCountersAsync(
            CancellationToken cancellationToken = default) =>
            Task.FromResult((true, "已重建", "Rebuilt"));
    }

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = responder(request);
            response.RequestMessage ??= request;
            return Task.FromResult(response);
        }
    }
}
