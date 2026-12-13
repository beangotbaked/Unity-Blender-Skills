---
description: QC the active Blender mesh (floating parts, normals, scale, smoothing), optionally auto-fix, export a Unity-ready FBX, drop it into the open Unity scene and verify it
argument-hint: "[ObjectName] [--fix] [--out Assets/Art/Models] [--no-place]"
---

# /blender-to-unity-qc

Arguments: `$ARGUMENTS`

Quality-check one Blender object, fix it if the user agrees, then send it to Unity and confirm it arrived correctly.

Rules: follow `CLAUDE.md` in the Blender/Unity Skills bundle. Keep output compact: work from the `BUS_JSON` lines, never raw mesh data. Change nothing without confirmation.

## 0. Preflight (needs **Blender MCP + Unity MCP**)
1. Check that **both** servers respond: one trivial Blender call (`print("ok")`) and one trivial Unity read.
   If either is missing, print the setup message from CLAUDE.md §1 for the missing one(s) and stop.
2. Resolve `BUS_ROOT` (CLAUDE.md §2). Find the Unity project root, and install or update the Unity bridge
   if needed (CLAUDE.md §2, "Install / update").
3. Parse the arguments:
   - first bare word → target object name (default: Blender's active object)
   - `--fix` → the user pre-approves the auto-fixes (still show the summary)
   - `--out <Assets/...>` → export folder inside the Unity project (default `Assets/Art/Models`)
   - `--no-place` → export and import only, don't add the model to the scene

## 1. Audit (read-only)
Run `scripts/audit_mesh.py` with `BUS_ARGS = {"target": <name or None>}`.
- `status:"ERROR"` (no selection, not a mesh, not found) → show its `error` and `hint` and stop.
  Don't guess another object.

## 2. Pass/Fail report
Print a table like this (one row per check; take the numbers from the JSON):

| Check | Result | Detail |
|---|---|---|
| Loose / floating parts | ❌/⚠️/✅ | `tiny_floating_islands`, `isolated_verts`, `stray_island_total` |
| Normals | ❌/✅ | `inside_out`, `inconsistent_normal_edges` |
| Geometry health | ⚠️/✅ | non-manifold, zero-area faces, duplicate verts, ngons |
| Smoothing | ⚠️/✅ | `shading`, `looks_faceted`, `suggested_fix` |
| Transforms | ❌/✅ | scale, rotation, negative scale |
| Origin | ⚠️/✅ | `origin_placement` (bottom_center is ideal for props) |
| Budget | info | tris, material slots, UV maps |
| Size | info | `dimensions_m` (flag anything < 0.01 m or > 200 m as a likely unit mistake) |

Then the overall **PASS / WARN / FAIL** from `status`.

## 3. Offer the fixes (destructive → confirm)
Build the fix list from the issues only:

| Issue code | Fix op |
|---|---|
| `LOOSE_PARTS` | `delete_loose` (only islands < 2 % of tris; larger extra islands are kept and listed) |
| `DUP_VERTS` | `merge_by_distance` |
| `ZERO_AREA` | `dissolve_degenerate` |
| `FLIPPED_NORMALS`, `INCONSISTENT_NORMALS`, `NEGATIVE_SCALE` | `recalc_normals` (after `apply_transforms`) |
| `UNAPPLIED_SCALE`, `UNAPPLIED_ROTATION`, `NEGATIVE_SCALE` | `apply_transforms` |
| `NEEDS_SMOOTHING` | `smooth` (smooth by angle 30° + weighted normals when > 200 tris) |
| `ORIGIN_OFF` | `origin_bottom_center` (ask: props usually want bottom-center) |

Order: `delete_loose, merge_by_distance, dissolve_degenerate, apply_transforms, recalc_normals, smooth, origin_*`.

Show the list as one line per fix and ask: **"Apply these fixes? A hidden backup `<name>_BUS_backup` is made first. (yes / pick / skip)"**.
Skip the question if `--fix` was given. On yes, run `scripts/fix_mesh.py` with
`BUS_ARGS = {"target": name, "ops": [...], "backup": True}`. Then re-run the audit and show the
before→after rows that changed. If anything still fails, report it and ask whether to export anyway.
`WARN`s that can't be auto-fixed (non-manifold, ngons, no UVs, many materials) are reported, not fixed.

## 4. Export the Unity-ready FBX
`out_dir` = `<UnityProject>/<--out folder>` (absolute path). Run `scripts/export_fbx.py` with
`BUS_ARGS = {"out_dir": out_dir, "targets": [name]}`.
Settings used: Forward **-Z**, Up **Y**, Apply Unit, FBX_SCALE_UNITS, **Apply Transform**, custom properties on.
If Blender can't reach the Unity folder (different machine), export to a temp folder and tell the user
where the file is.

## 5. Import, place and verify in Unity
1. Bridge request `{"command":"place_model","path":"<Assets/...>/<Name>.fbx"}` (add `"name"`, or
   `"usePosition":true,"x":..,"y":..,"z":..` if the user asked). With `--no-place`, use the Unity
   MCP asset refresh/import only.
2. The result holds `bounds_size_m`, `rotation`, `scale`, `materials`, `tris`, `issues`. Check:
   - rotation ≈ (0,0,0) and scale = (1,1,1) at the root, with no ±90° X on children
   - bounds match the Blender `dimensions_m` (Blender X,Y,Z ≈ Unity X,Z,Y, within 1 %)
   - no `[Hidden/InternalErrorShader]` or empty material slots (pink materials → suggest extracting
     materials or remapping them in the model importer)
   - tris match the Blender count (± triangulation of ngons)

## 6. Final report (≤ 25 lines)
```
Blender QC:   FAIL → PASS (fixed: loose parts ×2, scale, normals, smoothing)
Export:       Assets/Art/Models/CaveRock.fbx (1.2 MB, 4 812 tris)
Unity:        placed "CaveRock" — bounds 1.20×0.85×0.94 m ✅  rotation 0 ✅  scale 1 ✅  materials 2 ✅
Undo:         Blender backup "CaveRock_BUS_backup" (hidden) • Unity Ctrl+Z removes the placed object
```
Suggest next steps only if they're relevant: `/blender-lod-generator` (> 5k tris), `/blender-vr-optimize`, `/unity-scene-auditor`.
