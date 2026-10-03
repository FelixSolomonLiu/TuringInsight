// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Security.Principal;

namespace HardwareDashboard.UI.Services;

public sealed record PresentMonAccessGrantResult(bool Started, string State, string Diagnostic);

/// <summary>
/// Explicit, user-invoked access setup for the Windows ETW trace session used
/// by PresentMon. Enabling the HUD never calls this service automatically.
/// </summary>
public sealed class PresentMonAccessService
{
    private const string PerformanceLogUsersSid = "S-1-5-32-559";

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
            var groupName = ((NTAccount)new SecurityIdentifier(PerformanceLogUsersSid)
                .Translate(typeof(NTAccount))).Value;
            var separator = groupName.IndexOf('\\');
            var localGroupName = separator >= 0 ? groupName[(separator + 1)..] : groupName;
            var startInfo = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.SystemDirectory, "net.exe"),
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            startInfo.ArgumentList.Add("localgroup");
            startInfo.ArgumentList.Add(localGroupName);
            startInfo.ArgumentList.Add(accountName);
            startInfo.ArgumentList.Add("/add");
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
}
