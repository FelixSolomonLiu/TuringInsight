// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace HardwareDashboard.UI.Services;

public sealed record PresentMonAccessGrantResult(bool Started, string State, string Diagnostic);

public enum PresentMonAccessReadinessState
{
    Unsupported,
    Ready,
    SignOutRequired,
    PermissionRequired,
}

public sealed record PresentMonAccessInspection(
    PresentMonAccessReadinessState State,
    bool IsTokenAuthorized,
    bool IsAccountInGroup,
    string AccountName,
    string GroupName,
    string DiagnosticEn,
    string DiagnosticZh);

/// <summary>
/// Explicit, user-invoked access setup and read-only inspection for the Windows ETW trace session
/// used by PresentMon. Enabling the HUD or opening Settings never calls RequestGrantAsync automatically.
/// </summary>
public sealed class PresentMonAccessService
{
    public const string PerformanceLogUsersSid = "S-1-5-32-559";

    public static PresentMonAccessInspection Inspect()
    {
        if (!OperatingSystem.IsWindows())
        {
            return new PresentMonAccessInspection(
                PresentMonAccessReadinessState.Unsupported,
                false,
                false,
                string.Empty,
                "Performance Log Users",
                "Windows ETW frame capture is supported on Windows 10/11 only.",
                "Windows ETW 逐帧采集仅支持 Windows 10/11。");
        }

        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var accountName = identity.Name;
            var groupSid = new SecurityIdentifier(PerformanceLogUsersSid);
            var principal = new WindowsPrincipal(identity);
            var isAdmin = principal.IsInRole(WindowsBuiltInRole.Administrator);
            var tokenHasGroup = isAdmin ||
                                identity.Groups?.Contains(groupSid) == true ||
                                principal.IsInRole(groupSid);

            var localGroupName = ResolveLocalGroupName(groupSid);
            if (tokenHasGroup)
            {
                return new PresentMonAccessInspection(
                    PresentMonAccessReadinessState.Ready,
                    true,
                    true,
                    accountName,
                    localGroupName,
                    isAdmin
                        ? $"Active session has Administrator ETW trace rights ({accountName})."
                        : $"Active sign-in token includes '{localGroupName}' ({accountName}).",
                    isAdmin
                        ? $"已生效 · 当前会话具备管理员 ETW 追踪权限（{accountName}）。"
                        : $"已生效 · 当前登录会话令牌已包含 {localGroupName} 权限（{accountName}）。");
            }

            var inLocalGroup = identity.User is { } userSid && IsSidMemberOfLocalGroup(localGroupName, userSid);
            if (inLocalGroup)
            {
                return new PresentMonAccessInspection(
                    PresentMonAccessReadinessState.SignOutRequired,
                    false,
                    true,
                    accountName,
                    localGroupName,
                    $"Account '{accountName}' is already in '{localGroupName}', but Windows requires signing out and back in to refresh your token.",
                    $"账户 {accountName} 已加入 {localGroupName} 组，但当前登录令牌尚未刷新；请注销并重新登录 Windows 后生效。");
            }

            return new PresentMonAccessInspection(
                PresentMonAccessReadinessState.PermissionRequired,
                false,
                false,
                accountName,
                localGroupName,
                $"Account '{accountName}' is not in '{localGroupName}'. Non-admin game FPS capture requires one-time UAC group authorization.",
                $"当前账户（{accountName}）尚未加入 {localGroupName} 权限组；非管理员模式下无法采集游戏真实 FPS 与 1% Low。");
        }
        catch (Exception ex) when (ex is SystemException or ExternalException)
        {
            return new PresentMonAccessInspection(
                PresentMonAccessReadinessState.PermissionRequired,
                false,
                false,
                string.Empty,
                "Performance Log Users",
                $"Could not verify Performance Log Users membership ({ex.GetType().Name}).",
                $"无法核验 Performance Log Users 权限组状态（{ex.GetType().Name}）。");
        }
    }

    public async Task<PresentMonAccessGrantResult> RequestGrantAsync()
    {
        if (!OperatingSystem.IsWindows())
        {
            return new PresentMonAccessGrantResult(false, "UNSUPPORTED", "Windows is required.");
        }

        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var accountName = identity.Name;
            var localGroupName = ResolveLocalGroupName(new SecurityIdentifier(PerformanceLogUsersSid));
            var startInfo = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, "net.exe"),
                Arguments = $"localgroup {QuoteWindowsArg(localGroupName)} {QuoteWindowsArg(accountName)} /add",
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return new PresentMonAccessGrantResult(false, "ERROR", "The Windows access helper did not start.");
            }

            await process.WaitForExitAsync().ConfigureAwait(false);
            return process.ExitCode is 0 or 2
                ? new PresentMonAccessGrantResult(
                    true,
                    "SIGN_OUT_REQUIRED",
                    "Membership was updated. Sign out and sign in again before using frame capture.")
                : new PresentMonAccessGrantResult(
                    false,
                    "ERROR",
                    $"The Windows access helper exited with code {process.ExitCode}.");
        }
        catch (Exception exception) when (exception is InvalidOperationException
            or System.ComponentModel.Win32Exception
            or IdentityNotMappedException
            or UnauthorizedAccessException)
        {
            var cancelled = exception is System.ComponentModel.Win32Exception { NativeErrorCode: 1223 };
            return new PresentMonAccessGrantResult(
                false,
                cancelled ? "PERMISSION_REQUIRED" : "ERROR",
                cancelled ? "The UAC request was cancelled." : exception.Message);
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static string ResolveLocalGroupName(SecurityIdentifier groupSid)
    {
        try
        {
            var groupName = ((NTAccount)groupSid.Translate(typeof(NTAccount))).Value;
            var separator = groupName.IndexOf('\\');
            return separator >= 0 ? groupName[(separator + 1)..] : groupName;
        }
        catch (IdentityNotMappedException)
        {
            return "Performance Log Users";
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static bool IsSidMemberOfLocalGroup(string localGroupName, SecurityIdentifier targetUserSid)
    {
        nint buffer = nint.Zero;
        try
        {
            var status = NativeMethods.NetLocalGroupGetMembers(
                null,
                localGroupName,
                0,
                out buffer,
                uint.MaxValue,
                out var entriesRead,
                out _,
                nint.Zero);
            if (status != 0 || buffer == nint.Zero || entriesRead == 0)
            {
                return false;
            }

            for (var i = 0; i < entriesRead; i++)
            {
                var sidPtr = Marshal.ReadIntPtr(buffer, checked(i * nint.Size));
                if (sidPtr == nint.Zero)
                {
                    continue;
                }

                try
                {
                    if (new SecurityIdentifier(sidPtr).Equals(targetUserSid))
                    {
                        return true;
                    }
                }
                catch (ArgumentException)
                {
                }
            }

            return false;
        }
        catch (DllNotFoundException)
        {
            return false;
        }
        finally
        {
            if (buffer != nint.Zero)
            {
                _ = NativeMethods.NetApiBufferFree(buffer);
            }
        }
    }

    private static class NativeMethods
    {
        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        internal static extern int NetLocalGroupGetMembers(
            string? serverName,
            string localGroupName,
            uint level,
            out nint bufPtr,
            uint prefMaxLen,
            out uint entriesRead,
            out uint totalEntries,
            nint resumeHandle);

        [DllImport("netapi32.dll")]
        internal static extern int NetApiBufferFree(nint buffer);
    }

    private static string QuoteWindowsArg(string value)
    {
        if (string.IsNullOrEmpty(value)) return "\"\"";
        if (value.IndexOfAny([' ', '\t', '"']) < 0) return value;
        return "\"" + value.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
    }
}
