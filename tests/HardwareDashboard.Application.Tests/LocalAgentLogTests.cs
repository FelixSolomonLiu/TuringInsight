// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.UI.Services;

namespace HardwareDashboard.Application.Tests;

public sealed class LocalAgentLogTests
{
    [Fact]
    public void Write_RotatesBoundedLifecycleLog()
    {
        var directory = Path.Combine(Path.GetTempPath(), "TuringInsight.Tests", Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "agent.log");
        try
        {
            var log = new LocalAgentLog(path);
            log.Write(new string('x', 262_144));
            log.Write("after rotation");

            Assert.True(File.Exists(path));
            Assert.True(File.Exists(path + ".1"));
            Assert.Contains("after rotation", File.ReadAllText(path), StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }
}
