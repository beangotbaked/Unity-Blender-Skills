# Blender/Unity Skills

**`blender-unity-skills`** is an open-source collection of Claude Code slash commands, Blender Python
scripts and a small Unity Editor bridge for game developers using **Blender MCP**, **Unity MCP**, or
both together. It's tuned for **VR** (Quest and PC VR) but useful for any real-time project.

- 🔌 **Modular**: each command checks only for the MCP server(s) it needs. Unity-only commands run with
  Blender closed, and Blender-only commands run without Unity.
- 🪶 **Token-light**: diagnostics run *inside* Blender/Unity and return a single compact JSON line
  (`BUS_JSON:{…}`, usually 1–3 KB) instead of dumping vertices or scene YAML into the chat.
- 🛟 **Safe by default**: audit → summary → your confirmation → backup → apply. Nothing destructive
  happens silently.

---

## Command reference

| Command | Needs | What it does |
|---|---|---|
| `/blender-to-unity-qc [Object]` | Blender + Unity | Audits the mesh (floating parts, normals, scale, smoothing, origin, budget) → Pass/Fail table → optional auto-fix (with backup) → Unity-ready FBX (-Z fwd, Y up, Apply Transform) → imports, places it in the scene and verifies bounds/materials |
| `/blender-to-unity-batch <Collection>` | Blender + Unity | One centered FBX per prop in a collection → one Unity prefab (variant) per FBX in tidy folders, with optional box/convex colliders |
| `/blender-vr-optimize [Target] [level]` | Blender | Whole-file (no args) or targeted VR audit → **Low → Medium → High → Ultra** selector → plan → backup `.blend` → apply |
| `/unity-vr-optimize [Target] [level]` | Unity | Whole-project (no args) or object/folder/script-scoped VR audit → **Low → Medium → High → Ultra** selector → plan → backup → apply |
| `/blender-pivot-snapper [mode]` | Blender | Origins to bottom-center, center, top, back, corners, 3D cursor, or **head/hand sockets**; grid and 90° alignment for modular kits |
| `/blender-lod-generator [Object]` | Blender | `_LOD0/_LOD1/_LOD2` decimated chain that Unity turns into a LODGroup automatically |
| `/unity-vfx-builder [presets]` | Unity | Pooled, capped particle prefabs: sparks, impact bursts, push waves, ambient cave dust, plus a global particle budget |
| `/unity-sfx-wire [Object] [preset]` | Unity | 3D AudioSources with realistic rolloff, pitch/volume randomization and no-repeat clips; AudioReverbZones (cave, hall, outdoors…) |
| `/unity-options-menu` | Unity | Persistent settings backend (PlayerPrefs JSON) + wired world-space VR menu: Master/Music/SFX/Voice, quality presets, snap/smooth turn, mic mute |
| `/unity-scene-auditor [Object]` | Unity | Missing scripts, broken Inspector references, pink materials, expensive non-convex MeshColliders, draw-call hotspots |

### The VR optimization tiers
Tiers are cumulative. Both optimizers show this ladder and ask you to pick a level unless you
named one, e.g. `/unity-vr-optimize high`.

| Tier | Intent | Blender side | Unity side |
|---|---|---|---|
| **Low** – Safe Polish | no visual change | merge duplicate materials, remove zero-area/loose geometry and hidden junk, share identical meshes, flag non-convex colliders | merge duplicate materials, GPU instancing, disable empty renderers, flag non-convex MeshColliders |
| **Medium** – Balanced VR | ~20–30 % fewer polys | decimate ~25 %, textures ≤ 1024 px, no shadows on small props, tag static | decimate ~25 %*, textures ≤ 1024 px, no shadows on small props, static flags |
| **High** – Quest/Mobile | ~50 % fewer polys | decimate ~50 %, LOD chains, textures ≤ 512 px, strip coat/sheen/SSS/transmission, colliders → boxes | decimate ~50 %*, LODGroups, textures ≤ 512 px, strip specular/reflections, colliders → primitives, baked probes |
| **Ultra** – Potato Mode | max FPS | decimate ~70 %, join static meshes per material, base colour only, light shadows off, particles removed, detail clutter listed/deleted | decimate ~70 %*, combine static meshes, base colour only, realtime shadows + post-processing off, detail particles disabled |

