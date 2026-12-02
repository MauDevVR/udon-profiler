[English](README.md) · [Español](README.es.md) · [日本語](README.ja.md) · [한국어](README.ko.md) · [简体中文](README.zh-CN.md) · [Français](README.fr.md)

# Udon Profiler

**VRChat UdonSharp** 월드를 위한 가볍고 프레임당 메모리 할당이 없는(0 GC) 런타임 프로파일러입니다. 월드 내 오버레이, Unity 에디터 분석 창, C# 자동 계측 도구를 제공합니다.

어떤 U# 스크립트와 메서드가 프레임을 많이 쓰는지 Unity 에디터는 물론 PC 및 Meta Quest VRChat 실기에서도 몇 초 만에 찾아낼 수 있습니다.

---

## 요구 사항

- **Unity** `2022.3+`
- **VRChat Worlds SDK** `>= 3.7.0` (UdonSharp 포함)

---

## 설치 방법

### 방법 1: VRChat Creator Companion (VPM — 권장)
1. **Creator Companion** → **Settings** → **Packages** → **Add Repository**로 이동합니다.
2. 아래 URL을 붙여넣습니다:
   ```text
   https://maudevvr.github.io/udon-profiler/index.json
   ```
3. 월드 프로젝트의 **Manage Project**에서 **Udon Profiler**를 추가합니다.

