// SPDX-License-Identifier: GPL-3.0-or-later

using HardwareDashboard.UI.Services;

namespace HardwareDashboard.Application.Tests;

public sealed class BuildIdentityTests
{
    [Theory]
    [InlineData("1.3.3+r125.d6c0f05c", "1.3.3+r125")]
    [InlineData("1.3.3+r126", "1.3.3+r126")]
    public void Normalize_RemovesAppendedSourceHashFromUserFacingRevision(string raw, string expected) =>
        Assert.Equal(expected, BuildIdentity.Normalize(raw));
}
