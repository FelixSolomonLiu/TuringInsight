# TuringInsight 1.3.3 r81 execution status

## Implemented in this revision

- Agent pipe retry now applies its 1–30 second exponential backoff before making another connection attempt.  The dashboard keeps the local read-only telemetry path active during that wait.
- The overview live-load projector preserves each displayed line's extrema inside a shared set of real snapshot columns.  Hovering remains aligned to an actual captured snapshot.
- Long-term hourly history now records the worst sample quality and exposes the real rollup minimum/maximum alongside its average line.  CSV range exports include `minimum` and `maximum` columns.
- The sensors table uses a 40 px comfortable row target and 9–11 px supporting typography rather than sub-9 px values in the core reading columns.
- Game HUD automatic detection has a persistent allow-only and exclusion process list.  It still requires confirmed PresentMon frames; exclusion takes precedence.
- Portable ZIP construction uses UTF-8 ZIP entry names so `打开说明.txt` is retained on Chinese and English Windows systems.

## Automated evidence

- 256 automated tests passed in Release configuration.
- Avalonia/Skia layout stress review completed for overview and representative pages at 1080×680 through 2560×1380, Chinese and English, including 125%, 150%, and 200% scale fixtures.
- Release validation ran `TuringInsight.Agent.exe --local --once` and received protocol 1.0 with 19 devices, 73 sensors, and 73 readings from local providers.  No simulated provider was accepted.
- Portable package: `TuringInsight-1.3.3-win-x64-portable-r81.zip`
- SHA-256: `02CF0CC0D4BFD11E0A3A765A1848AA8D6B76C43ED6EC4ED8B372E1FAB8D05279`

## Still requires physical acceptance

These are intentionally not claimed by automated/headless tests: a Win10 device, real multi-monitor/DPI behavior, sleep/resume, actual game/anti-cheat combinations, HWiNFO same-moment comparison, and a 30-minute interactive run.
