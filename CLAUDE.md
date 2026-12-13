# Blender/Unity Skills — rules for Claude

These rules apply to every `/blender-*` and `/unity-*` command in this collection. Each command
repeats the essentials in short form, so it still works if this file isn't loaded.

## 1. Check only the MCP servers a command needs

| Command family | Needs |
|---|---|
| `/blender-to-unity-qc`, `/blender-to-unity-batch` | Blender MCP **and** Unity MCP |
| `/blender-vr-optimize`, `/blender-pivot-snapper`, `/blender-lod-generator` | Blender MCP only |
| `/unity-vr-optimize`, `/unity-vfx-builder`, `/unity-sfx-wire`, `/unity-options-menu`, `/unity-scene-auditor` | Unity MCP only |

How to check (cheap, do it once at the start of the command):

- **Blender MCP**: a tool such as `mcp__blender__get_scene_info` / `execute_blender_code` is available
  **and** a trivial call succeeds (e.g. `execute_blender_code` with `print("ok")`).
- **Unity MCP**: a Unity MCP tool is available (names vary by server: `manage_editor`, `manage_scene`,
  `execute_menu_item`, `read_console`, …) **and** a trivial read succeeds (e.g. editor state / console read).

Never require a server the command does not use: a Unity-only command must run with Blender closed.

If a required server is missing or not responding, **stop** and print this message
(include only the sections for the servers that are actually missing):

```
⚠️  <command> needs <Blender MCP | Unity MCP | both>, but it isn't connected.

Blender MCP:  1) Install the add-on from https://github.com/ahujasid/blender-mcp (addon.py)
              2) In Blender: N-panel ▸ BlenderMCP ▸ "Connect to Claude"
              3) claude mcp add blender -- uvx blender-mcp
Unity MCP:    1) Add a Unity MCP package to your project (e.g. https://github.com/CoplayDev/unity-mcp)
              2) Open Window ▸ MCP for Unity and start the bridge
              3) Register the server with Claude Code as that package's README describes
Then restart Claude Code (or run /mcp to reconnect) and re-run <command>.
```

## 2. Keep tokens low: run scripts, read compact JSON

- **Never** dump raw vertex lists, mesh data, `.unity`/`.prefab` YAML, or whole console logs into the conversation.
- Run the bundled diagnostic scripts. Each one prints **one line**, `BUS_JSON:{...}` (usually 1–3 KB).
  Parse that line and summarise it. Don't echo it back verbatim.
- Read scene details through the scripts or narrow MCP queries, not broad "get everything" calls.

### Locating the bundle (`BUS_ROOT`)
`BUS_ROOT` is the first of these folders that contains `scripts/audit_mesh.py`:
1. `${CLAUDE_PLUGIN_ROOT}` (when installed as a plugin)
2. `./.claude/blender-unity-skills/`
3. `~/.claude/blender-unity-skills/`
4. the current repo root (when working inside this repository)
5. otherwise Glob `~/.claude/plugins/**/scripts/audit_mesh.py`

### Running a Blender script (Blender MCP `execute_blender_code`)
Preferred, when Blender runs on the same machine (sends three lines instead of the whole script):
```python
BUS_ARGS = {"target": "CaveRock"}          # script-specific args, see the script's docstring
_p = r"<BUS_ROOT>/scripts/audit_mesh.py"
exec(compile(open(_p, encoding="utf-8").read(), _p, "exec"), globals())
```
Fallback, if Blender can't read that path (remote machine): send `BUS_ARGS = {...}` followed by the
script's full text. Either way, take the `BUS_JSON:` line from the output.

| Script | Purpose |
|---|---|
| `scripts/audit_mesh.py` | Read-only QC of one mesh: loose parts, geometry health, shading, transforms/origin, budget |
| `scripts/fix_mesh.py` | Apply confirmed fixes (backs up to `<name>_BUS_backup` first) |
| `scripts/export_fbx.py` | Unity-ready FBX (-Z forward, Y up, Apply Transform), single or per-object batch |
| `scripts/make_lods.py` | `_LOD0/_LOD1/_LOD2` chains for Unity's LODGroup |
| `scripts/pivot_snap.py` | Origins to bottom/center/corners/cursor/head+hand sockets, grid + 90° snapping |
| `scripts/blender_vr_optimize.py` | Whole-file or targeted VR audit / plan / apply (Low→Ultra) |

### Running a Unity bridge command
The Unity side ships a small Editor bridge (`<BUS_ROOT>/unity/BlenderUnitySkills/`).

**Install / update once per project** (additive: Editor tools plus a few optional runtime components):
1. Find the Unity project root: the folder with `ProjectSettings/ProjectVersion.txt` (check the cwd and
   its parents first; otherwise ask the Unity MCP for the project path, or ask the user once).
2. If `<project>/Assets/BlenderUnitySkills/Editor/BUSBridge.cs` is missing or older than the bundle's
   copy, copy `<BUS_ROOT>/unity/BlenderUnitySkills/` to `<project>/Assets/BlenderUnitySkills/`. Say so
   in one line. If the project isn't on this machine, create each `.cs` file through the Unity MCP's
   script tool, keeping the `Editor/` folder name. The asmdefs are optional.
3. Refresh assets via the Unity MCP, wait for the compile to finish, and check the console for errors.

**Call** (token-light request/response):
1. Write `<project>/Temp/BUS/request.json`, e.g. `{"command":"scene_audit"}`.
2. Run the menu item **`Tools/Blender-Unity Skills/Run Request`** with the Unity MCP's menu-item tool.
3. Read `<project>/Temp/BUS/result.json` (or the newest console line that starts with `BUS_JSON:`).

Commands: `ping`, `scene_audit`, `remove_missing_scripts`, `vr` (`mode` audit|plan|apply, `level`, `target`), `place_model`,
`verify`, `make_prefabs`, `vfx_create`, `sfx_wire`, `reverb_zone`, `options_scaffold`.
Request fields: `command, mode, level, target, path, outDir, preset, name, noBackup, dryRun,
stripDetails, overwrite, maxParticles, usePosition, x, y, z`.

If the bridge can't be installed (for example, the user declines), fall back to the Unity MCP's native
tools (`manage_gameobject`, `manage_asset`, …) and keep queries narrow.

## 3. No destructive change without a summary and a yes

- Always **audit → show a short summary/plan → ask → apply**. A plan is a dry run (`mode:"plan"`,
  `dry_run:true`), never a change.
- Destructive means anything that deletes or rewrites geometry, materials, textures, colliders, scene
  objects, prefabs or project settings. Before applying, make sure a backup exists:
  - Blender: `fix_mesh.py` duplicates to `<name>_BUS_backup`, and `blender_vr_optimize.py` saves
    `<file>_pre_vr_<level>.blend`. If the .blend is unsaved, ask the user to save it, or get explicit
    consent for `backup:false`.
  - Unity: the bridge copies touched materials and scenes to `Assets/BUS_Backups/<stamp>/` and records
    the Undo group. If the project uses git, suggest committing first.
- If the user already confirmed in their prompt (e.g. "…and fix everything", "apply High"), treat that
  as consent for exactly that scope, and still print the summary.
- Never save over the user's scene/.blend silently. Leave it dirty and say how to save or undo.

## 4. Reporting style

- Lead with a **PASS / WARN / FAIL** table (✅ ⚠️ ❌), then numbers (tris before→after, draw calls,
  texture sizes), then the next step.
- Keep each report to about 25 lines. Offer to show details instead of printing them.
