// SPDX-License-Identifier: GPL-3.0-or-later

namespace HardwareDashboard.UI.Services;

public enum MinimizeToTrayPromptAction
{
    Cancel = 0,
    MinimizeToTray = 1,
    MinimizeToTaskbar = 2,
}

public sealed record MinimizeToTrayPromptResult(
    MinimizeToTrayPromptAction Action,
    bool RememberChoice);
