[English](README.md) · [Español](README.es.md) · [日本語](README.ja.md) · [한국어](README.ko.md) · [简体中文](README.zh-CN.md) · [Français](README.fr.md)

# Udon Profiler

Un profileur léger et sans allocation par frame (0 GC) pour **VRChat UdonSharp**, incluant un overlay 3D en monde, une fenêtre d'analyse dans l'éditeur Unity et un outil d'instrumentation automatique C#.

Repérez en quelques secondes quels scripts et méthodes U# consomment le plus de temps — directement dans Unity ou en direct dans VRChat sur PC et Meta Quest.

---

## Prérequis

- **Unity** `2022.3+`
- **VRChat Worlds SDK** `>= 3.7.0` (avec UdonSharp inclus)

---

## Installation

### Option 1 : VRChat Creator Companion (VPM — Recommandé)
1. Ouvrez **Creator Companion** → **Settings** → **Packages** → **Add Repository**.
2. Collez cette URL :
   ```text
   https://maudevvr.github.io/udon-profiler/index.json
   ```
3. Allez dans votre projet de monde → **Manage Project** → ajoutez **Udon Profiler**.

### Option 2 : Installation manuelle / locale
1. Téléchargez le dernier `.zip` depuis [GitHub Releases](https://github.com/MauDevVR/udon-profiler/releases) et extrayez-le (ou clonez ce dépôt).
2. Dans Unity, ouvrez **Window → Package Manager**.
3. Cliquez sur **+** → **Add package from disk...** puis sélectionnez `package.json`.

---

## Démarrage rapide (4 étapes)

1. **Instrumentez vos scripts :** Ouvrez **Tools → Udon Profiler → Auto Instrumenter**, cochez les scripts à mesurer, vérifiez **Diff Preview**, puis cliquez sur **Instrument**. *(Des sauvegardes sont créées automatiquement dans `Library/UdonProfilerBackups/`.)*
2. **Ajoutez le panneau en monde :** Cliquez sur **Tools → Udon Profiler → Create World Overlay**. Cela crée le canvas 3D et relie `UdonProfiler` automatiquement.
3. **Lancez la lecture :** Passez en **Play Mode** (ClientSim) et ouvrez **Tools → Udon Profiler → Profiler Window**.
4. **Nettoyez avant publication :** Optimisez vos méthodes les plus lourdes, puis cliquez sur **Remove Instrumentation** dans l'Auto Instrumenter avant d'envoyer votre monde sur VRChat.

---

## Démo intégrée (`Basic Demo`)

Vous voulez tester l'outil tout de suite sans toucher à vos propres scripts ?

1. Ouvrez **Window → Package Manager**, sélectionnez **Udon Profiler**, dépliez **Samples** et cliquez sur **Import** sur **Basic Demo**.
2. Ajoutez l'un des 3 scripts importés (`CrowdProximityScanner`, `AudioLightReactiveController`, `DayCycleBeacon`) à un GameObject de votre scène et assignez-lui `UdonProfiler` (créé via **Tools → Udon Profiler → Create World Overlay** ou ajouté manuellement).
3. Ouvrez **Tools → Udon Profiler → Profiler Window** et appuyez sur **Play**.

Vous verrez trois charges de travail réalistes classées en temps réel :
- **`CrowdProximityScanner` (Lourd) :** Simulation de répulsion entre 36 agents en O(N²).
- **`AudioLightReactiveController` (Moyen) :** Visualiseur audio harmonique à 16 bandes.
- **`DayCycleBeacon` (Léger) :** Simple balise rotative d'ambiance.

---

## Aperçu des fonctionnalités

| Outil | Ce qu'il fait |
| --- | --- |
| **Auto Instrumenter** | Instrumentation AST Roslyn compatible avec tous les `return`, filtre `Skip trivial (<= 2 stmts)`, **Diff Preview**, sauvegardes & restauration auto, suppression en 1 clic. |
| **World Space Overlay** | Affiche le **Top 10** en direct dans le monde avec `%` du budget frame, surcharge calibrée `~µs`, compteur de pics et boutons **Pause / Reset**. Fonctionne sur PC et Quest sans TextMeshPro. |
| **Editor Window (6 graphes)** | Lecture en direct (`~10 Hz`), sélecteur `PC 90Hz` / `Quest 72Hz`, `Group by Script`, `Hide 0 calls`, recherche, journal **Spikes** repliable et export **CSV / JSON**. |
| **6 graphes interactifs** | **Timeline** (180 frames + moyenne mobile), **Flamegraph** (arbre parent-enfant Total vs Self ms), **Breakdown** (répartition 100%), **Histogram** (Min/P50/P95/P99/Max), **Hotspots** (appels/frame vs ms moyens), **Network** (PC vs Quest). |
| **Network Reporter (Optionnel)** | **Tools → Udon Profiler → Create Network Reporter** (`enableSync` opt-in, `~28 bytes/s`) pour comparer les temps entre joueurs d'une même instance. |

### API manuelle (Optionnelle)

Vous préférez mesurer une section précise à la main ? Référencez `UdonProfiler` et encadrez votre code :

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
        // ... votre code ...
        if (profiler != null) profiler.EndSample(sampleId);
    }
}
```

---

## Surcharge du profileur (Important)

- **Coût inter-UdonBehaviour :** Chaque `BeginSample` / `EndSample` traverse les limites d'UdonBehaviour. Au démarrage, une calibration sur 64 itérations mesure ce plancher et l'affiche dans l'en-tête (`~µs`).
- **Option Flamegraph :** `enableFlamegraph` est activé par défaut pour construire l'arbre d'appels parent-enfant et ajoute un léger coût par appel. Vous pouvez le désactiver dans l'Inspecteur de `UdonProfiler` si vous n'avez besoin que des temps plats.
- **Synchronisation réseau :** `NetworkProfilerReporter` n'envoie des données que si vous l'ajoutez et activez `enableSync` (`~28 bytes/s`). Désactivez-le ou supprimez-le avant de publier.
- **Règle d'or :** Utilisez toujours **Remove Instrumentation** avant votre build final afin d'avoir **zéro** surcharge en production.

---

## Limites

- **Capacités fixes (0 GC par frame) :** Tableaux pré-alloués pour `256` échantillons uniques, `32` pics récents, `128` spans Flamegraph par frame et profondeur d'appel max `16`.
- **UdonSharp uniquement :** Mesure uniquement les scripts U# instrumentés ; ne mesure ni le rendu Unity, ni la physique, ni les shaders, ni les scripts SDK non instrumentés.
- **Biais des petits getters :** Instrumenter des getters d'une ligne appelés des centaines de fois par frame amplifie le coût d'appel Udon par rapport à la logique réelle. Laissez **Skip trivial (<= 2 stmts)** coché.

---

## Unity Editor / ClientSim vs PC VRChat vs Meta Quest

Les millisecondes mesurées dans l'éditeur Unity **ne correspondent pas** 1:1 au client VRChat réel :

| Environnement | Budget cible | Pourquoi les temps diffèrent |
| --- | --- | --- |
| **Unity Editor (ClientSim)** | Référence (`11.11 ms`) | Tourne dans l'éditeur avec une surcharge d'interface et de simulation ; les temps sont généralement plus lents ou plus variables qu'en build réel. |
| **Client VRChat PC** | **90 Hz (`11.11 ms`)** | Exécute la VM Udon nativement sur votre CPU de bureau sans surcharge de l'éditeur. |
| **Meta Quest autonome** | **72 Hz (`13.89 ms`)** | Tourne sur un CPU ARM mobile où le coût d'appel de la VM Udon et les boucles lourdes pèsent nettement plus que sur PC. |

**Méthode recommandée :** Utilisez Editor / ClientSim pour identifier rapidement **quels** scripts sont les plus lourds, puis vérifiez les vraies millisecondes sur **PC et Quest** grâce au **World Space Overlay**.

---

## Support, bugs et améliorations

Vous avez trouvé un bug, une question ou une idée pour améliorer Udon Profiler ?

- **Discord :** Contactez **`.mauwii.`**
- **GitHub :** Ouvrez une [Issue](https://github.com/MauDevVR/udon-profiler/issues) ou soumettez une [Pull Request](https://github.com/MauDevVR/udon-profiler/pulls)

---

## Licence

Distribué sous licence [MIT](LICENSE).
