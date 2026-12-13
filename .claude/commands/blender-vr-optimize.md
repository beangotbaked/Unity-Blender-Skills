---
description: Tiered VR optimizer for Blender (Low → Medium → High → Ultra). Pass an object or collection to scope it, or run with no arguments for a whole-file audit
argument-hint: "[ObjectOrCollection] [low|medium|high|ultra] [--strip-details]"
---

# /blender-vr-optimize

Arguments: `$ARGUMENTS`

Rules: follow `CLAUDE.md` in the Blender/Unity Skills bundle. Work from the compact `BUS_JSON` output of
`scripts/blender_vr_optimize.py`, never from raw mesh data. Nothing is changed until the user has picked a
level and confirmed it.

## 0. Preflight (needs **Blender MCP only**; Unity may be closed)
1. A trivial `execute_blender_code` call must succeed. If not, print the Blender part of the CLAUDE.md §1
   setup message and stop. Don't check Unity.
2. Resolve `BUS_ROOT`.
3. Parse `$ARGUMENTS`:
   - a level word (`low|medium|high|ultra`, any case, also `potato` = ultra) → preselected level
   - `--strip-details` → Ultra may delete detail clutter (otherwise it's only listed)
   - anything else → **target** (object or collection name)

## 1. Scope (smart target scoping)
- **Target given** (e.g. `/blender-vr-optimize CaveRock`): scan and optimize **only** that object (with its
  children) or that collection. Say: `Scope: object "CaveRock" (+children)`.
- **No target**: first say
  > "No target given — I'll scan the **entire .blend file** (all scenes' objects, materials and textures). A full scan takes longer on big files."

  then run the project-wide audit before anything else.

Run `BUS_ARGS = {"mode": "audit", "target": <target or None>}`. If `ERROR` (target not found), list
close name matches (`print([o.name for o in bpy.data.objects if '<frag>'.lower() in o.name.lower()][:10])`) and ask.

## 2. Audit summary (≤ 15 lines)
From the audit JSON, show the facts that matter for VR:
```
VR audit — whole file (Scene)
Tris 1 284 000 (Quest target ~750k) ❌ • est. draw calls 312 (target ~150) ❌
Heaviest: Cliff_A 220k • Statue 140k • Cave_Main 96k
Materials 48 (6 duplicate groups) • Images 31: 9 > 2048px, 17 > 1024px
Instancing: 22 identical meshes could share data • Colliders: 3 non-convex
Particles 4 • Shadow lights 6 • Small props 140 • Hidden junk 12
Skinned meshes (never decimated): 3
```

## 3. Level selector (skip if a level was given)
Show the ladder (tiers are **cumulative**: each includes everything above it), filled in with the counts
from `mode:"plan"` for each level. Run the four plan calls only when the scope is small (≤ 200 objects);
otherwise show the static descriptions plus the audit numbers.

```
  Low ──────► Medium ──────► High ──────► Ultra
  safe        balanced VR    Quest/mobile  max FPS / potato

▸ LOW  (Safe Polish, no visual change)
   • merge duplicate materials (.001 copies)        • remove zero-area faces / loose verts
   • delete objects hidden in viewport AND render   • share identical meshes (instancing)
   • flag non-convex collider meshes
▸ MEDIUM  (Balanced VR)                            est. tris 1.28M → 0.97M
   • decimate ~25 % (meshes > 500 tris, skinned meshes skipped)
   • textures capped at 1024 px (resized copies, originals kept)
   • no shadows on small props (< 0.5 m)          • tag static objects (bus_static → Unity static flags)
▸ HIGH  (Aggressive Quest/Mobile)                  est. tris 1.28M → 0.66M
   • decimate ~50 %   • LOD0/1/2 chains for meshes > 2k tris   • textures 512 px
   • strip coat/sheen/subsurface/transmission     • collider meshes → box primitives
▸ ULTRA  (Maximum FPS / Potato Mode)               est. tris 1.28M → 0.40M
   • decimate ~70 %   • join static meshes per collection + material (fewer draw calls)
   • strip normal/roughness/metal maps → base colour only   • light shadows off
   • remove particle systems   • list (or with --strip-details delete) tiny detail clutter
```
Ask: **"Pick a level: Low, Medium, High or Ultra?"** (use the AskUserQuestion tool if it's available, with Medium as the recommended choice for PC VR and High for Quest).

## 4. Plan → confirm
Run `BUS_ARGS = {"mode":"plan","level":L,"target":T,"strip_details":...}` and show its `actions` table
(tier, action, count, detail) and the `tris_before → tris_after_est` (`reduction_pct_est` %).
Say what makes it safe: **"A backup copy `<file>_pre_vr_<level>.blend` is saved first."**
If the .blend has never been saved, ask the user to save it first (or to accept `backup:false` explicitly).
Ask: **"Apply <Level> to <scope>? (yes / no)"**. A level named in the prompt counts as pre-approval of the
level, but still show the plan and confirm if the scope is the **whole file**.

## 5. Apply
Run `BUS_ARGS = {"mode":"apply","level":L,"target":T,"backup":True,"strip_details":...}`.
Report from the result:
```
✅ HIGH applied to whole file — backup: cave_pre_vr_high.blend
Tris 1 284 000 → 641 200 (-50 %) • draw calls 312 → 188 • textures resized 17 (→ //BUS_textures/)
LOD chains 34 • colliders boxed 3 • duplicate material slots merged 21 • hidden junk removed 12
Skipped: 3 skinned meshes (decimate them by hand or in Unity)
```
Then: "Save the .blend (Ctrl+S) to keep this. Re-export with `/blender-to-unity-batch <Collection>`, then
run `/unity-vr-optimize` for the engine-side half (GPU instancing, static flags, quality settings)."

Notes:
- Texture copies go to `//BUS_textures/` next to the .blend. Originals are never overwritten.
- Decimation uses Collapse. Check silhouettes on hero assets after High/Ultra and restore single objects
  from the backup .blend (File ▸ Append) if needed.
