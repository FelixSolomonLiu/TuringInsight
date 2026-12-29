# TuringInsight 1.3.3 r83 — quick overview

## Delivered

- Independent transparent, topmost quick-overview window backed by the existing live `MainViewModel`; no simulated data source was added.
- Twelve-pixel edge hit target with a four-pixel visible cyan line; hover opens after 100 ms, auto-collapse waits 500 ms, and clicking opens immediately. The tab can be repositioned along its edge without writing settings on every pointer movement.
- CPU, GPU, memory, disk, network and cooling cards, four-series recent-load chart, alert summary, pin/collapse/full-dashboard actions, and tray entry.
- Left, right and top edge positions; enable, dock, hover, auto-collapse, in-game visibility and shortcut preferences persist in schema 8.
- Ctrl+Shift+Space and Ctrl+Alt+Space shortcut presets. Windows registration failure is shown in settings rather than claiming the shortcut is active.
- The quick panel is hidden during the game's connected HUD state by default; the setting can allow it during games.

## Automated verification

- 258 application/UI tests passed; 31 domain tests passed.
- Existing overview 10-case and full-page 70-case Avalonia layout gates passed.
- New quick-overview Chinese and English headless render cases passed, including metric-card text and concentric-ring checks. Images: `outputs/r83-ui-review/quick-overview-zh.png` and `quick-overview-en.png`.
- Portable ZIP SHA-256 verified; all three executable file versions are `1.3.3.83`, and the Chinese guide is present in the ZIP.

## Physical checks still required

The headless render does not prove real Windows edge hover, global hotkey delivery, tray clicks, multi-monitor DPI behavior or exclusive-fullscreen game interaction. The older r76 app was running during this build and was left untouched. Exit it from its tray menu before launching the r83 executable for hands-on acceptance.
