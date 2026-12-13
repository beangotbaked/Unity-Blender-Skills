---
description: Export every prop in a Blender collection as its own centered FBX and generate organized Unity prefabs for each
argument-hint: "<CollectionName> [--out Assets/Art/Props] [--prefabs Assets/Prefabs/Props] [--collider box|convex|none] [--qc]"
---

# /blender-to-unity-batch

Arguments: `$ARGUMENTS`

Turn a Blender collection of props into one FBX per prop (each centered at the origin while exporting)
plus one Unity prefab per FBX, in tidy folders.

Rules: follow `CLAUDE.md` in the Blender/Unity Skills bundle (compact JSON, check only the MCPs this needs, confirm before anything destructive).

## 0. Preflight (needs **Blender MCP + Unity MCP**)
1. Both servers must respond. If one is missing, print the setup message from CLAUDE.md §1 and stop.
2. Resolve `BUS_ROOT`, find the Unity project root, and install or update the Unity bridge (CLAUDE.md §2).
3. Parse the arguments:
   - collection name (required). If it's missing, list the scene's collections cheaply with
     `print([c.name for c in bpy.data.collections])` and ask which one.
   - `--out` FBX folder (default `Assets/Art/<Collection>`)
   - `--prefabs` prefab folder (default `Assets/Prefabs/<Collection>`)
   - `--collider` `box` (default) | `convex` | `none`
   - `--qc` → run `audit_mesh.py` on every mesh first

## 1. Plan (dry run, no changes)
Run `scripts/export_fbx.py` with
`BUS_ARGS = {"out_dir": "<abs Unity>/<out>", "collection": "<Collection>", "center": True, "dry_run": True}`.
Each **top-level object** of the collection (children travel with their parent) becomes one FBX.

If `--qc` was given (or the collection has ≤ 15 objects), run `scripts/audit_mesh.py` per mesh and
fold the results into one table:

| Prop | Tris | QC | Notes |
|---|---|---|---|
| Crate | 12 | ✅ | |
| Barrel | 640 | ❌ | unapplied scale (2,2,2) |

Show: number of files, the target folders, any name collisions (two props named alike → `Crate.fbx`
would be overwritten) and any QC failures.

Ask: **"Export N props to `<out>` and create N prefabs in `<prefabs>`? (yes / fix QC first / cancel)"**.
"Fix QC first" runs `/blender-to-unity-qc`'s fix step (`fix_mesh.py`) for the failing props, after a
second short confirmation.

## 2. Export
Run `export_fbx.py` again without `dry_run`. Centering is temporary: each root is moved to (0,0,0)
for its export and put back afterwards, so the Blender layout is unchanged. Report count, total
size and any `ERROR`.

## 3. Prefabs in Unity
Bridge request:
```json
{"command":"make_prefabs","path":"<out>","outDir":"<prefabs>","preset":"<collider>"}
```
- One prefab per model, saved as a **Prefab Variant** of the imported model, so re-exporting the FBX updates it.
- Existing prefabs are skipped unless the user asks to overwrite (`"overwrite":true`, which needs confirmation).
- Models containing `_LOD0/_LOD1/…` children get Unity's automatic LODGroup.
- Import of cameras and lights is switched off on these models.

## 4. Report
```
Collection "Props": 14 props → 14 FBX (3.8 MB) → 14 prefabs (Assets/Prefabs/Props)
✅ 13 OK   ⚠️ 1 issue: Lamp_Post — child rotation not baked (re-export with /blender-to-unity-qc Lamp_Post)
Heaviest: Statue 18 400 tris • Barrel 640 • Crate 12
```
Suggest `/blender-lod-generator` for props over about 5k tris and `/unity-vr-optimize Assets/Prefabs/<Collection>` for a VR pass.
