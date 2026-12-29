// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO.Compression;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using HardwareDashboard.Contracts;

namespace HardwareDashboard.UI.Services;

public interface IDependencyDownloadService
{
    string DownloadsDirectory { get; }

    Task<DependencyDownloadResult> DownloadAsync(
        DependencyDownloadSpec spec,
        IProgress<DependencyDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default);

    Task<DependencyDownloadResult> ImportLocalFileAsync(
        DependencyDownloadSpec spec,
        string sourceFilePath,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Whitelisted HTTPS downloader with streaming progress, mandatory SHA-256 verification for
/// bundled binaries, WinVerifyTrust Authenticode checks for installers, and zero silent installs.
/// </summary>
public sealed class DependencyDownloadService : IDependencyDownloadService, IDisposable
{
    private const long MaximumDownloadBytes = 350L * 1024 * 1024;
    private readonly HttpClient _httpClient;
    private readonly string _baseDirectory;
    private readonly bool _ownsClient;

    public DependencyDownloadService(
        HttpClient? httpClient = null,
        string? baseDirectory = null,
        string? downloadsDirectory = null)
    {
        _baseDirectory = string.IsNullOrWhiteSpace(baseDirectory)
            ? AppContext.BaseDirectory
            : baseDirectory;
        DownloadsDirectory = string.IsNullOrWhiteSpace(downloadsDirectory)
            ? GetDefaultDownloadsDirectory()
            : downloadsDirectory;

        if (httpClient is not null)
        {
            _httpClient = httpClient;
            _ownsClient = false;
        }
        else
        {
            _httpClient = CreateDefaultClient();
            _ownsClient = true;
        }
    }

    public string DownloadsDirectory { get; }

    public async Task<DependencyDownloadResult> DownloadAsync(
        DependencyDownloadSpec spec,
        IProgress<DependencyDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(spec);

        try
        {
            if (spec.InstallMode == DependencyInstallMode.RestoreCompanionFromOfficialRelease)
            {
                return await RestoreCompanionFromReleaseAsync(spec, progress, cancellationToken).ConfigureAwait(false);
            }

            if (!Uri.TryCreate(spec.DirectUrl, UriKind.Absolute, out var requestUri) ||
                !DependencyDownloadCatalog.IsAllowedHttpsUrl(requestUri))
            {
                return Fail(
                    "下载地址不在官方白名单内，已拒绝连接。",
                    "Download URL is outside the official HTTPS allowlist.");
            }

            var destinationPath = ResolveDestinationPath(spec);
            var directory = Path.GetDirectoryName(destinationPath);
            if (string.IsNullOrWhiteSpace(directory))
            {
                return Fail("目标下载目录无效。", "Invalid destination directory.");
            }

            Directory.CreateDirectory(directory);
            var partPath = destinationPath + $".{Guid.NewGuid():N}.part";

            try
            {
                progress?.Report(new DependencyDownloadProgress(
                    spec.Id,
                    0,
                    null,
                    "正在连接官方下载源...",
                    "Connecting to official download source..."));

                var sha256Hex = await StreamUrlToFileAsync(
                    requestUri,
                    partPath,
                    spec.Id,
                    progress,
                    cancellationToken).ConfigureAwait(false);

                if (!string.IsNullOrWhiteSpace(spec.ExpectedSha256) &&
                    !string.Equals(sha256Hex, spec.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
                {
                    TryDelete(partPath);
                    return Fail(
                        $"SHA-256 校验未通过（实际 {sha256Hex[..12]}... ≠ 锁定官方值），文件已安全丢弃。",
                        $"SHA-256 verification failed ({sha256Hex[..12]}... != pinned hash); file discarded.");
                }

                bool? sigValid = spec.VerifyAuthenticode ? VerifyAuthenticodeSignature(partPath) : null;
                if (spec.VerifyAuthenticode && sigValid == false)
                {
                    TryDelete(partPath);
                    return Fail(
                        "安装包未通过 Windows Authenticode 数字签名校验，已安全拦截。",
                        "Installer failed Windows Authenticode signature verification and was blocked.");
                }

                File.Move(partPath, destinationPath, overwrite: true);

                if (spec.InstallMode == DependencyInstallMode.AutoDeploySingleFile)
                {
                    return new DependencyDownloadResult(
                        true,
                        AutoDeployed: true,
                        destinationPath,
                        sha256Hex,
                        sigValid,
                        $"已直链下载并通过 SHA-256 强校验，自动部署至 {spec.TargetRelativePath}。",
                        $"Downloaded, SHA-256 verified, and deployed to {spec.TargetRelativePath}.");
                }

                var sigBadgeZh = sigValid == true ? " · 数字签名有效" : string.Empty;
                var sigBadgeEn = sigValid == true ? " · Authenticode valid" : string.Empty;
                return new DependencyDownloadResult(
                    true,
                    AutoDeployed: false,
                    destinationPath,
                    sha256Hex,
                    sigValid,
                    $"已下载至本机目录（SHA-256 {sha256Hex[..12]}...{sigBadgeZh}）。请点击“启动安装程序”确认安装。",
                    $"Saved to Downloads (SHA-256 {sha256Hex[..12]}...{sigBadgeEn}). Click 'Launch Installer' to install.");
            }
            finally
            {
                TryDelete(partPath);
            }
        }
        catch (OperationCanceledException)
        {
            return Fail("下载已取消。", "Download cancelled.");
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return Fail(
                $"直链下载失败（{ex.GetType().Name}: {ex.Message}）。可点击右侧“更多 ▾ → 浏览器打开直链”下载。",
                $"Direct download failed ({ex.GetType().Name}: {ex.Message}). Use 'More ▾ -> Download in Browser' as fallback.");
        }
    }

    public async Task<DependencyDownloadResult> ImportLocalFileAsync(
        DependencyDownloadSpec spec,
        string sourceFilePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(spec);
        if (string.IsNullOrWhiteSpace(sourceFilePath) || !File.Exists(sourceFilePath))
        {
            return Fail("所选本地文件不存在。", "Selected local file does not exist.");
        }

        try
        {
            // Support importing a companion exe either directly or from a downloaded portable .zip archive.
            if (spec.InstallMode == DependencyInstallMode.RestoreCompanionFromOfficialRelease &&
                sourceFilePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                var targetName = NormalizeRelativePath(spec.TargetRelativePath ?? spec.FileName);
                var targetPath = Path.Combine(_baseDirectory, targetName);
                var extracted = ExtractNamedEntryFromZip(sourceFilePath, targetName, targetPath);
                return extracted
                    ? new DependencyDownloadResult(
                        true,
                        true,
                        targetPath,
                        await ComputeFileSha256Async(targetPath, cancellationToken).ConfigureAwait(false),
                        null,
                        $"已从本地官方压缩包提取补齐 {targetName}。",
                        $"Extracted and restored {targetName} from local portable archive.")
                    : Fail(
                        $"所选压缩包中未找到 {targetName}。",
                        $"Archive does not contain {targetName}.");
            }

            var sha256Hex = await ComputeFileSha256Async(sourceFilePath, cancellationToken).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(spec.ExpectedSha256) &&
                !string.Equals(sha256Hex, spec.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
            {
                return Fail(
                    $"所选文件的 SHA-256（{sha256Hex[..12]}...）与官方锁定哈希不一致，已拒绝导入。",
                    $"Selected file SHA-256 ({sha256Hex[..12]}...) does not match official pinned hash.");
            }

            bool? sigValid = spec.VerifyAuthenticode ? VerifyAuthenticodeSignature(sourceFilePath) : null;
            if (spec.VerifyAuthenticode && sigValid == false)
            {
                return Fail(
                    "所选安装包未通过 Windows Authenticode 数字签名验证。",
                    "Selected installer failed Windows Authenticode signature verification.");
            }

            if (spec.InstallMode is DependencyInstallMode.AutoDeploySingleFile or DependencyInstallMode.RestoreCompanionFromOfficialRelease)
            {
                var targetPath = ResolveDestinationPath(spec);
                Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
                if (!string.Equals(Path.GetFullPath(sourceFilePath), Path.GetFullPath(targetPath), StringComparison.OrdinalIgnoreCase))
                {
                    File.Copy(sourceFilePath, targetPath, overwrite: true);
                }

                return new DependencyDownloadResult(
                    true,
                    true,
                    targetPath,
                    sha256Hex,
                    sigValid,
                    $"本地文件校验通过，已部署至 {spec.TargetRelativePath ?? spec.FileName}。",
                    $"Local file verified and deployed to {spec.TargetRelativePath ?? spec.FileName}.");
            }

            return new DependencyDownloadResult(
                true,
                false,
                sourceFilePath,
                sha256Hex,
                sigValid,
                $"已定位本地安装包（SHA-256 {sha256Hex[..12]}...），可点击“启动安装程序”。",
                $"Local package verified (SHA-256 {sha256Hex[..12]}...). Click 'Launch Installer' to open.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return Fail($"本地文件导入失败：{ex.Message}", $"Local import failed: {ex.Message}");
        }
    }

    private async Task<DependencyDownloadResult> RestoreCompanionFromReleaseAsync(
        DependencyDownloadSpec spec,
        IProgress<DependencyDownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        var apiUri = new Uri(DependencyDownloadCatalog.TuringInsightReleasesLatestApi);
        progress?.Report(new DependencyDownloadProgress(
            spec.Id,
            0,
            null,
            "正在查询 GitHub 官方最新发行包清单...",
            "Querying latest official GitHub Release manifest..."));

        using var apiResponse = await _httpClient
            .GetAsync(apiUri, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        apiResponse.EnsureSuccessStatusCode();

        await using var jsonStream = await apiResponse.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var doc = await JsonDocument.ParseAsync(jsonStream, cancellationToken: cancellationToken).ConfigureAwait(false);

        string? zipUrl = null;
        string? zipName = null;
        string? sumsUrl = null;
        var archRid = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture switch
        {
            System.Runtime.InteropServices.Architecture.Arm64 => "win-arm64",
            _ => "win-x64",
        };
        var expectedSumSuffix = "-SHA256SUMS.txt";
        var candidates = new List<(string Name, string Url)>();
        var checksumAssets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (doc.RootElement.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assets.EnumerateArray())
            {
                var name = asset.TryGetProperty("name", out var n) ? n.GetString() : null;
                var url = asset.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(url))
                {
                    continue;
                }

                if (name.Contains("portable", StringComparison.OrdinalIgnoreCase) &&
                    name.Contains(archRid, StringComparison.OrdinalIgnoreCase) &&
                    name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                {
                    candidates.Add((name, url));
                }
                else if (name.EndsWith(expectedSumSuffix, StringComparison.OrdinalIgnoreCase))
                {
                    checksumAssets[name] = url;
                }
            }
        }

        if (candidates.Count > 0)
        {
            (zipName, zipUrl) = candidates[0];
            var baseName = Path.GetFileNameWithoutExtension(zipName);
            if (!checksumAssets.TryGetValue(baseName + expectedSumSuffix, out sumsUrl))
            {
                checksumAssets.TryGetValue($"TuringInsight-{archRid}{expectedSumSuffix}", out sumsUrl);
            }
        }

        if (zipUrl is null || zipName is null ||
            !Uri.TryCreate(zipUrl, UriKind.Absolute, out var zipUri) ||
            !DependencyDownloadCatalog.IsAllowedHttpsUrl(zipUri))
        {
            return Fail(
                $"未在最新官方 Release 中找到匹配当前架构（{archRid}）的便携包资产，请点击“更多 ▾ → 浏览器打开直链”查看发布页。",
                $"Could not locate {archRid} portable ZIP in the latest GitHub Release; open the release page in browser.");
        }

        string? expectedZipSha = null;
        if (sumsUrl is not null &&
            Uri.TryCreate(sumsUrl, UriKind.Absolute, out var sumsUri) &&
            DependencyDownloadCatalog.IsAllowedHttpsUrl(sumsUri))
        {
            var sumsText = await _httpClient.GetStringAsync(sumsUri, cancellationToken).ConfigureAwait(false);
            expectedZipSha = ParseExpectedChecksum(sumsText, zipName);
        }

        // Fail-closed: never extract a downloaded companion executable without a verified SHA-256 checksum.
        if (string.IsNullOrWhiteSpace(expectedZipSha))
        {
            return Fail(
                $"未找到 {zipName} 对应的官方 SHA-256 校验文件，为保障安全已中止下载。",
                $"Missing official SHA-256 checksum for {zipName}; aborted for integrity safety.");
        }

        Directory.CreateDirectory(DownloadsDirectory);
        var stagingZip = Path.Combine(DownloadsDirectory, $"{zipName}.{Guid.NewGuid():N}.part");
        try
        {
            var actualZipSha = await StreamUrlToFileAsync(
                zipUri,
                stagingZip,
                spec.Id,
                progress,
                cancellationToken).ConfigureAwait(false);

            if (!string.Equals(actualZipSha, expectedZipSha, StringComparison.OrdinalIgnoreCase))
            {
                return Fail(
                    "便携包 SHA-256 与官方 SHA256SUMS.txt 不一致，已中止提取。",
                    "Portable ZIP SHA-256 did not match official SHA256SUMS.txt; aborted.");
            }

            var targetName = NormalizeRelativePath(spec.TargetRelativePath ?? spec.FileName);
            var targetPath = Path.Combine(_baseDirectory, targetName);
            if (!ExtractNamedEntryFromZip(stagingZip, targetName, targetPath))
            {
                return Fail(
                    $"官方压缩包中未包含 {targetName}。",
                    $"Official portable archive did not contain {targetName}.");
            }

            var deployedSha = await ComputeFileSha256Async(targetPath, cancellationToken).ConfigureAwait(false);
            return new DependencyDownloadResult(
                true,
                AutoDeployed: true,
                targetPath,
                deployedSha,
                null,
                $"已从官方发行包校验并自动提取补齐 {targetName}。",
                $"Verified official release and restored {targetName}.");
        }
        finally
        {
            TryDelete(stagingZip);
        }
    }

    internal static string? ParseExpectedChecksum(string sumsContent, string targetFileName)
    {
        if (string.IsNullOrWhiteSpace(sumsContent) || string.IsNullOrWhiteSpace(targetFileName))
        {
            return null;
        }

        foreach (var rawLine in sumsContent.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = rawLine.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 &&
                parts[0].Length == 64 &&
                string.Equals(parts[^1].TrimStart('*'), targetFileName, StringComparison.OrdinalIgnoreCase))
            {
                return parts[0].ToUpperInvariant();
            }
        }

        return null;
    }

    private static bool ExtractNamedEntryFromZip(string zipFilePath, string entryFileName, string destinationPath)
    {
        using var archive = ZipFile.OpenRead(zipFilePath);
        var entry = archive.Entries.FirstOrDefault(e =>
            string.Equals(e.FullName.Replace('\\', '/'), entryFileName.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase) ||
            string.Equals(e.Name, Path.GetFileName(entryFileName), StringComparison.OrdinalIgnoreCase));
        if (entry is null)
        {
            return false;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);
        var tempOut = destinationPath + $".{Guid.NewGuid():N}.tmp";
        try
        {
            entry.ExtractToFile(tempOut, overwrite: true);
            File.Move(tempOut, destinationPath, overwrite: true);
            return true;
        }
        finally
        {
            TryDelete(tempOut);
        }
    }

    private async Task<string> StreamUrlToFileAsync(
        Uri requestUri,
        string destinationFilePath,
        string specId,
        IProgress<DependencyDownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        using var response = await _httpClient
            .GetAsync(requestUri, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        if (response.RequestMessage?.RequestUri is { } finalUri &&
            !DependencyDownloadCatalog.IsAllowedHttpsUrl(finalUri))
        {
            throw new IOException($"Redirected host '{finalUri.Host}' is outside the official HTTPS allowlist.");
        }

        var totalBytes = response.Content.Headers.ContentLength;
        if (totalBytes is > MaximumDownloadBytes)
        {
            throw new IOException("Remote file exceeds the 350 MiB safety limit.");
        }

        await using var networkStream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using var fileStream = new FileStream(
            destinationFilePath,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            65_536,
            useAsync: true);

        using var sha256 = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[65_536];
        long totalRead = 0;
        var lastReportTick = 0L;

        while (true)
        {
            var read = await networkStream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            totalRead += read;
            if (totalRead > MaximumDownloadBytes)
            {
                throw new IOException("Download exceeded the 350 MiB safety limit.");
            }

            sha256.AppendData(buffer, 0, read);
            await fileStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);

            var nowTick = Environment.TickCount64;
            if (nowTick - lastReportTick >= 100 || totalRead == totalBytes)
            {
                lastReportTick = nowTick;
                var mbDone = totalRead / 1_048_576d;
                var progressTextZh = totalBytes is > 0
                    ? $"正在下载 {mbDone:0.0} / {totalBytes.Value / 1_048_576d:0.0} MiB ({totalRead * 100d / totalBytes.Value:0}%)"
                    : $"正在下载 {mbDone:0.0} MiB...";
                var progressTextEn = totalBytes is > 0
                    ? $"Downloading {mbDone:0.0} / {totalBytes.Value / 1_048_576d:0.0} MiB ({totalRead * 100d / totalBytes.Value:0}%)"
                    : $"Downloading {mbDone:0.0} MiB...";
                progress?.Report(new DependencyDownloadProgress(specId, totalRead, totalBytes, progressTextZh, progressTextEn));
            }
        }

        await fileStream.FlushAsync(cancellationToken).ConfigureAwait(false);
        return Convert.ToHexString(sha256.GetHashAndReset());
    }

    private string ResolveDestinationPath(DependencyDownloadSpec spec)
    {
        if (spec.InstallMode is DependencyInstallMode.AutoDeploySingleFile or DependencyInstallMode.RestoreCompanionFromOfficialRelease &&
            !string.IsNullOrWhiteSpace(spec.TargetRelativePath))
        {
            return Path.Combine(_baseDirectory, NormalizeRelativePath(spec.TargetRelativePath));
        }

        return Path.Combine(DownloadsDirectory, spec.FileName);
    }

    private static string NormalizeRelativePath(string relativePath) =>
        relativePath.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);

    public static async Task<string> ComputeFileSha256Async(string path, CancellationToken cancellationToken = default)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            65_536,
            useAsync: true);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexString(hash);
    }

    public static bool VerifyAuthenticodeSignature(string filePath)
    {
        if (!OperatingSystem.IsWindows())
        {
            return true;
        }

        var fileNamePtr = Marshal.StringToCoTaskMemUni(filePath);
        var fileInfoPtr = nint.Zero;
        try
        {
            var fileInfo = new NativeMethods.WinTrustFileInfo
            {
                StructSize = (uint)Marshal.SizeOf<NativeMethods.WinTrustFileInfo>(),
                FilePath = fileNamePtr,
                FileHandle = nint.Zero,
                KnownSubject = nint.Zero,
            };
            fileInfoPtr = Marshal.AllocCoTaskMem(Marshal.SizeOf<NativeMethods.WinTrustFileInfo>());
            Marshal.StructureToPtr(fileInfo, fileInfoPtr, fDeleteOld: false);

            var trustData = new NativeMethods.WinTrustData
            {
                StructSize = (uint)Marshal.SizeOf<NativeMethods.WinTrustData>(),
                PolicyCallbackData = nint.Zero,
                SipClientData = nint.Zero,
                UiChoice = 2, // WTD_UI_NONE
                RevocationChecks = 0, // WTD_REVOKE_NONE (offline-safe trust chain check)
                UnionChoice = 1, // WTD_CHOICE_FILE
                FileInfoPtr = fileInfoPtr,
                StateAction = 1, // WTD_STATEACTION_VERIFY
                StateData = nint.Zero,
                UrlReference = nint.Zero,
                ProvFlags = 0x00000010, // WTD_CACHE_ONLY_URL_RETRIEVAL
                UiContext = 0,
                SignatureSettings = nint.Zero,
            };
            var actionId = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
            var result = NativeMethods.WinVerifyTrust(nint.Zero, ref actionId, ref trustData);
            trustData.StateAction = 2; // WTD_STATEACTION_CLOSE
            _ = NativeMethods.WinVerifyTrust(nint.Zero, ref actionId, ref trustData);
            return result == 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (fileInfoPtr != nint.Zero)
            {
                Marshal.FreeCoTaskMem(fileInfoPtr);
            }

            Marshal.FreeCoTaskMem(fileNamePtr);
        }
    }

    private static string GetDefaultDownloadsDirectory()
    {
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var downloadsRoot = string.IsNullOrWhiteSpace(userProfile)
            ? Path.GetTempPath()
            : Path.Combine(userProfile, "Downloads");
        return Path.Combine(downloadsRoot, "TuringInsight-Downloads");
    }

    private static HttpClient CreateDefaultClient()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 6,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
            ConnectTimeout = TimeSpan.FromSeconds(15),
        };
        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromMinutes(10),
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(ProductBrand.UserAgent);
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json, application/octet-stream, */*");
        return client;
    }

    private static DependencyDownloadResult Fail(string zh, string en) =>
        new(false, false, null, null, null, zh, en);

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
        }
    }

    public void Dispose()
    {
        if (_ownsClient)
        {
            _httpClient.Dispose();
        }
    }

    private static class NativeMethods
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct WinTrustFileInfo
        {
            public uint StructSize;
            public nint FilePath;
            public nint FileHandle;
            public nint KnownSubject;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct WinTrustData
        {
            public uint StructSize;
            public nint PolicyCallbackData;
            public nint SipClientData;
            public uint UiChoice;
            public uint RevocationChecks;
            public uint UnionChoice;
            public nint FileInfoPtr;
            public uint StateAction;
            public nint StateData;
            public nint UrlReference;
            public uint ProvFlags;
            public uint UiContext;
            public nint SignatureSettings;
        }

        [DllImport("wintrust.dll", ExactSpelling = true, PreserveSig = true)]
        internal static extern int WinVerifyTrust(
            nint hwnd,
            [In] ref Guid actionId,
            [In, Out] ref WinTrustData data);
    }
}
