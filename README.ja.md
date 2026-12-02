[English](README.md) · [Español](README.es.md) · [日本語](README.ja.md) · [한국어](README.ko.md) · [简体中文](README.zh-CN.md) · [Français](README.fr.md)

# Udon Profiler

**VRChat UdonSharp** 向けの軽量・ゼロアロケーション（0 GC）ランタイムプロファイラーです。ワールド内オーバーレイ、Unity エディター分析ウィンドウ、C# 自動計測ツールを備えています。

重い U# スクリプトやメソッドを数秒で特定できます — Unity エディター上でも、PC / Meta Quest の VRChat 実機上でもそのまま確認可能です。

---

## 動作要件

- **Unity** `2022.3+`
- **VRChat Worlds SDK** `>= 3.7.0`（UdonSharp 同梱）

---

## インストール方法

### 方法 1：VRChat Creator Companion（VPM — 推奨）
1. **Creator Companion** を開き、**Settings** → **Packages** → **Add Repository** をクリックします。
2. 以下の URL を貼り付けます：
   ```text
   https://maudevvr.github.io/udon-profiler/index.json
   ```
3. ワールドプロジェクトの **Manage Project** から **Udon Profiler** を追加します。

### 方法 2：手動 / ローカルパッケージ
1. [GitHub Releases](https://github.com/MauDevVR/udon-profiler/releases) から最新の `.zip` をダウンロードして展開（またはリポジトリをクローン）します。
2. Unity で **Window → Package Manager** を開きます。
3. **+** → **Add package from disk...** から `package.json` を選択します。

---

## クイックスタート（4 ステップ）

1. **スクリプトを計測対象にする：** **Tools → Udon Profiler → Auto Instrumenter** を開き、対象スクリプトを選択して **Diff Preview** を確認し、**Instrument** を押します。*（バックアップは `Library/UdonProfilerBackups/` に自動保存されます。）*
2. **ワールド内パネルを追加する：** **Tools → Udon Profiler → Create World Overlay** をクリックすると、3D Canvas の生成と `UdonProfiler` の接続が自動で行われます。
3. **再生して確認する：** **Play Mode**（ClientSim）に入り、**Tools → Udon Profiler → Profiler Window** を開きます。
4. **公開前に計測コードを外す：** 重い処理を最適化したあと、ワールドをアップロードする前に Auto Instrumenter で **Remove Instrumentation** を実行します。

---

## 同梱デモ（`Basic Demo`）

自分のスクリプトを触らずにすぐ動作確認できます：

1. **Window → Package Manager** で **Udon Profiler** を選び、**Samples** 内の **Basic Demo** で **Import** を押します。
2. インポートした 3 つのスクリプト（`CrowdProximityScanner`、`AudioLightReactiveController`、`DayCycleBeacon`）のいずれかをシーン内の GameObject に追加し、`UdonProfiler`（**Tools → Udon Profiler → Create World Overlay** で生成、または手動追加）を割り当てます。
3. **Tools → Udon Profiler → Profiler Window** を開き、**Play** を押します。

以下の 3 つの実践的な VRChat 負荷がランキング表示されます：
- **`CrowdProximityScanner`（高負荷）：** 36 体エージェントの O(N²) 群衆反発シミュレーション。
- **`AudioLightReactiveController`（中負荷）：** 16 バンドのオーディオ連動バー可視化。
- **`DayCycleBeacon`（軽負荷）：** シンプルな回転ビーコン。

---

## 主な機能

| 機能 | 内容 |
| --- | --- |
| **Auto Instrumenter** | Roslyn AST による自動計測（あらゆる `return` 構文に対応）、`Skip trivial (<= 2 stmts)` フィルター、**Diff Preview**、自動バックアップ＆復元、1 クリック解除。 |
| **World Space Overlay** | ワールド内でリアルタイムに **Top 10** を表示（フレーム予算 `%`、実測オーバーヘッド `~µs`、スパイク数、**Pause / Reset** ボタン）。TextMeshPro 不要で PC / Quest 両対応。 |
| **Editor Window（6 種類のグラフ）** | ライブ更新（`~10 Hz`）、`PC 90Hz` / `Quest 72Hz` 予算切替、`Group by Script`、`Hide 0 calls`、検索、**Spikes** 一覧、**CSV / JSON** エクスポート。 |
| **6 つのグラフタブ** | **Timeline**（180 フレーム＋移動平均）、**Flamegraph**（親子 Call Tree：Total / Self ms）、**Breakdown**（100% 構成比）、**Histogram**（Min/P50/P95/P99/Max）、**Hotspots**（呼出回数 vs 平均 ms）、**Network**（PC vs Quest 比較）。 |
| **Network Reporter（任意）** | **Tools → Udon Profiler → Create Network Reporter**（`enableSync` 有効時のみ `~28 bytes/s`）で同インスタンス内の他プレイヤーと負荷を比較。 |

### 手動 API（任意）

特定の処理だけ計測したい場合は `UdonProfiler` を参照して囲みます：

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
        // ... 計測したい処理 ...
        if (profiler != null) profiler.EndSample(sampleId);
    }
}
```

---

## オーバーヘッドについて（重要）

- **UdonBehaviour 間呼び出しのコスト：** `BeginSample` / `EndSample` は別 Behaviour への呼び出しを伴います。起動時に 64 回のキャリブレーションを行い、ヘッダーに `~µs` として表示します。
- **Flamegraph 設定：** `enableFlamegraph` は親子呼び出しツリー用に初期状態で有効ですが、呼び出しごとにわずかな記録コストがかかります。不要な場合は `UdonProfiler` の Inspector でオフにできます。
- **ネットワーク同期：** `NetworkProfilerReporter` は配置して `enableSync` をオンにした場合のみ動作します（`~28 bytes/s`）。公開前に無効化または削除してください。
- **運用の鉄則：** 本番ビルド前には必ず **Remove Instrumentation** を実行し、公開ワールドのオーバーヘッドを **ゼロ** にしてください。

---

## 制限事項

- **固定容量（毎フレーム 0 GC）：** 最大 `256` サンプル、`32` スパイク履歴、1 フレームあたり `128` Flamegraph スパン、呼び出し深度 `16` まで対応。
- **UdonSharp 専用：** 計測対象は計測コードを挿入した U# スクリプトのみです。Unity の描画・物理・シェーダーや未計測の SDK スクリプトは対象外です。
- **軽量ゲッターの偏り：** 1 行の小さな関数を毎フレーム何百回も計測すると Udon 呼び出しコストが強調されます。**Skip trivial (<= 2 stmts)** をオンのまま使うのがおすすめです。

---

## Unity Editor / ClientSim vs PC VRChat vs Meta Quest

Unity エディター上の計測時間は、実際の VRChat クライアントと **1:1 では一致しません**：

| 環境 | フレーム予算 | 計測値が異なる理由 |
| --- | --- | --- |
| **Unity Editor (ClientSim)** | 目安 (`11.11 ms`) | エディター UI やシミュレーション処理が載るため、実ビルドより遅く不安定になりがちです。 |
| **PC VRChat クライアント** | **90 Hz (`11.11 ms`)** | エディターの負荷なしでデスクトップ CPU 上の Udon VM が直接動作します。 |
| **Meta Quest 単体** | **72 Hz (`13.89 ms`)** | モバイル ARM CPU 上で動作するため、Udon VM の呼び出しコストや重いループの影響が PC より顕著に出ます。 |

**おすすめの進め方：** Editor / ClientSim で **どのスクリプトが重いか** を素早く特定し、実際のミリ秒数は **PC / Quest 実機上の World Space Overlay** で最終確認してください。

---

## サポート・不具合報告・改善提案

バグ報告、質問、改善アイデアがあればお気軽にご連絡ください：

- **Discord：** **`.mauwii.`** までメッセージ
- **GitHub：** [Issue](https://github.com/MauDevVR/udon-profiler/issues) を作成、または [Pull Request](https://github.com/MauDevVR/udon-profiler/pulls) を送信

---

## ライセンス

[MIT License](LICENSE) のもとで公開されています。
