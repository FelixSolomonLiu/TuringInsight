// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.Contracts;
using Microsoft.Win32;

namespace HardwareDashboard.UI.Services;

public enum DesktopAlertNotificationSeverity
{
    Information = 0,
    Warning = 1,
    Critical = 2,
}

public sealed record DesktopAlertNotification(
    string SensorId,
    string Title,
    string Message,
    DesktopAlertNotificationSeverity Severity,
    DateTimeOffset CapturedAt,
    bool IsRecovery = false);

public sealed class DesktopNotificationGate
{
    private const int MaximumEntries = 256;
    private readonly TimeSpan _cooldown;
    private readonly Dictionary<string, DateTimeOffset> _lastAccepted = new(StringComparer.Ordinal);

    public DesktopNotificationGate(TimeSpan? cooldown = null)
    {
        _cooldown = cooldown ?? TimeSpan.FromMinutes(1);
        if (_cooldown < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(cooldown));
        }
    }

    public bool TryAccept(DesktopAlertNotification notification, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(notification);
        var key = $"{notification.SensorId}|{notification.Severity}|{notification.IsRecovery}";
        if (_lastAccepted.TryGetValue(key, out var last) && now - last < _cooldown)
        {
            return false;
        }

        if (_lastAccepted.Count >= MaximumEntries)
        {
            var oldest = _lastAccepted.MinBy(static item => item.Value).Key;
            _lastAccepted.Remove(oldest);
        }

        _lastAccepted[key] = now;
        return true;
    }
}

public sealed record StartupRegistrationResult(bool Succeeded, string? Diagnostic = null);

public interface IStartupRegistrationService
{
    bool IsSupported { get; }

    bool IsEnabled();

    StartupRegistrationResult SetEnabled(bool enabled);
}

public sealed class StartupRegistrationService : IStartupRegistrationService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = ProductBrand.StartupValueName;
    private const string LegacyValueName = ProductBrand.LegacyStartupValueName;

    public bool IsSupported => OperatingSystem.IsWindows();

    public bool IsEnabled()
    {
#if WINDOWS
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            if (key?.GetValue(ValueName) is string value && value.Length > 0)
            {
                return true;
            }

            // Treat the legacy value as enabled so upgrading does not silently
            // change the user's preference. It is removed on the next explicit
            // enable/disable action.
            return key?.GetValue(LegacyValueName) is string legacyValue && legacyValue.Length > 0;
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException)
        {
            return false;
        }
#else
        return false;
#endif
    }

    public StartupRegistrationResult SetEnabled(bool enabled)
    {
#if WINDOWS
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
            if (key is null)
            {
                return new StartupRegistrationResult(false, "The current-user startup key is unavailable.");
            }

            if (enabled)
            {
                var executablePath = Environment.ProcessPath;
                if (string.IsNullOrWhiteSpace(executablePath))
                {
                    return new StartupRegistrationResult(false, "The executable path is unavailable.");
                }

                key.SetValue(ValueName, $"\"{executablePath}\" --minimized", RegistryValueKind.String);
                key.DeleteValue(LegacyValueName, throwOnMissingValue: false);
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
                key.DeleteValue(LegacyValueName, throwOnMissingValue: false);
            }

            return new StartupRegistrationResult(true);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException
            or IOException
            or PlatformNotSupportedException)
        {
            return new StartupRegistrationResult(false, exception.GetType().Name);
        }
#else
        return new StartupRegistrationResult(false, "Startup registration is only available on Windows.");
#endif
    }
}