\* Unity-side decimation and LOD generation use [UnityMeshSimplifier](https://github.com/Whinarn/UnityMeshSimplifier)
when it's installed. Without it those steps are skipped and the command suggests running `/blender-vr-optimize`
on the source assets instead.

**Smart scoping:** pass a target (`/blender-vr-optimize CaveRock`, `/unity-vr-optimize PlayerHands`,
`/unity-vr-optimize Assets/Props`) to touch only that object, collection, folder or script. With **no
arguments** the command says it will scan the entire .blend / Unity project (which takes longer) and
runs a full audit first.

---

## Prerequisites

1. **[Claude Code](https://docs.claude.com/en/docs/claude-code)**
2. **Blender MCP** (for `/blender-*` and the bridge commands): Blender 3.6+ (tested with 4.x/5.x) and
   [blender-mcp](https://github.com/ahujasid/blender-mcp)
   - install `addon.py` in Blender → N-panel ▸ **BlenderMCP** ▸ *Connect to Claude*
   - `claude mcp add blender -- uvx blender-mcp`
3. **Unity MCP** (for `/unity-*` and the bridge commands): Unity 2021.3+ and a Unity MCP server such as
   [MCP for Unity](https://github.com/CoplayDev/unity-mcp). It needs tools to run a **menu item** and
   read the **console** (most servers have both). Follow its README to register it with Claude Code.
4. Optional: [XR Interaction Toolkit](https://docs.unity3d.com/Packages/com.unity.xr.interaction.toolkit@latest)
   (VR rays and turn providers for the options menu), and
   [UnityMeshSimplifier](https://github.com/Whinarn/UnityMeshSimplifier) (Unity-side decimation/LODs).

Check connections with `/mcp` inside Claude Code.

---

## Installation

### Option A: install script (project or global)
```bash
git clone https://github.com/<you>/blender-unity-skills.git
cd blender-unity-skills
./install.sh /path/to/your/project   # project-local: <project>/.claude/
./install.sh --global                # all projects:  ~/.claude/
```
This copies:
- `.claude/commands/*.md` → `<dest>/.claude/commands/`
- `scripts/`, `unity/`, `CLAUDE.md` → `<dest>/.claude/blender-unity-skills/`

It then offers to add `@.claude/blender-unity-skills/CLAUDE.md` to your project's `CLAUDE.md`, so the
shared rules always load. Every command restates the key rules too, so this step is optional.

### Option B: copy by hand
```bash
# project-local (use ~/.claude instead of ./.claude for global)
mkdir -p .claude/commands .claude/blender-unity-skills
cp -r /path/to/blender-unity-skills/.claude/commands/* .claude/commands/
cp -r /path/to/blender-unity-skills/{scripts,unity,CLAUDE.md} .claude/blender-unity-skills/
```

### Option C: Claude Code plugin
The repo includes `.claude-plugin/plugin.json` and a single-plugin `marketplace.json`:
```
/plugin marketplace add <you>/blender-unity-skills
/plugin install blender-unity-skills@blender-unity-skills
```

### The Unity bridge (automatic)
The first `/unity-*` or bridge command copies `unity/BlenderUnitySkills/` into your Unity project as
`Assets/BlenderUnitySkills/` (Editor tools, plus small optional runtime components). You can also copy it
yourself. It adds the menu **Tools ▸ Blender-Unity Skills** and the request bridge the commands use:

```
Claude ──writes──► <Project>/Temp/BUS/request.json   {"command":"scene_audit"}
Claude ──Unity MCP──► menu "Tools/Blender-Unity Skills/Run Request"
Unity  ──writes──► <Project>/Temp/BUS/result.json  +  console line "BUS_JSON:{…}"
```

---

## Repository layout
```
.claude/commands/              10 slash commands (Markdown)
CLAUDE.md                      global rules: MCP checks, token economy, confirm-before-destroy
scripts/                       Blender Python (bpy/bmesh), each prints one BUS_JSON line
  audit_mesh.py                loose parts · geometry health · shading · transforms/origin · budget
  fix_mesh.py                  confirmed fixes with automatic backup
  export_fbx.py                Unity-ready FBX, single or per-object batch (temporary centering)
  make_lods.py                 _LOD0/1/2 chains
  pivot_snap.py                origins, sockets, grid/rotation snapping
  blender_vr_optimize.py       VR audit / plan / apply (Low→Ultra)
unity/BlenderUnitySkills/
  Editor/                      request bridge, scene auditor, VR optimizer, asset ops,
                               VFX/SFX/options builders, FBX user-property importer
  Runtime/                     BUSVFXPool, BUSPooledEffect, BUSSpatialAudio,
                               BUSSettings, BUSSettingsApplier, BUSOptionsMenuUI
install.sh                     installer
.claude-plugin/                plugin + marketplace manifests
```

### Using the scripts without Claude
Every Blender script also runs headless:
```bash
blender --background scene.blend --python scripts/audit_mesh.py -- CaveRock
blender --background scene.blend --python scripts/blender_vr_optimize.py -- '{"mode":"plan","level":"high"}'
```

### `audit_mesh.py` output (abridged)
```json
{"object":"CaveRock","status":"FAIL",
 "issues":[{"severity":"FAIL","code":"LOOSE_PARTS","message":"2 tiny floating island(s), 1 stray vert(s)"},
           {"severity":"WARN","code":"NEEDS_SMOOTHING","message":"928/928 curved-surface edges are flat-shaded; suggest smooth_by_angle_30+weighted_normal"},
           {"severity":"FAIL","code":"UNAPPLIED_SCALE","message":"Scale is [2.0, 2.0, 2.0]"}],
 "loose_parts":{"island_count":3,"tiny_floating_islands":2,"isolated_verts":1,"...":"..."},
 "geometry":{"non_manifold_edges":0,"zero_area_faces":0,"duplicate_verts":0,"inside_out":false,"...":"..."},
 "shading":{"shading":"flat","looks_faceted":true,"suggested_fix":"smooth_by_angle_30+weighted_normal","...":"..."},
 "transforms":{"scale":[2,2,2],"dimensions_m":[4,4,4],"origin_placement":"off_center","...":"..."},
 "budget":{"tris":961,"material_slots":1,"uv_maps":1,"...":"..."}}
```

---

## Safety model
- **Read-only first:** every command audits before it changes anything.
- **Dry runs:** `plan` / `dry_run` modes show exactly what would change, with counts.
- **Backups:** Blender keeps `<name>_BUS_backup` objects and `<file>_pre_vr_<level>.blend` copies. Unity
  copies materials and scenes to `Assets/BUS_Backups/<timestamp>/` and uses one Undo group.
  Texture downsizing writes new files (Blender) or changes importer max size (Unity); originals are
  never overwritten.
- **Nothing is saved for you:** scenes and .blend files are left dirty so you can review, undo or save.

## Testing
The Blender scripts were tested headless against Blender 5.3 (`bpy` module) on generated scenes: edge
cases (no selection, non-mesh objects, edit mode, unsaved files) and every optimizer tier. The Unity
C# was compile-checked against the UnityEngine 2021.3 reference assemblies, plus stubs for
UnityEditor/uGUI, in both the pre-2023 and 2023+ API paths. Please open an issue with the `BUS_JSON`
output if something misbehaves in your setup.

## License
MIT. See [LICENSE](LICENSE).
