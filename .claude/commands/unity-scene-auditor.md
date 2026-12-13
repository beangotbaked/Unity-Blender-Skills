---
description: Scan the open Unity scene(s) for missing scripts, broken Inspector references, pink materials, expensive non-convex MeshColliders and draw-call hotspots
argument-hint: "[SceneObjectPathOrName] [--fix-missing-scripts]"
---

# /unity-scene-auditor

Arguments: `$ARGUMENTS`

Rules: follow `CLAUDE.md` in the Blender/Unity Skills bundle. The audit is read-only and runs inside the
Editor bridge. Never read `.unity` YAML or dump the hierarchy.

## 0. Preflight (needs **Unity MCP only**)
A trivial Unity MCP read must succeed; otherwise print the Unity setup message (CLAUDE.md §1) and stop.
Resolve `BUS_ROOT`, find the project root, install or update the bridge, and `ping`.

## 1. Audit
Request `{"command":"scene_audit","target":"<object or empty>"}`. The scope is every loaded scene, or one
hierarchy if a target is given. It checks:
- **Missing scripts**: components whose script was deleted or renamed
- **Broken Inspector references**: serialized object fields pointing at deleted objects/assets (shown as
  *Missing* in the Inspector), plus empty script fields (INFO, which may be intentional)
- **Missing prefab assets**, and **pink/missing materials** on renderers
- **Non-convex MeshColliders**, sorted by vertex count, with a ❌ when on a non-kinematic Rigidbody
  (unsupported, and Unity ignores the collider)
- **Rendering**: estimated draw calls (static batching, GPU instancing and shadow passes considered),
  tris, realtime shadow casters, transparent materials, **10 m grid hotspots** (where the draw calls
  pile up) and the heaviest renderers

## 2. Report (≤ 25 lines)
```
Scene audit — Cave_01 (3 412 objects)                          ❌ FAIL
❌ Missing scripts: 4  → Enemies/Bat_03 (1), UI/OldHUD (3)
❌ Missing references: 2 → Door_A :: DoorController.lockedSound • Lever :: Animator.m_Controller
⚠️ Non-convex MeshColliders: 6 (worst Cave_Main 18 204 verts) • 1 on a dynamic Rigidbody ❌ (Boulder)
⚠️ Draw calls ≈ 212 (Quest ~100–150) • hotspot (35,0,15): 74 calls, e.g. "Crystal_Cluster"
ℹ️ 37 empty script fields (top: EnemyAI.target ×12)
Rendering: 1.1M tris • 6 realtime shadow casters • 14 transparent materials
```

## 3. Offer targeted fixes (each one needs confirmation; nothing is auto-applied)
| Finding | Proposed fix |
|---|---|
| Missing scripts | If the script was renamed, restore it: search for a class with the old name. Otherwise remove the dead components with `{"command":"remove_missing_scripts","target":"<optional>","dryRun":true}` → show the list → run again without `dryRun` after a yes (or straight away with `--fix-missing-scripts`). Undo-able; the scene is left unsaved. |
| Missing references | Show each path · field. If one obvious candidate asset/object exists (same name), propose assigning it. |
| Non-convex on dynamic Rigidbody | Make it convex or replace it with primitives → `/unity-vr-optimize <object> high` (colliders step). |
| Big static MeshColliders | Keep them for level geometry, but suggest a simplified collision mesh from Blender (`/blender-lod-generator` LOD2 as the collider). |
| Draw-call hotspots | Point at the hotspot cell and its heaviest objects, then suggest `/unity-vr-optimize <object> medium` (static flags + instancing) or `ultra` (mesh combine). |
| Pink materials | Pipeline mismatch → suggest Edit ▸ Rendering ▸ Materials ▸ Convert (URP) or reassigning the shader. |

Re-run the audit after fixes and show the before → after status line.
