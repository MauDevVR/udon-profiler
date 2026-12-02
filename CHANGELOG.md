# Changelog

All notable changes to **Udon Profiler** will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [0.1.0] - 2026-12-02

### Added
- **Runtime Profiler (`UdonProfiler.cs`)**: Zero-allocation UdonSharp profiler using fixed-size arrays (`256` samples, `32` spikes, `128` flamegraph events, depth `16`), continuous `Stopwatch.ElapsedTicks` timing, automatic 64-iteration overhead floor calibration (`~µs`), spike ring buffer, and opt-in parent-child Flamegraph call-stack recording.
- **World Space Overlay (`ProfilerOverlay.cs`, `OverlayBuilder.cs`)**: In-world Top 10 display with PC/Quest frame budget percentages, calibrated overhead display, spike count, Pause/Reset UI buttons, and automatic canvas truncation protection without TextMeshPro dependencies.
- **Editor Window (`ProfilerWindow.cs`)**: Live Play Mode polling (`~10 Hz`), retained snapshots on Play Mode exit, `PC 90Hz` / `Quest 72Hz` budget toggle, `Group by Script`, `Hide 0 calls`, search filter, collapsible Spikes panel, CSV & JSON export, and 6 interactive graphs:
  - `Timeline` (180 frames + 15-frame moving average + budget reference lines)
  - `Flamegraph` (stacked call spans + interactive parent-child Call Tree with Total vs Self ms)
  - `Breakdown` (100% stacked bar + ranked percentage share)
  - `Histogram` (7 latency buckets + Min / P50 / P95 / P99 / Max percentiles)
  - `Hotspots` (2D scatter of calls/frame vs avg ms/call)
  - `Network` (multi-player PC vs Quest comparison)
- **Roslyn Auto Instrumenter (`Instrumenter.cs`)**: Automatic AST instrumentation handling all return forms (`return;`, unbraced `if`, `return expr;`, `switch`, expression bodies `=>`, implicit void ends), smart filter `Skip trivial (<= 2 stmts)`, color-coded Diff Preview, automatic backups in `Library/UdonProfilerBackups/`, 1-click removal, scene auto-wiring, and built-in self-check.
- **Opt-In Network Reporter (`NetworkProfilerReporter.cs`)**: Lightweight manual sync (`~28 bytes/s`) to compare PC and Quest timings across players in the same instance.
- **Basic Demo Sample (`Samples~/BasicDemo`)**: 3 optional reference VRChat scripts (`CrowdProximityScanner` heavy O(N²), `AudioLightReactiveController` medium 16-band, `DayCycleBeacon` light).
