---
description: Snap Blender object origins to bottom-center, center, corners, the 3D cursor or wearable sockets (head/hand), and align modular pieces to a clean grid
argument-hint: "[mode: bottom|center|top|back|corner-nnn|cursor|head|hand] [--grid 0.5|1|2|4] [--rot90] [Object|Collection]"
---

# /blender-pivot-snapper

Arguments: `$ARGUMENTS`

Rules: follow `CLAUDE.md` in the Blender/Unity Skills bundle. Use `scripts/pivot_snap.py` (compact JSON).
Geometry never moves in world space; only origins and object transforms change.

## 0. Preflight (needs **Blender MCP only**)
A trivial `execute_blender_code` call must succeed; otherwise print the Blender setup message (CLAUDE.md §1)
and stop. Resolve `BUS_ROOT`.

## 1. Work out what the user wants
Map the arguments (natural language is fine) to `BUS_ARGS`:

| User says | `mode` | Typical use / Unity result |
|---|---|---|
| bottom, floor, ground (default) | `bottom_center` | props and furniture sit on y = 0 |
| center, middle | `center` | pickups, thrown/physics objects |
| top, ceiling, hanging | `top_center` | lamps, chains, stalactites |
| back, wall | `back_bottom_center` | wall-mounted props (origin on the wall side) |
| corner (+ which) | `corner_nnn` … `corner_ppp` | modular kits: `n` = min / `p` = max per X,Y,Z (`corner_nnn` = left-front-bottom) |
| cursor, here | `cursor` | user placed the 3D cursor on the pivot point |
| head, hat, helmet, wearable | `socket_head` | origin at bottom-center + `Socket_Head` empty → parent to the head bone |
| hand, grip, weapon, tool | `socket_hand` | origin at the grip + `Socket_Hand` empty → parent to the hand attach point |

- `--grid N` → `grid: N` (metres) snaps locations of top-level objects to the grid. Typical modular
  sizes: 0.5, 1, 2, 4. If the user says "align to grid" with no size, infer one from the pieces' sizes
  (dry run first), or ask.
- `--rot90` → `snap_rotation: True` rounds rotations to 90° steps (clean modular joins).
- Target: a named object/collection → `targets:[...]` / `collection:`. Otherwise the current selection.
- For `socket_hand`: if the user wants a specific grip, ask them to put the 3D cursor on it
  (Shift+Right-click) first. Otherwise the heuristic is 15 % along the longest axis from its min end.

## 2. Preview → confirm
Run with `dry_run: True` and show a short table: object · origin shift (local) · grid move · rotation.
Flag surprises (large grid moves > half a grid cell; objects with parents, which are skipped for grid snap).
Ask: **"Apply to N objects?"**. For ≤ 3 objects, when the user asked directly, a one-line preview plus
applying is fine; origin changes are undoable with Ctrl+Z in Blender.

## 3. Apply and report
Run without `dry_run`. Report:
```
✅ bottom_center on 12 objects • grid 1 m (7 moved, max 0.42 m) • rotations snapped 3
Sockets: Sword → Socket_Hand (grip 15 % from the pommel end)
Unity: export with /blender-to-unity-qc or /blender-to-unity-batch. The pivot becomes the prefab's transform origin.
```
For socket modes, add: "In Unity, parent the item's `Socket_Hand` (or `Socket_Head`) to the rig's attach transform, with local position/rotation 0."
