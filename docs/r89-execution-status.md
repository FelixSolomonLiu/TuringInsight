# TuringInsight 1.3.3 r89 — telemetry alignment status

## Implemented

- Runtime CPU utilization now prefers Windows `Processor Information(_Total) / % Processor Utility`, the modern Task Manager utilization definition. `GetSystemTimes` remains only a disclosed fallback when that counter is unavailable.
- The CPU descriptor supports the real utility range through 200 percent. The dashboard gauge remains visually bounded at 100 percent while the numeric reading remains unmodified.
- PresentMon now retains both display tracking and presented-frame fallback. It no longer excludes dropped frames before CSV aggregation, so a low-FPS title cannot become blank solely because its events were filtered out.
- Game HUD hardware fields use one fast presentation cadence rather than different fast/medium/slow schedules, reducing cross-field timestamp skew in a single line.
- The portable build is run under PowerShell 7 so Chinese filenames are read as UTF-8. The root cause of the incomplete r87/r88 folders was the Windows PowerShell encoding path, not the application payload.

## Automated evidence

- 265 application/UI tests passed.
- Avalonia layout audit passed 10 overview cases, 70 full-page cases, and the Chinese/English quick-overview cases.
- Added regression coverage for CPU processor-utility preference and for PresentMon display-frame priority with presented-frame fallback.

## Not claimed

- This change does not claim that every external overlay will show identical values. CPU busy time, processor utility, GPU engine utilization, GPU vendor utilization, committed memory and physical-memory load are different measurements, and their sampling windows can differ.
- The currently running r85 application and the active game were not restarted, focused, resized, clicked or closed. r89 must be launched separately for a same-game, same-moment verification.
