---
description: Duplicate the active Blender mesh into _LOD0/_LOD1/_LOD2 decimated variants ready for Unity's automatic LODGroup
argument-hint: "[ObjectName ...] [--ratios 1,0.5,0.25] [--min-tris 64] [--export Assets/Art/Models]"
---

# /blender-lod-generator

Arguments: `$ARGUMENTS`

Rules: follow `CLAUDE.md` in the Blender/Unity Skills bundle. Use `scripts/make_lods.py` (compact JSON).
The source mesh is never modified (it's only hidden).

## 0. Preflight (needs **Blender MCP only**; Unity only if `--export` places files into a Unity project, and even then Unity MCP is optional)
A trivial `execute_blender_code` call must succeed; otherwise print the Blender setup message (CLAUDE.md §1)
and stop. Resolve `BUS_ROOT`.

## 1. Inputs
- Targets: object names from the arguments, else the active object (several selected → ask whether to
  do all selected meshes).
- `--ratios` (default `1,0.5,0.25`; 4 levels like `1,0.5,0.25,0.1` are fine). `--min-tris` floor (default 64).
- Good defaults by use: hero/near props `1,0.6,0.3` • background props `1,0.4,0.15` • Quest `1,0.5,0.2`.

## 2. Preview
Run `BUS_ARGS = {"targets": [...], "ratios": [...], "min_tris": N, "dry_run": True}` and show:
```
CaveRock: 5 120 tris → LOD0 5 120 • LOD1 2 560 • LOD2 1 280
```
Warn when the source is already small (< 500 tris: LODs add little), when a level was clamped by
`min_tris`, or when the object is skinned (armature modifier: Collapse decimation can wreck weights,
so suggest authoring LODs by hand).
This adds objects and doesn't destroy anything, so a single "Create LODs?" confirmation is enough (skip it
if the user's prompt already asked to create them).

## 3. Create
Run without `dry_run`. Result per source:
```
<Name>_LODs (Empty at the source transform)
 ├─ <Name>_LOD0   copy, modifiers kept
 ├─ <Name>_LOD1   decimated, modifiers baked (hidden in viewport)
 └─ <Name>_LOD2   …
```
Unity builds the **LODGroup automatically** when an FBX contains siblings named `*_LOD0`, `*_LOD1`, …
If `'<Name>_LODs' already exists`, ask whether to delete the old chain or pick another name.
Don't delete anything without asking.

## 4. Optional export (`--export` or user asks)
Run `scripts/export_fbx.py` with `{"out_dir": "<abs Unity project>/<folder>", "targets": ["<Name>_LODs"]}`.
Hidden LOD levels are still exported (the script unhides them temporarily).
If Unity MCP is connected and the bridge is installed, verify with
`{"command":"place_model","path":"<Assets/...>/<Name>_LODs.fbx"}` → `lodgroup: true`.
Otherwise tell the user to check the model's LODGroup in the Inspector.

## 5. Report
```
✅ CaveRock_LODs: LOD0 5 120 • LOD1 2 560 (50 %) • LOD2 1 280 (25 %) — source "CaveRock" hidden, untouched
Next: tune the screen-relative transition heights on the imported LODGroup (Quest: cull small props earlier)
```
