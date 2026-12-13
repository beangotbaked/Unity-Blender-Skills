---
description: Tiered VR optimizer for Unity (Low → Medium → High → Ultra). Target one object, asset folder or script, or run with no arguments for a whole-project VR performance audit
argument-hint: "[SceneObject | Assets/Folder | ScriptName] [low|medium|high|ultra] [--strip-details]"
---

# /unity-vr-optimize

Arguments: `$ARGUMENTS`

Rules: follow `CLAUDE.md` in the Blender/Unity Skills bundle. All scanning runs in the Unity Editor bridge
and comes back as one compact `BUS_JSON`; never read scene/prefab YAML or whole console logs. Nothing is
changed until the user has picked a level and confirmed it.

## 0. Preflight (needs **Unity MCP only**; Blender may be closed)
1. One trivial Unity MCP read must succeed. If not, print the Unity part of the CLAUDE.md §1 setup
   message and stop. Don't check Blender.
2. Resolve `BUS_ROOT`, find the project root, and install or update the bridge (CLAUDE.md §2).
   Then send `{"command":"ping"}` and note the render pipeline, build target, and whether
   `mesh_simplifier` is installed (decimation and LOD generation need `com.whinarn.unitymeshsimplifier`;
   without it those steps are skipped and `/blender-vr-optimize` is suggested).
3. Parse `$ARGUMENTS`: a level word (`low|medium|high|ultra`, `potato` = ultra) → preselected level;
   `--strip-details`; anything else → **target**.

## 1. Scope (smart target scoping)
- **Target given**, e.g. `/unity-vr-optimize PlayerHands`. The bridge resolves it in this order:
  scene GameObject (hierarchy path or name) → asset path (`Assets/...` file or folder) → MonoScript name.
  Only that object's hierarchy (plus its materials, textures, models and scripts), that folder, or that
  script is scanned and optimized. Say which one it resolved to, e.g. `Scope: object "XR Origin/PlayerHands"`.
- **No target**: first say
  > "No target given — I'll scan the **whole Unity project**: every texture, material, model and script under Assets/, all loaded scenes, and quality/pipeline settings. A full scan takes longer on big projects."

  then run the project-wide audit before anything else.

Request: `{"command":"vr","mode":"audit","target":"<target or empty>"}`.

## 2. Audit summary (≤ 18 lines)
```
VR audit — whole project (URP, Android)
Scene: 1.9M tris ❌ • est. draw calls 286 (Quest ~150) ❌ • hotspot (40,0,10): 92 calls "Market_Stall"
Textures 412: 61 > 2048px, 190 > 1024px • 37 Read/Write on • 12 uncompressed
Models 88: 2.4M tris total, 9 Read/Write on • Materials 140: 92 instancing off, 7 duplicate groups
Static candidates not static: 230 • small-prop shadow casters 118 • non-convex MeshColliders 14
Realtime shadow lights 5 • realtime probes 2 • post-process volumes 3 • particles 21 (budget 4 100)
Scripts: 11 files with per-frame costs — worst: EnemyAI.cs (Find×3, GetComponent×4), HandPoser.cs (LINQ×2)
Settings: MSAA 2x, HDR on, shadow distance 50, render scale 1.0
```
For a **script** target, the scan is the per-frame hot-path report: `GetComponent`/`Find`/`Camera.main`/LINQ/
allocations/string concat/`Debug.Log` inside `Update`/`LateUpdate`/`FixedUpdate`. Read **only** the flagged
line ranges of that file (not the whole project), then suggest concrete edits: cache in `Awake`, pool,
remove LINQ. Apply code edits only after the user confirms.

## 3. Level selector (skip if a level was given)
Tiers are **cumulative**. Fill in the counts from `{"command":"vr","mode":"plan","level":"<L>","target":...}`
for the level(s) shown.

```
  Low ──────► Medium ──────► High ──────► Ultra
  safe        balanced VR    Quest/mobile  max FPS / potato

▸ LOW  (Safe Polish, no visual change)
   • merge duplicate materials        • enable GPU instancing on materials
   • disable empty/zero-tri renderers • flag non-convex MeshColliders (report only)
▸ MEDIUM  (Balanced VR)
   • light decimation ~25 % (needs UnityMeshSimplifier; new mesh assets, originals kept)
   • textures capped at 1024 px (importer max size + Android override)
   • no shadow casting on small props   • bake static flags (batching/occlusion/GI/probes)
▸ HIGH  (Aggressive Quest/Mobile)
   • heavy decimation ~50 %   • LODGroups (existing *_LODn children grouped; others generated)
   • textures 512 px   • strip specular highlights + environment reflections
   • MeshColliders → Box/Sphere on static props, convex on dynamic   • realtime probes → baked
▸ ULTRA  (Maximum FPS / Potato Mode)
   • decimation ~70 %   • combine static meshes per material (originals' renderers disabled, not deleted)
   • strip normal/metallic/occlusion/detail maps → base colour only
   • realtime shadows off (lights + quality + URP asset)   • post-processing off (volumes + camera)
   • non-essential particle/detail objects listed (with --strip-details: set inactive)
```
Ask: **"Pick a level: Low, Medium, High or Ultra?"** (AskUserQuestion if available, recommending Medium
for PC VR and High for Quest/Android).

## 4. Plan → confirm
Show the plan's `actions` table (tier · action · count · note) and the backup line:
**"Backups: touched materials + open scenes copied to `Assets/BUS_Backups/<stamp>_<level>/`, texture
importer sizes logged, single Undo group 'BUS VR Optimize'."** If the project is a git repo with
uncommitted changes, suggest committing first.
Ask: **"Apply <Level> to <scope>? (yes / no)"**. A level named in the prompt counts as pre-approval, but
whole-project scope always gets this one confirmation.

## 5. Apply
Request `{"command":"vr","mode":"apply","level":"<L>","target":"<T>","stripDetails":<bool>}`
(`"noBackup":true` only if the user explicitly declines backups).
Report from `log` and `after`:
```
✅ HIGH applied — scope: whole project • backup Assets/BUS_Backups/20261213_101500_high
Draw calls 286 → 141 • textures capped 190 • static flags 230 • small-prop shadows off 118
LODGroups: 12 grouped, 31 generated • colliders → primitives 9, convex 5 • probes baked 2
Skipped: decimation (UnityMeshSimplifier not installed → run /blender-vr-optimize High on the source .blend)
```
Then: "Scenes are marked dirty, not saved. Test in Play mode or on the headset, then save. Edit ▸ Undo
reverts the scene changes; material backups are in the backup folder."
After Ultra, remind the user to re-check lighting (shadows off) and UI legibility (post-processing off).
