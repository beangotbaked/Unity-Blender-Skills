---
description: Scaffold VR-safe, object-pooled particle effects (sparks, impact bursts, push waves, ambient cave dust) with strict max-particle caps
argument-hint: "[sparks|impact_burst|push_wave|cave_dust ...] [--max N] [--budget 1500] [--out Assets/VFX]"
---

# /unity-vfx-builder

Arguments: `$ARGUMENTS`

Rules: follow `CLAUDE.md` in the Blender/Unity Skills bundle (compact JSON via the bridge, Unity-only check).

## 0. Preflight (needs **Unity MCP only**)
A trivial Unity MCP read must succeed; otherwise print the Unity setup message (CLAUDE.md §1) and stop.
Resolve `BUS_ROOT`, find the project root, install or update the bridge (CLAUDE.md §2), and `ping`.

## 1. Choose effects
Presets (several allowed; no argument → ask with a multi-select):

| Preset | Look | Default cap | Pooled |
|---|---|---|---|
| `sparks` | hot stretched sparks, gravity, additive | 24 | ✅ 8 instances |
| `impact_burst` | soft dust puff on a hemisphere, velocity-damped | 16 | ✅ 8 |
| `push_wave` | one flat ring expanding ×20 (force push / shockwave) | 3 | ✅ 3 |
| `cave_dust` | ambient looping motes in an 8×4×8 m box, low-quality noise, prewarmed | 60 | ❌ placed in the level |

`--max N` overrides a cap (hard limit 4× the default). `--budget N` sets the pool's global live-particle
budget (default 1500). Below about 1000 is a good target for Quest.

What makes them VR-safe:
- strict `maxParticles` per system, plus a **global budget** in `BUSVFXPool`. When it's full, the oldest
  effect is recycled instead of a new one spawning, so particle counts never spike.
- object pooling: prewarmed instances, no `Instantiate`/`Destroy` per hit (no GC hitches)
- `maxParticleSize` 0.25 screen (stops full-screen overdraw when an effect is at the player's face)
- no collision, lights or trails modules; shadows off; unlit instanced material; `cullingMode: Pause`
  for ambient

## 2. Create (additive, no confirmation needed beyond the user's request)
One bridge request per preset:
```json
{"command":"vfx_create","preset":"sparks","outDir":"Assets/VFX","maxParticles":0}
```
- Prefab: `Assets/BlenderUnitySkills/Generated/VFX/VFX_<preset>.prefab` (or `--out`); it never overwrites
  unless the user asks (`"overwrite":true`).
- A pipeline-matched unlit particle material (URP `Particles/Unlit` or built-in) is created once and reused.
- Pooled presets are registered in the scene's `BUS_VFXPool` (created if missing, Undo-able).
- If the user gave `--budget`, set it afterwards with the Unity MCP's component tool
  (`BUSVFXPool.globalParticleBudget`).

## 3. Report and usage
```
✅ sparks (cap 24) • impact_burst (cap 16) • push_wave (cap 3) → BUS_VFXPool (budget 1500)
✅ cave_dust (cap 60) prefab → drag into the cave, scale its box to the room
```
Usage snippet to show (only for the presets that were created):
```csharp
using BlenderUnitySkills;
// on hit:
BUSVFXPool.Spawn("sparks", hit.point, Quaternion.LookRotation(hit.normal));
BUSVFXPool.Spawn("impact_burst", hit.point, Quaternion.LookRotation(hit.normal));
// force push from the hand:
BUSVFXPool.Spawn("push_wave", hand.position, Quaternion.LookRotation(hand.forward));
```
If the user asks you to hook effects into existing scripts, find the hit/collision handler, show the 1–2
line diff, and apply it after a yes. Suggest `/unity-sfx-wire` to pair each effect with a varied sound.
