[English](README.md) · [Español](README.es.md) · [日本語](README.ja.md) · [한국어](README.ko.md) · [简体中文](README.zh-CN.md) · [Français](README.fr.md)

# Udon Profiler

Un profiler ligero y sin asignaciones por frame (0 GC) para **VRChat UdonSharp**, con overlay 3D dentro del mundo, ventana de gráficas en Unity Editor e instrumentación automática de scripts C#.

Descubre en segundos qué scripts y métodos U# están consumiendo más tiempo — tanto en Unity como en vivo dentro de VRChat en PC y Meta Quest.

---

## Requisitos

- **Unity** `2022.3+`
- **VRChat Worlds SDK** `>= 3.7.0` (con UdonSharp incluido)

---

## Instalación

### Opción 1: VRChat Creator Companion (VPM — Recomendado)
1. Abre **Creator Companion** → **Settings** → **Packages** → **Add Repository**.
2. Pega esta URL:
   ```text
   https://maudevvr.github.io/udon-profiler/index.json
   ```
3. Entra a tu proyecto de mundo → **Manage Project** → agrega **Udon Profiler**.

### Opción 2: Instalación manual / local
1. Descarga el último `.zip` desde [GitHub Releases](https://github.com/MauDevVR/udon-profiler/releases) y descomprímelo, **o** clona este repositorio.
2. En Unity, abre **Window → Package Manager**.
3. Haz clic en **+** → **Add package from disk...** y selecciona `package.json`.

---

## Inicio Rápido (4 Pasos)

1. **Instrumenta tus scripts:** Abre **Tools → Udon Profiler → Auto Instrumenter**, elige los scripts a medir, revisa el **Diff Preview** y pulsa **Instrument**. *(Los respaldos se guardan automáticamente en `Library/UdonProfilerBackups/`.)*
2. **Agrega el panel en el mundo:** Haz clic en **Tools → Udon Profiler → Create World Overlay**. Crea el canvas 3D y conecta `UdonProfiler` automáticamente.
3. **Dale a Play:** Entra en **Play Mode** (ClientSim) y abre **Tools → Udon Profiler → Profiler Window**.
4. **Limpia antes de publicar:** Optimiza tus métodos más pesados y pulsa **Remove Instrumentation** en el Auto Instrumenter antes de subir tu mundo.

---

## Demo Incluida (`Basic Demo`)

¿Quieres probarlo al instante sin tocar tus propios scripts?

1. Abre **Window → Package Manager**, selecciona **Udon Profiler**, despliega **Samples** y pulsa **Import** en **Basic Demo**.
2. Agrega cualquiera de los 3 scripts importados (`CrowdProximityScanner`, `AudioLightReactiveController`, `DayCycleBeacon`) a un GameObject de tu escena y asígnale `UdonProfiler` (creado con **Tools → Udon Profiler → Create World Overlay** o añadido manualmente).
3. Abre **Tools → Udon Profiler → Profiler Window** y dale a **Play**.

Verás tres cargas realistas de VRChat ordenadas en tiempo real:
- **`CrowdProximityScanner` (Pesado):** Simulación de repulsión entre 36 agentes O(N²).
- **`AudioLightReactiveController` (Medio):** Visualizador armónico de audio de 16 bandas.
- **`DayCycleBeacon` (Ligero):** Baliza ambiental giratoria sencilla.

---

## Resumen de Funciones

| Herramienta | Qué hace |
| --- | --- |
| **Auto Instrumenter** | Instrumentación Roslyn AST compatible con todos los `return`, filtro `Skip trivial (<= 2 stmts)`, **Diff Preview**, respaldos automáticos y limpieza en 1 clic. |
| **World Space Overlay** | Muestra el **Top 10** en vivo dentro del mundo con `%` del presupuesto, overhead calibrado `~µs`, spikes y botones **Pause / Reset**. Funciona en PC y Quest sin TextMeshPro. |
| **Editor Window (6 Gráficas)** | Lectura en vivo (`~10 Hz`), selector `PC 90Hz` / `Quest 72Hz`, `Group by Script`, `Hide 0 calls`, buscador, panel de **Spikes** y exportación **CSV / JSON**. |
| **6 Gráficas Interactivas** | **Timeline** (180 frames + promedio móvil), **Flamegraph** (árbol padre-hijo Total vs Self ms), **Breakdown** (barra 100%), **Histogram** (Min/P50/P95/P99/Max), **Hotspots** (llamadas/frame vs ms), **Network** (PC vs Quest). |
| **Network Reporter (Opcional)** | **Tools → Udon Profiler → Create Network Reporter** (`enableSync` opt-in, `~28 bytes/s`) para comparar tiempos entre jugadores de la misma instancia. |

### API Manual (Opcional)

¿Prefieres medir solo un bloque concreto? Referencia `UdonProfiler` y envuelve tu código:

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
        // ... tu código ...
        if (profiler != null) profiler.EndSample(sampleId);
    }
}
```

---

## Overhead del Profiler (Importante)

- **Costo entre UdonBehaviours:** Cada `BeginSample` / `EndSample` cruza de script en Udon. Al iniciar, el profiler calibra 64 iteraciones y muestra ese piso en el encabezado como `~µs`.
- **Opción de Flamegraph:** `enableFlamegraph` viene activo por defecto para armar el árbol padre-hijo y añade un pequeño costo por llamada. Puedes desactivarlo en el Inspector de `UdonProfiler` si solo quieres tiempos planos.
- **Sincronización de red:** `NetworkProfilerReporter` solo actúa si lo agregas y activas `enableSync` (`~28 bytes/s`). Desactívalo o bórralo antes de publicar.
- **Regla de oro:** Ejecuta siempre **Remove Instrumentation** antes de compilar la versión final de tu mundo para tener **cero** overhead en producción.

---

## Limitaciones

- **Capacidades fijas (0 GC por frame):** Arreglos preasignados para hasta `256` métodos únicos, `32` spikes recientes, `128` spans de flamegraph por frame y profundidad máxima `16`.
- **Solo scripts UdonSharp:** Mide código U# instrumentado; no mide renderizado de Unity, físicas, shaders ni scripts del SDK sin instrumentar.
- **Sesgo en getters pequeños:** Instrumentar métodos de 1 línea llamados cientos de veces por frame infla la proporción del overhead frente a la lógica real. Mantén activo **Skip trivial (<= 2 stmts)**.

---

## Unity Editor / ClientSim vs PC VRChat vs Meta Quest

Los milisegundos en Unity Editor **no** son iguales a los de VRChat real:

| Entorno | Presupuesto | Por qué cambian los tiempos |
| --- | --- | --- |
| **Unity Editor (ClientSim)** | Referencia (`11.11 ms`) | Corre dentro del Editor con carga extra de interfaz y simulación; suele ser más lento o variable que un build real. |
| **PC VRChat Client** | **90 Hz (`11.11 ms`)** | Ejecuta Udon VM de forma nativa en tu CPU de escritorio sin sobrecarga del Editor. |
| **Meta Quest Standalone** | **72 Hz (`13.89 ms`)** | Corre en CPU ARM móvil, donde el costo por llamada en Udon VM y los bucles pesados impactan mucho más que en PC. |

**Flujo recomendado:** Usa Editor / ClientSim para detectar rápido **cuáles** scripts pesan más, y valida los milisegundos reales en **PC y Quest** mirando el **World Space Overlay**.

---

## Soporte, Errores y Mejoras

¿Encontraste un bug, tienes dudas o quieres proponer una mejora?

- **Discord:** Escríbeme a **`.mauwii.`**
- **GitHub:** Abre un [Issue](https://github.com/MauDevVR/udon-profiler/issues) o envía un [Pull Request](https://github.com/MauDevVR/udon-profiler/pulls)

---

## Licencia

Publicado bajo licencia [MIT](LICENSE).
