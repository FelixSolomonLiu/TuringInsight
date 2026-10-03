// SPDX-License-Identifier: GPL-3.0-or-later

namespace HardwareDashboard.Contracts;

/// <summary>
/// Canonical product branding shared by the UI and the local Agent. Internal
/// namespaces and project identifiers intentionally remain HardwareDashboard for
/// source compatibility, while every user-facing surface uses these names.
/// </summary>
public static class ProductBrand
{
    public const string ChineseName = "图灵洞见";

    public const string EnglishName = "TuringInsight";

    public const string AgentEnglishName = EnglishName + ".Agent";

    public const string UiEnglishName = EnglishName;

    public const string DataDirectoryName = EnglishName;

    public const string LegacyDataDirectoryName = "HardwareDashboard";

    public const string StartupValueName = EnglishName;

    // Kept only to clean up a startup entry created by pre-branding builds.
    public const string LegacyStartupValueName = LegacyDataDirectoryName;

    public const string InstanceId = EnglishName + ".UI.v1";

    public const string AgentPipeName = AgentEnglishName + ".v1";

    // One read-only pipe service is shared by all dashboard launch attempts in a Windows session.
    // This prevents repeated UAC launches from leaving duplicate Agent processes behind.
    public const string AgentInstanceId = EnglishName + ".Agent.v1";

    public const string LegacyAgentPipeName = "HardwareDashboard.Agent.v1";

    public const string UserAgent = EnglishName + "/1.3.3-read-only";
}
