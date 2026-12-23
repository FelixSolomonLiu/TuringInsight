// SPDX-License-Identifier: GPL-3.0-or-later

using Avalonia;
using Avalonia.Media;

namespace HardwareDashboard.UI.ViewModels;

public sealed record ThemePackCardViewModel(
    string Id,
    string Name,
    string Tag,
    string Summary,
    IBrush CanvasBrush,
    IBrush CardBrush,
    IBrush BorderBrush,
    IBrush AccentBrush,
    IBrush CpuBrush,
    IBrush GpuBrush,
    IBrush MemoryBrush,
    CornerRadius PreviewCornerRadius,
    bool IsSelected);
