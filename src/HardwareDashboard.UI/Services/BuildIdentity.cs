// SPDX-License-Identifier: GPL-3.0-or-later

using System.Reflection;

namespace HardwareDashboard.UI.Services;

public static class BuildIdentity
{
    public static string Current => Normalize(typeof(BuildIdentity).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "UNKNOWN");

    public static string Normalize(string raw)
    {
        ArgumentNullException.ThrowIfNull(raw);
        // .NET may append SourceRevisionId after the explicit InformationalVersion.
        // Keep the package revision visible without placing a long commit hash in the title.
        var suffixStart = raw.IndexOf('+', StringComparison.Ordinal);
        var hashSeparator = suffixStart < 0 ? -1 : raw.IndexOf('.', suffixStart);
        return hashSeparator < 0 ? raw : raw[..hashSeparator];
    }
}
