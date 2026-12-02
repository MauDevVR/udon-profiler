[English](README.md) · [Español](README.es.md) · [日本語](README.ja.md) · [한국어](README.ko.md) · [简体中文](README.zh-CN.md) · [Français](README.fr.md)

# Udon Profiler

一个专为 **VRChat UdonSharp** 打造的轻量级、每帧零内存分配（0 GC）运行时性能分析器，集成世界内 3D 面板、Unity 编辑器图表窗口以及 C# 自动插桩工具。

只需几秒钟，即可找出最耗时的 U# 脚本与方法——无论是在 Unity 编辑器中，还是在 PC 和 Meta Quest 的 VRChat 实机环境中。

---

## 环境要求

- **Unity** `2022.3+`
- **VRChat Worlds SDK** `>= 3.7.0`（含 UdonSharp）

---

## 安装方式

### 方式一：VRChat Creator Companion（VPM — 推荐）
1. 打开 **Creator Companion** → **Settings** → **Packages** → **Add Repository**。
2. 粘贴以下仓库地址：
   ```text
   https://maudevvr.github.io/udon-profiler/index.json
   ```
3. 进入你的世界项目 → **Manage Project** → 添加 **Udon Profiler**。

### 方式二：手动 / 本地导入
1. 从 [GitHub Releases](https://github.com/MauDevVR/udon-profiler/releases) 下载最新 `.zip` 并解压（或直接克隆本仓库）。
2. 在 Unity 中打开 **Window → Package Manager**。
3. 点击左上角 **+** → **Add package from disk...** 并选择 `package.json`。

---

## 快速上手（4 步）

1. **为脚本添加采样：** 打开 **Tools → Udon Profiler → Auto Instrumenter**，勾选需要测试的脚本，点击 **Diff Preview** 确认改动后点击 **Instrument**。*（原文件会自动备份在 `Library/UdonProfilerBackups/`。）*
2. **创建世界内面板：** 点击 **Tools → Udon Profiler → Create World Overlay**，会自动生成 3D 画布并绑定 `UdonProfiler`。
3. **运行查看数据：** 进入 **Play Mode**（ClientSim），打开 **Tools → Udon Profiler → Profiler Window**。
4. **发布前移除采样：** 优化最耗时的方法后，在上传世界之前使用 Auto Instrumenter 的 **Remove Instrumentation** 还原代码。

---

## 内置示例（`Basic Demo`）

不想改动自己的脚本，想立刻体验效果？

1. 打开 **Window → Package Manager**，选中 **Udon Profiler**，展开 **Samples** 并点击 **Basic Demo** 右侧的 **Import**。
2. 将导入的 3 个脚本（`CrowdProximityScanner`、`AudioLightReactiveController`、`DayCycleBeacon`）中的任意一个添加到场景中的 GameObject，并绑定 `UdonProfiler`（可通过 **Tools → Udon Profiler → Create World Overlay** 创建或手动添加）。
3. 打开 **Tools → Udon Profiler → Profiler Window** 并点击 **Play**。

你将看到三个贴近真实 VRChat 世界的负载实时排行：
- **`CrowdProximityScanner`（重负载）：** 36 个实体的 O(N²) 群体排斥模拟。
- **`AudioLightReactiveController`（中等负载）：** 16 频段谐波音频柱状可视化。
- **`DayCycleBeacon`（轻负载）：** 简单的旋转环境信标。

---

## 功能一览

| 模块 | 说明 |
| --- | --- |
| **Auto Instrumenter** | 基于 Roslyn AST 自动插桩，支持所有 `return` 写法、内置 `Skip trivial (<= 2 stmts)` 过滤、**Diff Preview**、自动备份恢复与一键卸载。 |
| **World Space Overlay** | 在世界内实时显示 **Top 10** 耗时方法、帧预算占比 `%`、校准后的基础开销 `~µs`、卡顿峰值次数及 **Pause / Reset** 按钮。无需 TextMeshPro，PC 与 Quest 通用。 |
| **Editor Window（6 种图表）** | 实时轮询（`~10 Hz`）、`PC 90Hz` / `Quest 72Hz` 预算切换、`Group by Script`、`Hide 0 calls`、搜索框、可折叠 **Spikes** 面板以及 **CSV / JSON** 导出。 |
| **6 个交互式图表** | **Timeline**（180 帧曲线 + 移动平均）、**Flamegraph**（父子调用树 Total vs Self ms）、**Breakdown**（100% 占比条）、**Histogram**（Min/P50/P95/P99/Max）、**Hotspots**（每帧调用数 vs 平均耗时）、**Network**（PC 与 Quest 玩家对比）。 |
| **Network Reporter（可选）** | **Tools → Udon Profiler → Create Network Reporter**（需手动开启 `enableSync`，约 `28 bytes/s`），用于对比同一房间内不同玩家的耗时表现。 |

### 手动 API（可选）

如果只想测量某一段特定逻辑，可引用 `UdonProfiler` 并包裹代码：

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
        // ... 你的代码 ...
        if (profiler != null) profiler.EndSample(sampleId);
    }
}
```

---

## 性能开销说明（重要）

- **跨 UdonBehaviour 调用成本：** 每次 `BeginSample` / `EndSample` 都会触发跨脚本调用。启动时会自动校准 64 次空调用耗时，并在面板顶部显示为 `~µs`。
- **Flamegraph 开关：** `enableFlamegraph` 默认开启以生成父子调用树，这会带来少许调用栈记录开销；如果只需要平铺统计，可在 `UdonProfiler` 的 Inspector 中关闭它。
- **网络同步：** `NetworkProfilerReporter` 仅在添加到场景并启用 `enableSync` 时才产生流量（约 `28 bytes/s`）。打包发布前请关闭或删除。
- **最佳实践：** 上传正式版世界前务必点击 **Remove Instrumentation**，确保线上玩家承受 **零** 额外开销。

---

## 已知限制

- **固定容量上限（每帧 0 GC）：** 预分配最多 `256` 个独立采样点、`32` 条近期峰值记录、每帧 `128` 个 Flamegraph 片段以及最大 `16` 层调用深度。
- **仅限 UdonSharp 脚本：** 只统计已插桩的 U# 脚本耗时，不包含 Unity 渲染、物理、Shader 或未插桩的 SDK 脚本。
- **极短 getter 的放大效应：** 若为每帧调用数百次的单行 getter 插桩，Udon 调用本身的耗时占比会显得偏高，建议保持开启 **Skip trivial (<= 2 stmts)**。

---

## Unity Editor / ClientSim vs PC VRChat vs Meta Quest

Unity 编辑器中的毫秒数**并不等于**真实 VRChat 客户端的耗时：

| 运行环境 | 帧时间预算 | 数值存在差异的原因 |
| --- | --- | --- |
| **Unity Editor (ClientSim)** | 参考值 (`11.11 ms`) | 运行在编辑器内部，带有界面与模拟层额外开销，通常比实机更慢或波动更大。 |
| **PC VRChat 客户端** | **90 Hz (`11.11 ms`)** | 在桌面 CPU 上原生运行 Udon VM，无编辑器开销。 |
| **Meta Quest 一体机** | **72 Hz (`13.89 ms`)** | 运行在移动端 ARM CPU 上，Udon VM 的调用开销和复杂循环耗时明显高于 PC。 |

**推荐工作流：** 先在 Editor / ClientSim 中快速定位**哪些**脚本最重，再使用 **World Space Overlay** 在 **PC 和 Quest 实机** 中验证最终毫秒数。

---

## 支持、问题反馈与改进建议

遇到 Bug、有使用疑问，或有任何改进想法？欢迎随时联系：

- **Discord：** 私信 **`.mauwii.`**
- **GitHub：** 提交 [Issue](https://github.com/MauDevVR/udon-profiler/issues) 或发起 [Pull Request](https://github.com/MauDevVR/udon-profiler/pulls)

---

## 开源协议

基于 [MIT License](LICENSE) 开源。
