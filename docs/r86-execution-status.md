# TuringInsight 1.3.3 r86 — execution status

## Implemented

- Replaced the live-card stretch with a one-sided, edge-anchored island shell. It starts as a 12 × 96 capsule, expands to the quick-overview sheet, and condenses back to the same capsule.
- The shell's rounded corners follow the shape continuously; the seven live cards appear only near the end of expansion and disappear early during collapse.
- Top-level window dimensions change at transition boundaries, not every animation frame. Reversing direction resumes from the current shape. The Readable motion profile still skips the animation.
- The existing game-visibility preference remains unchanged. By default the edge panel is hidden while the game's HUD is connected; users can opt in to in-game edge hover.

## Automated evidence

- 263 application/UI tests passed, including island geometry and mid-transition reversal.
- Avalonia headless layout gate passed: 10 overview cases, 70 page cases, and Chinese/English quick-overview cases, all without reported clipping.
- A 24-frame opening/closing replay was rendered entirely in headless Skia, without input to the active desktop. Median render 0.36 ms, p95 2.07 ms in this isolated replay. These numbers are **not** native game frame times.

## Not claimed

- No game window was activated, resized, clicked or closed during this work. The currently running r85 instance was left untouched.
- Smoothness over an exclusive-fullscreen game, different DPI monitors, and actual mouse hover must still be judged in a later hands-on session. The headless replay does not prove those conditions.
