"""
make_lods.py - Build Unity LODGroup-ready LOD chains from Blender meshes.

Run inside Blender via Blender MCP `execute_blender_code`, with BUS_ARGS set first:

    BUS_ARGS = {
        "targets": ["CaveRock"],     # default = active object
        "ratios": [1.0, 0.5, 0.25],  # one entry per LOD level (LOD0 = 1.0)
        "min_tris": 64,              # never decimate a level below this
        "hide_source": True,         # hide the original after building the chain
        "dry_run": False,            # only estimate tris per level
    }

For each target it creates:
    <Name>_LODs           (Empty, at the source's transform)
      ├─ <Name>_LOD0      (copy of source, modifiers kept)
      ├─ <Name>_LOD1      (decimated, modifiers baked)
      └─ <Name>_LOD2      ...
Unity auto-creates a LODGroup when an FBX contains siblings named *_LOD0, *_LOD1...
The source object is never modified (only hidden if hide_source).
Prints exactly one line:  BUS_JSON:{...}
"""
import json
import sys

import bpy
from mathutils import Matrix

DEFAULTS = {"targets": None, "ratios": [1.0, 0.5, 0.25], "min_tris": 64,
            "hide_source": True, "dry_run": False}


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


def _eval_tris(obj):
    dg = bpy.context.evaluated_depsgraph_get()
    ev = obj.evaluated_get(dg)
    me = ev.to_mesh()
    me.calc_loop_triangles()
    n = len(me.loop_triangles)
    ev.to_mesh_clear()
    return n


def _bake(obj):
    """Replace obj.data with its evaluated mesh and drop modifiers (no bpy.ops needed)."""
    bpy.context.view_layer.update()
    dg = bpy.context.evaluated_depsgraph_get()
    new_me = bpy.data.meshes.new_from_object(obj.evaluated_get(dg), preserve_all_data_layers=True, depsgraph=dg)
    old = obj.data
    obj.modifiers.clear()
    obj.data = new_me
    if old.users == 0:
        bpy.data.meshes.remove(old)


def build(src, a):
    base = src.name
    for suffix in ("_LOD0", "_LOD1", "_LOD2", "_LOD3"):
        if base.endswith(suffix):
            base = base[: -len(suffix)]
    src_tris = _eval_tris(src)
    plan = []
    for i, r in enumerate(a["ratios"]):
        r = float(r)
        if i > 0 and src_tris * r < a["min_tris"]:
            r = min(1.0, a["min_tris"] / max(src_tris, 1))
        plan.append({"lod": i, "ratio": round(r, 3), "est_tris": int(src_tris * r)})
    if a["dry_run"]:
        return {"source": src.name, "source_tris": src_tris, "levels": plan}

    if bpy.data.objects.get(base + "_LODs"):
        return {"source": src.name, "error": "'%s_LODs' already exists - delete it or rename first" % base}

    cols = list(src.users_collection) or [bpy.context.scene.collection]
    root = bpy.data.objects.new(base + "_LODs", None)
    root.empty_display_type = "PLAIN_AXES"
    for c in cols:
        c.objects.link(root)
    root.parent = src.parent
    root.matrix_parent_inverse = src.matrix_parent_inverse.copy()
    root.matrix_basis = src.matrix_basis.copy()

    levels = []
    for p in plan:
        lod = src.copy()
        lod.data = src.data.copy()
        lod.name = "%s_LOD%d" % (base, p["lod"])
        lod.animation_data_clear()
        for c in cols:
            c.objects.link(lod)
        lod.parent = root
        lod.matrix_parent_inverse = Matrix.Identity(4)
        lod.matrix_basis = Matrix.Identity(4)
        lod.hide_set(False)
        lod.hide_render = False
        if p["lod"] > 0 and p["ratio"] < 0.999:
            m = lod.modifiers.new("BUS_Decimate", "DECIMATE")
            m.decimate_type = "COLLAPSE"
            m.ratio = p["ratio"]
            m.use_collapse_triangulate = True
            _bake(lod)
        if p["lod"] > 0:
            lod.hide_set(True)  # keep the viewport readable; Unity ignores hide state
        levels.append({"name": lod.name, "ratio": p["ratio"], "tris": _eval_tris(lod)})
    if a["hide_source"]:
        src.hide_set(True)
        src.hide_render = True
    return {"source": src.name, "source_tris": src_tris, "root": root.name, "levels": levels}


def run():
    a = _args()
    vl = bpy.context.view_layer
    if a["targets"]:
        objs = [bpy.data.objects.get(n) for n in a["targets"]]
        missing = [n for n, o in zip(a["targets"], objs) if o is None]
        if missing:
            return {"status": "ERROR", "error": "Not found: %s" % ", ".join(missing)}
    else:
        objs = [vl.objects.active] if vl.objects.active else []
    if not objs:
        return {"status": "ERROR", "error": "No active object and no targets given"}
    bad = [o.name for o in objs if o.type != "MESH"]
    if bad:
        return {"status": "ERROR", "error": "Not meshes: %s" % ", ".join(bad)}
    active = vl.objects.active
    if active is not None and active.mode != "OBJECT":
        bpy.ops.object.mode_set(mode="OBJECT")
    out = []
    try:
        for o in objs:
            out.append(build(o, a))
    except Exception as exc:
        return {"status": "ERROR", "error": "%s: %s" % (type(exc).__name__, exc), "results": out}
    errors = sum(1 for r in out if "error" in r)
    if a["dry_run"]:
        status = "DRY_RUN"
    elif errors == len(out):
        status = "ERROR"
    else:
        status = "PARTIAL" if errors else "OK"
    return {"status": status, "results": out}


BUS_RESULT = run()
print("BUS_JSON:" + json.dumps(BUS_RESULT, separators=(",", ":")))
