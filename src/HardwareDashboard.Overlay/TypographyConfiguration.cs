using Avalonia.Media;

namespace HardwareDashboard.Overlay;

/// <summary>Shared by the desktop, independent HUD and layout renderer.</summary>
public static class TypographyConfiguration
{
    public static FontManagerOptions CreateFontOptions() => new()
    {
        FontFallbacks =
        [
            new FontFallback
            {
                FontFamily = new FontFamily("avares://TuringInsight.Overlay/Assets/Fonts/CJK#TuringInsight CJK"),
            },
        ],
    };
}
