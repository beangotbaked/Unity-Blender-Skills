"""
export_fbx.py - Unity-ready FBX export (single object or batch per collection).

Run inside Blender via Blender MCP `execute_blender_code`, with BUS_ARGS set first:

    BUS_ARGS = {
        "out_dir": "/abs/path/UnityProject/Assets/Art/Models",   # required
        "targets": ["Rock_A"],    # optional object names; default = active object
        "collection": None,       # or a collection name: export each top-level object separately
        "center": False,          # batch: temporarily move each root to (0,0,0) while exporting
        "single_file": None,      # optional "Props.fbx": export all targets into one file
        "apply_modifiers": True,
        "include_children": True,
        "dry_run": False,         # list what would be written, export nothing
    }

FBX settings: Forward -Z, Up Y, Apply Unit, FBX_SCALE_UNITS, Apply Transform
(bake_space_transform), no leaf bones, face smoothing exported. These import into
Unity with rotation (0,0,0) and scale (1,1,1).

Selection, active object, mode and object locations are restored afterwards.
Prints exactly one line:  BUS_JSON:{...}
"""
import json
import os
import re
import sys

import bpy
from mathutils import Matrix

DEFAULTS = {
    "out_dir": None,
    "targets": None,
    "collection": None,
    "center": False,
    "single_file": None,
    "apply_modifiers": True,
    "include_children": True,
    "dry_run": False,
}

FBX_KW = dict(
    axis_forward="-Z",
    axis_up="Y",
    apply_unit_scale=True,
    apply_scale_options="FBX_SCALE_UNITS",
    bake_space_transform=True,
    object_types={"MESH", "ARMATURE", "EMPTY"},
    mesh_smooth_type="FACE",
    use_tspace=True,
    use_custom_props=True,   # carries bus_static / bus_cast_shadows to Unity (BUSUserPropsPostprocessor)
    add_leaf_bones=False,
    path_mode="AUTO",
    embed_textures=False,
)


def _args():
    a = dict(DEFAULTS)
    a.update(globals().get("BUS_ARGS") or {})
    if "--" in sys.argv:
        rest = sys.argv[sys.argv.index("--") + 1:]
        if rest:
            try:
                a.update(json.loads(rest[0]))
            except ValueError:
                pass
    return a


def _safe(name):
    return re.sub(r"[^A-Za-z0-9_.-]+", "_", name).strip("._") or "Object"


def _descendants(obj):
    out = [obj]
    for c in obj.children:
        out.extend(_descendants(c))
    return out


def _tris(objs):
    n = 0
    dg = bpy.context.evaluated_depsgraph_get()
    for o in objs:
        if o.type != "MESH":
            continue
        ev = o.evaluated_get(dg)
        me = ev.to_mesh()
        me.calc_loop_triangles()
        n += len(me.loop_triangles)
        ev.to_mesh_clear()
    return n


def _resolve(a):
    if a["collection"]:
        col = bpy.data.collections.get(a["collection"])
        if col is None:
            raise LookupError("Collection '%s' not found" % a["collection"])
        # roots = objects in the collection (recursively) whose parent is not also in it
        objs = set(col.all_objects)
        return [o for o in col.all_objects if o.parent not in objs and o.type in {"MESH", "ARMATURE", "EMPTY"}]
    if a["targets"]:
        out = []
        for n in a["targets"]:
            o = bpy.data.objects.get(n)
            if o is None:
                raise LookupError("Object '%s' not found" % n)
            out.append(o)
        return out
    o = bpy.context.view_layer.objects.active
    if o is None:
        raise LookupError("No active object and no targets given")
    return [o]


def _export(objs, path, a):
    for o in bpy.context.view_layer.objects:
        o.select_set(False)
    for o in objs:
        if o.name in bpy.context.view_layer.objects:
            o.hide_set(False)
            o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    bpy.ops.export_scene.fbx(filepath=path, use_selection=True,
                             use_mesh_modifiers=a["apply_modifiers"], **FBX_KW)


def run():
    a = _args()
    if not a["out_dir"]:
        return {"status": "ERROR", "error": "BUS_ARGS['out_dir'] is required (absolute path)"}
    out_dir = os.path.abspath(bpy.path.abspath(a["out_dir"]))
    try:
        roots = _resolve(a)
    except LookupError as exc:
        return {"status": "ERROR", "error": str(exc)}
    if not roots:
        return {"status": "ERROR", "error": "Nothing to export"}

    vl = bpy.context.view_layer
    prev_active = vl.objects.active
    prev_sel = [o for o in vl.objects if o.select_get()]
    prev_hidden = {o.name: o.hide_get() for o in vl.objects}
    if prev_active is not None and prev_active.mode != "OBJECT":
        bpy.ops.object.mode_set(mode="OBJECT")
    moved = {}
    files = []
    try:
        if not a["dry_run"]:
            os.makedirs(out_dir, exist_ok=True)
        groups = []
        if a["single_file"]:
            objs = []
            for r in roots:
                objs.extend(_descendants(r) if a["include_children"] else [r])
            groups.append((a["single_file"] if a["single_file"].lower().endswith(".fbx") else a["single_file"] + ".fbx", roots, objs))
        else:
            for r in roots:
                objs = _descendants(r) if a["include_children"] else [r]
                groups.append((_safe(r.name) + ".fbx", [r], objs))

        for fname, grp_roots, objs in groups:
            path = os.path.join(out_dir, fname)
            if a["center"]:
                for r in grp_roots:
                    if r.name not in moved:
                        moved[r.name] = r.matrix_basis.copy()
                        r.matrix_basis = Matrix.Translation(-r.matrix_basis.to_translation()) @ r.matrix_basis
                bpy.context.view_layer.update()
            info = {"file": path, "roots": [r.name for r in grp_roots],
                    "objects": len(objs), "tris": _tris(objs)}
            if not a["dry_run"]:
                _export(objs, path, a)
                info["bytes"] = os.path.getsize(path) if os.path.exists(path) else 0
            if a["center"] and not a["single_file"]:
                for r in grp_roots:
                    r.matrix_basis = moved.pop(r.name)
            files.append(info)
        return {"status": "OK" if not a["dry_run"] else "DRY_RUN", "out_dir": out_dir,
                "count": len(files), "files": files,
                "settings": {"forward": "-Z", "up": "Y", "apply_transform": True, "apply_unit": True}}
    except Exception as exc:
        return {"status": "ERROR", "error": "%s: %s" % (type(exc).__name__, exc), "files": files}
    finally:
        for n, m in moved.items():
            o = bpy.data.objects.get(n)
            if o is not None:
                o.matrix_basis = m
        for o in vl.objects:
            o.select_set(False)
            if o.name in prev_hidden:
                o.hide_set(prev_hidden[o.name])
        for o in prev_sel:
            if o.name in vl.objects:
                o.select_set(True)
        vl.objects.active = prev_active


BUS_RESULT = run()
print("BUS_JSON:" + json.dumps(BUS_RESULT, separators=(",", ":")))