### 방법 2: 수동 / 로컬 설치
1. [GitHub Releases](https://github.com/MauDevVR/udon-profiler/releases)에서 최신 `.zip`을 받아 압축을 풀거나 저장소를 클론합니다.
2. Unity에서 **Window → Package Manager**를 엽니다.
3. **+** → **Add package from disk...**를 눌러 `package.json`을 선택합니다.

---

## 빠른 시작 (4단계)

1. **스크립트 계측하기:** **Tools → Udon Profiler → Auto Instrumenter**를 열고, 측정할 스크립트를 선택한 뒤 **Diff Preview** 확인 후 **Instrument**를 클릭합니다. *(원본 백업은 `Library/UdonProfilerBackups/`에 자동 저장됩니다.)*
2. **월드 오버레이 추가하기:** **Tools → Udon Profiler → Create World Overlay**를 클릭하면 3D 캔버스 생성 및 `UdonProfiler` 연결이 자동으로 완료됩니다.
3. **Play 실행:** **Play Mode** (ClientSim)에 들어가고 **Tools → Udon Profiler → Profiler Window**를 엽니다.
4. **월드 업로드 전 정리:** 무거운 메서드를 최적화한 뒤, 월드 업로드 전에 Auto Instrumenter에서 **Remove Instrumentation**을 실행합니다.

---

## 기본 제공 데모 (`Basic Demo`)

내 스크립트를 건드리지 않고 바로 동작을 확인해 볼 수 있습니다:

1. **Window → Package Manager**에서 **Udon Profiler**를 선택하고 **Samples** → **Basic Demo** 옆의 **Import**를 누릅니다.
2. 가져온 3개 스크립트(`CrowdProximityScanner`, `AudioLightReactiveController`, `DayCycleBeacon`) 중 원하는 것을 씬의 GameObject에 추가하고 `UdonProfiler`(**Tools → Udon Profiler → Create World Overlay**로 생성하거나 직접 추가)를 연결합니다.
3. **Tools → Udon Profiler → Profiler Window**를 열고 **Play**를 누릅니다.

실제 VRChat 환경과 비슷한 3가지 부하가 실시간 순위로 표시됩니다:
- **`CrowdProximityScanner` (높은 부하):** 36개 에이전트 간 O(N²) 군집 밀어내기 시뮬레이션.
- **`AudioLightReactiveController` (중간 부하):** 16밴드 하모닉 오디오 비주얼라이저.
- **`DayCycleBeacon` (낮은 부하):** 단순 회전 비콘.

---

## 주요 기능 한눈에 보기

| 도구 | 설명 |
| --- | --- |
| **Auto Instrumenter** | 모든 `return` 형태를 지원하는 Roslyn AST 계측, `Skip trivial (<= 2 stmts)` 스마트 필터, **Diff Preview**, 자동 백업/복원, 1클릭 제거. |
| **World Space Overlay** | 월드 안에서 실시간 **Top 10** 메서드, 프레임 예산 `%`, 보정된 오버헤드 `~µs`, 스파이크 수, **Pause / Reset** 버튼을 표시합니다. TextMeshPro 없이 PC와 Quest 모두 작동합니다. |
| **Editor Window (그래프 6종)** | 실시간 수집(`~10 Hz`), `PC 90Hz` / `Quest 72Hz` 기준 전환, `Group by Script`, `Hide 0 calls`, 검색, 접이식 **Spikes** 로그, **CSV / JSON** 내보내기. |
| **6가지 인터랙티브 그래프** | **Timeline** (180프레임 + 이동 평균), **Flamegraph** (부모-자식 Call Tree: Total vs Self ms), **Breakdown** (100% 비율), **Histogram** (Min/P50/P95/P99/Max), **Hotspots** (호출 수 vs 평균 ms), **Network** (PC vs Quest 비교). |
| **Network Reporter (선택 사항)** | **Tools → Udon Profiler → Create Network Reporter** (`enableSync` 수동 활성화, `~28 bytes/s`)로 같은 인스턴스 내 다른 플레이어와 성능을 비교합니다. |

### 수동 API (선택 사항)

원하는 구간만 직접 측정하려면 `UdonProfiler`를 연결해 감싸 주세요:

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
        // ... 측정할 코드 ...
        if (profiler != null) profiler.EndSample(sampleId);
    }
}
```

---

## 프로파일러 오버헤드 (중요)

- **UdonBehaviour 간 호출 비용:** `BeginSample` / `EndSample`은 스크립트 간 호출을 발생시킵니다. 시작 시 64회 보정을 거쳐 헤더에 기본 바닥 비용을 `~µs`로 표시합니다.
- **Flamegraph 옵션:** `enableFlamegraph`는 부모-자식 호출 트리 표시를 위해 기본 활성화되어 있으며, 호출마다 약간의 스택 기록 비용이 추가됩니다. 평면 시간만 필요하면 `UdonProfiler` 인스펙터에서 끌 수 있습니다.
- **네트워크 동기화:** `NetworkProfilerReporter`는 배치 후 `enableSync`를 켠 경우에만 동작합니다(`~28 bytes/s`). 배포 전에는 끄거나 삭제하세요.
- **핵심 원칙:** 최종 월드 업로드 전에는 반드시 **Remove Instrumentation**을 실행해 배포 월드의 오버헤드를 **0**으로 유지하세요.

---

## 제한 사항

- **고정 용량 (프레임당 0 GC):** 고유 샘플 최대 `256`개, 최근 스파이크 `32`개, 프레임당 Flamegraph 스팬 `128`개, 호출 깊이 `16`단계까지 미리 할당됩니다.
- **UdonSharp 전용:** 계측된 U# 스크립트만 측정하며 Unity 렌더링, 물리, 셰이더 또는 미계측 SDK 스크립트는 측정하지 않습니다.
- **짧은 게터(getter) 왜곡:** 프레임당 수백 번 호출되는 1줄짜리 함수를 계측하면 실제 로직보다 Udon 호출 오버헤드가 커 보일 수 있습니다. **Skip trivial (<= 2 stmts)** 옵션을 켜 두는 것을 권장합니다.

---

## Unity Editor / ClientSim vs PC VRChat vs Meta Quest

Unity 에디터에서 측정한 ms 수치는 실제 VRChat 클라이언트와 **1:1로 같지 않습니다**:

| 환경 | 프레임 예산 | 차이가 나는 이유 |
| --- | --- | --- |
| **Unity Editor (ClientSim)** | 참고용 (`11.11 ms`) | 에디터 UI 및 시뮬레이션 오버헤드가 포함되어 실제 빌드보다 느리거나 변동이 클 수 있습니다. |
| **PC VRChat 클라이언트** | **90 Hz (`11.11 ms`)** | 에디터 오버헤드 없이 데스크톱 CPU에서 Udon VM이 네이티브로 실행됩니다. |
| **Meta Quest 단독 실행** | **72 Hz (`13.89 ms`)** | 모바일 ARM CPU에서 실행되므로 Udon VM 호출 비용과 무거운 루프 부담이 PC보다 훨씬 크게 나타납니다. |

**추천 워크플로우:** Editor / ClientSim으로 **어떤** 스크립트와 메서드가 가장 무거운지 빠르게 찾은 뒤, **PC 및 Quest 실기에서 World Space Overlay**로 실제 ms를 검증하세요.

---

## 지원, 버그 제보 및 개선 제안

버그를 발견했거나 궁금한 점, 개선 아이디어가 있다면 언제든 연락해 주세요:

- **Discord:** **`.mauwii.`** 에게 메시지 보내기
- **GitHub:** [Issue](https://github.com/MauDevVR/udon-profiler/issues) 등록 또는 [Pull Request](https://github.com/MauDevVR/udon-profiler/pulls) 제출

---

## 라이선스

[MIT License](LICENSE)로 배포됩니다.
