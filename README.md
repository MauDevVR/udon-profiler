[English](README.md) · [Español](README.es.md) · [日本語](README.ja.md) · [한국어](README.ko.md) · [简体中文](README.zh-CN.md) · [Français](README.fr.md)

# Udon Profiler

A lightweight, zero-allocation runtime profiler, in-world VR overlay, Editor analytics window, and automatic C# instrumenter for **VRChat UdonSharp** worlds.

Find out which U# scripts and methods eat your frame time in seconds — right inside Unity or live in VRChat on PC and Meta Quest.

---

## Requirements

- **Unity** `2022.3+`
- **VRChat Worlds SDK** `>= 3.7.0` (with UdonSharp included)

---

## Installation

### Option 1: VRChat Creator Companion (VPM — Recommended)
1. Open **Creator Companion** → **Settings** → **Packages** → **Add Repository**.
2. Paste this URL:
   ```text
   https://maudevvr.github.io/udon-profiler/index.json
   ```
3. Go to your World project → **Manage Project** → add **Udon Profiler**.

### Option 2: Manual / Local Package
1. Download the latest `.zip` from [GitHub Releases](https://github.com/MauDevVR/udon-profiler/releases) and extract it, **or** clone this repository.
2. In Unity, open **Window → Package Manager**.
3. Click **+** → **Add package from disk...** and select `package.json`.

---

## Quick Start (4 Steps)

1. **Instrument your scripts:** Open **Tools → Udon Profiler → Auto Instrumenter**, pick the scripts you want to measure, check **Diff Preview**, and click **Instrument**. *(Backups are saved automatically in `Library/UdonProfilerBackups/`.)*
2. **Add the in-world panel:** Click **Tools → Udon Profiler → Create World Overlay**. It spawns the canvas and connects `UdonProfiler` automatically.
3. **Press Play:** Enter **Play Mode** (ClientSim) and open **Tools → Udon Profiler → Profiler Window**.
4. **Clean up before publishing:** Optimize your slowest methods, then click **Remove Instrumentation** in the Auto Instrumenter before uploading your world.

---

## Built-In Demo (`Basic Demo`)

Want to see it working right away without touching your own scripts?

1. Open **Window → Package Manager**, select **Udon Profiler**, expand **Samples**, and click **Import** on **Basic Demo**.
2. Add any of the 3 imported scripts (`CrowdProximityScanner`, `AudioLightReactiveController`, `DayCycleBeacon`) to a GameObject in your scene and assign `UdonProfiler` (created via **Tools → Udon Profiler → Create World Overlay** or added manually).
3. Open **Tools → Udon Profiler → Profiler Window** and press **Play**.

You will see three realistic VRChat workloads ranked in real time:
- **`CrowdProximityScanner` (Heavy):** O(N²) 36-agent flock repulsion simulation.
- **`AudioLightReactiveController` (Medium):** 16-band harmonic audio bar visualizer.
- **`DayCycleBeacon` (Light):** Simple ambient rotating beacon.

---

## Features at a Glance

| Tool | What it does |
| --- | --- |
| **Auto Instrumenter** | Roslyn AST instrumentation supporting all `return` forms, `Skip trivial (<= 2 stmts)` smart filter, **Diff Preview**, automatic backups & restore, and 1-click removal. |
| **World Space Overlay** | Shows live **Top 10** methods in-world with `%` of frame budget, calibrated `~µs` overhead, spike counter, and **Pause / Reset** buttons. Works on PC and Quest with zero TextMeshPro setup. |
| **Editor Window (6 Graphs)** | Live Play Mode polling (`~10 Hz`), `PC 90Hz` / `Quest 72Hz` budget toggle, `Group by Script`, `Hide 0 calls`, search, collapsible **Spikes** log, and **CSV / JSON** export. |
| **6 Interactive Graphs** | **Timeline** (180 frames + moving avg), **Flamegraph** (parent-child Call Tree with Total vs Self ms), **Breakdown** (100% share), **Histogram** (Min/P50/P95/P99/Max), **Hotspots** (calls/f vs avg ms), **Network** (PC vs Quest players). |
| **Network Reporter (Optional)** | **Tools → Udon Profiler → Create Network Reporter** (`enableSync` opt-in, `~28 bytes/s`) to compare timings across players in the same VRChat instance. |

### Manual API (Optional)

Prefer measuring a specific code block yourself? Add a `UdonProfiler` reference and wrap any section:

```csharp
using MauDevVR.UdonProfiler;

public class MyScript : UdonSharp.UdonSharpBehaviour
{
    public UdonProfiler profiler;
    public int sampleId = 0;

    void Start() { if (profiler != null) profiler.RegisterSample(sampleId, "MyScript.Update"); }
    void Update()
    {
        if (profiler != null) profiler.BeginSample(sampleId);
        // ... your code ...
        if (profiler != null) profiler.EndSample(sampleId);
    }
}
```

---

## Profiler Overhead (Important)

- **Cross-behaviour cost:** Each `BeginSample` / `EndSample` calls across UdonBehaviours. At startup, the profiler runs a 64-iteration calibration and shows the measured floor as `~µs` in the header.
- **Flamegraph toggle:** `enableFlamegraph` is enabled by default for parent-child call trees and adds a small per-call stack cost. You can disable it in the `UdonProfiler` Inspector whenever you only need flat timings.
- **Network sync:** `NetworkProfilerReporter` only runs if you add it and enable `enableSync` (`~28 bytes/s` manual sync). Disable or delete it before publishing your world.
- **Golden rule:** Always run **Remove Instrumentation** before your final VRChat build so shipped worlds pay **zero** profiler overhead.

---

## Limitations

- **Fixed capacities (0 GC per frame):** Pre-allocates up to `256` unique samples, `32` recent spikes, `128` flamegraph spans per frame, and max call depth `16`.
- **UdonSharp only:** Measures instrumented UdonSharp scripts; it does not measure Unity rendering, physics, shaders, or uninstrumented SDK scripts.
- **Tiny getter skew:** Instrumenting 1-line getters called hundreds of times per frame makes Udon call overhead look bigger than the actual logic. Keep **Skip trivial (<= 2 stmts)** checked.

---

## Editor / ClientSim vs PC VRChat vs Meta Quest

Timings in the Unity Editor are **not** 1:1 with live VRChat clients:

| Environment | Budget Target | Why timings differ |
| --- | --- | --- |
| **Unity Editor (ClientSim)** | Reference (`11.11 ms`) | Runs inside the Editor with Editor/simulation overhead; frame timings are usually slower or noisier than a standalone build. |
| **PC VRChat Client** | **90 Hz (`11.11 ms`)** | Runs Udon VM natively on your desktop CPU without Editor overhead. |
| **Meta Quest Standalone** | **72 Hz (`13.89 ms`)** | Runs on a mobile ARM CPU where Udon VM call overhead and tight loops cost noticeably more than on PC. |

**Best workflow:** Use Editor / ClientSim to quickly find **which** scripts and methods are heaviest, then verify real millisecond cost on **PC and Quest** using the **World Space Overlay**.

---

## Support, Issues & Improvements

Found a bug, confused by something, or have an idea to make Udon Profiler better?

- **Discord:** Message **`.mauwii.`**
- **GitHub:** Open an [Issue](https://github.com/MauDevVR/udon-profiler/issues) or submit a [Pull Request](https://github.com/MauDevVR/udon-profiler/pulls)

---

## License

Released under the [MIT License](LICENSE).
