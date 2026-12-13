"""
fix_mesh.py - Apply confirmed QC fixes to one Blender mesh object.

Run inside Blender via Blender MCP `execute_blender_code`, with BUS_ARGS set first:

    BUS_ARGS = {
        "target": "Rock_A",          # optional, default = active object
        "ops": ["delete_loose", "merge_by_distance", "dissolve_degenerate",
                "recalc_normals", "apply_transforms", "smooth",
                "origin_bottom_center"],
        "backup": True,              # duplicate to '<name>_BUS_backup' (hidden) first
        "loose_max_pct": 2.0,        # islands smaller than this % of tris are deleted
        "merge_dist": 0.0001,
        "smooth_angle": 30.0,
        "weighted_normals": None,    # None = auto (tris > 200), True/False to force
    }

Ops (applied in the order given):
  delete_loose          remove tiny floating islands, stray verts and face-less edges
  merge_by_distance     weld duplicate verts
  dissolve_degenerate   remove zero-area faces / zero-length edges
  recalc_normals        make normals consistent and outward
  apply_transforms      bake rotation + scale into the mesh (location kept)
  smooth                smooth shading + sharp edges by angle (+ weighted normals)
  flat                  flat shading on every face
  origin_<mode>         move origin without moving geometry. Modes:
                        bottom_center, center, top_center, back_bottom_center,
                        world_zero, corner_<x><y><z> where each of x,y,z is
                        'n' (min) or 'p' (max), e.g. corner_nnn

Prints exactly one line:  BUS_JSON:{...}  (before/after counts per op).
The object's mode is restored afterwards.
"""
import json
import math
import sys

import bpy
import bmesh
from mathutils import Matrix, Vector

DEFAULTS = {
    "target": None,
    "ops": [],
    "backup": True,
    "loose_max_pct": 2.0,
    "merge_dist": 0.0001,
    "smooth_angle": 30.0,
    "weighted_normals": None,
}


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


def _counts(me):
    me.calc_loop_triangles()
    return {"verts": len(me.vertices), "tris": len(me.loop_triangles)}


def _islands(bm):
    bm.verts.ensure_lookup_table()
    bm.verts.index_update()
    seen = set()
    out = []
    for v in bm.verts:
        if v.index in seen:
            continue
        stack, comp = [v], []
        seen.add(v.index)
        while stack:
            c = stack.pop()
            comp.append(c)
            for e in c.link_edges:
                o = e.other_vert(c)
                if o.index not in seen:
                    seen.add(o.index)
                    stack.append(o)
        out.append(comp)
    return out


def op_delete_loose(bm, obj, a):
    total = sum(max(len(f.verts) - 2, 1) for f in bm.faces) or 1
    islands = _islands(bm)
    tri = []
    for comp in islands:
        faces = {f for v in comp for f in v.link_faces}
        tri.append(sum(max(len(f.verts) - 2, 1) for f in faces))
    main = max(range(len(islands)), key=lambda i: tri[i]) if islands else -1
    kill = set()
    removed_islands = 0
    for i, comp in enumerate(islands):
        if i == main:
            continue
        if 100.0 * tri[i] / total < a["loose_max_pct"]:
            kill.update(comp)
            removed_islands += 1
    loose_edges = [e for e in bm.edges if not e.link_faces and e.verts[0] not in kill]
    if kill:
        bmesh.ops.delete(bm, geom=list(kill), context="VERTS")
    if loose_edges:
        bmesh.ops.delete(bm, geom=[e for e in loose_edges if e.is_valid], context="EDGES")
    stray = [v for v in bm.verts if not v.link_edges]
    if stray:
        bmesh.ops.delete(bm, geom=stray, context="VERTS")
    return {"islands_removed": removed_islands, "loose_edges_removed": len(loose_edges)}


def op_merge_by_distance(bm, obj, a):
    before = len(bm.verts)
    bmesh.ops.remove_doubles(bm, verts=bm.verts[:], dist=a["merge_dist"])
    return {"verts_merged": before - len(bm.verts)}


def op_dissolve_degenerate(bm, obj, a):
    before = len(bm.faces)
    bmesh.ops.dissolve_degenerate(bm, edges=bm.edges[:], dist=1e-6)
    zero = [f for f in bm.faces if f.calc_area() < 1e-8]
    if zero:
        bmesh.ops.delete(bm, geom=zero, context="FACES_ONLY")
    return {"faces_removed": before - len(bm.faces)}


def op_recalc_normals(bm, obj, a):
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    return {"faces": len(bm.faces)}


def op_smooth(bm, obj, a):
    thr = math.radians(a["smooth_angle"])
    for f in bm.faces:
        f.smooth = True
    sharp = 0
    for e in bm.edges:
        if len(e.link_faces) == 2:
            try:
                is_sharp = e.calc_face_angle() >= thr
            except ValueError:
                is_sharp = False
        else:
            is_sharp = False  # boundary / wire edges: leave smooth
        e.smooth = not is_sharp
        sharp += is_sharp
    return {"sharp_edges_marked": sharp, "angle_deg": a["smooth_angle"]}


def op_flat(bm, obj, a):
    for f in bm.faces:
        f.smooth = False
    return {"faces": len(bm.faces)}


BMESH_OPS = {
    "delete_loose": op_delete_loose,
    "merge_by_distance": op_merge_by_distance,
    "dissolve_degenerate": op_dissolve_degenerate,
    "recalc_normals": op_recalc_normals,
    "smooth": op_smooth,
    "flat": op_flat,
}


def _ensure_single_user(obj):
    if obj.data.users > 1:
        obj.data = obj.data.copy()
        return True
    return False


def op_apply_transforms(obj, a):
    """Bake rotation+scale into mesh data; keep world location. Works without bpy.ops."""
    made_single = _ensure_single_user(obj)
    basis = obj.matrix_basis.copy()
    loc, rot, scale = basis.decompose()
    rs = Matrix.LocRotScale(None, rot, scale)
    obj.data.transform(rs)
    if rs.determinant() < 0:
        obj.data.flip_normals()
    obj.matrix_basis = Matrix.Translation(loc)
    obj.data.update()
    bpy.context.view_layer.update()  # refresh matrix_world for later ops
    return {"baked_scale": [round(s, 4) for s in scale], "made_single_user": made_single,
            "flipped_for_negative_scale": rs.determinant() < 0}


def _local_bbox(me):
    if not len(me.vertices):
        return Vector((0, 0, 0)), Vector((0, 0, 0))
    xs = [v.co.x for v in me.vertices]
    ys = [v.co.y for v in me.vertices]
    zs = [v.co.z for v in me.vertices]
    return Vector((min(xs), min(ys), min(zs))), Vector((max(xs), max(ys), max(zs)))


def op_origin(obj, a, mode):
    """Move the origin to a bbox-relative point (local space) without moving geometry."""
    _ensure_single_user(obj)
    me = obj.data
    mn, mx = _local_bbox(me)
    c = (mn + mx) * 0.5
    if mode == "bottom_center":
        p = Vector((c.x, c.y, mn.z))
    elif mode == "center":
        p = c
    elif mode == "top_center":
        p = Vector((c.x, c.y, mx.z))
    elif mode == "back_bottom_center":  # Blender -Y is "front", so +Y is back
        p = Vector((c.x, mx.y, mn.z))
    elif mode == "world_zero":
        bpy.context.view_layer.update()
        p = obj.matrix_world.inverted() @ Vector((0, 0, 0))
    elif mode.startswith("corner_") and len(mode) == 10 and set(mode[7:]) <= {"n", "p"}:
        p = Vector([(mn[i] if mode[7 + i] == "n" else mx[i]) for i in range(3)])
    else:
        raise ValueError("unknown origin mode '%s'" % mode)
    me.transform(Matrix.Translation(-p))
    # Use matrix_basis (always current) - matrix_world can be stale until a depsgraph update.
    obj.matrix_basis = obj.matrix_basis @ Matrix.Translation(p)
    me.update()
    bpy.context.view_layer.update()
    return {"mode": mode, "shift_local": [round(x, 4) for x in p]}


def _backup(obj):
    name = obj.name + "_BUS_backup"
    old = bpy.data.objects.get(name)
    if old is not None:
        return {"backup": name, "note": "existing backup kept"}
    dup = obj.copy()
    dup.data = obj.data.copy()
    dup.name = name
    for col in obj.users_collection:
        col.objects.link(dup)
    dup.hide_set(True)
    dup.hide_render = True
    return {"backup": name}


def run():
    a = _args()
    name = a.get("target")
    obj = bpy.data.objects.get(name) if name else bpy.context.view_layer.objects.active
    if obj is None:
        return {"status": "ERROR", "error": ("Object '%s' not found" % name) if name else "No active object"}
    if obj.type != "MESH":
        return {"status": "ERROR", "object": obj.name, "error": "'%s' is %s, not MESH" % (obj.name, obj.type)}
    if not a["ops"]:
        return {"status": "ERROR", "object": obj.name, "error": "No ops requested"}

    prev_mode = obj.mode
    prev_active = bpy.context.view_layer.objects.active
    result = {"object": obj.name, "ops": []}
    try:
        if prev_mode != "OBJECT":
            bpy.context.view_layer.objects.active = obj
            bpy.ops.object.mode_set(mode="OBJECT")
        if a["backup"]:
            result.update(_backup(obj))
        result["before"] = _counts(obj.data)
        for op in a["ops"]:
            if op in BMESH_OPS:
                _ensure_single_user(obj)
                bm = bmesh.new()
                try:
                    bm.from_mesh(obj.data)
                    info = BMESH_OPS[op](bm, obj, a)
                    bm.to_mesh(obj.data)
                finally:
                    bm.free()
                obj.data.update()
            elif op == "apply_transforms":
                info = op_apply_transforms(obj, a)
            elif op.startswith("origin_"):
                info = op_origin(obj, a, op[len("origin_"):])
            else:
                info = {"skipped": "unknown op"}
            if op == "smooth":
                wn = a["weighted_normals"]
                if wn is None:
                    wn = result["before"]["tris"] > 200
                if wn and not any(m.type == "WEIGHTED_NORMAL" for m in obj.modifiers):
                    m = obj.modifiers.new("BUS_WeightedNormal", "WEIGHTED_NORMAL")
                    m.keep_sharp = True
                    info["weighted_normal_modifier"] = True
                if hasattr(obj.data, "use_auto_smooth"):  # Blender < 4.1
                    obj.data.use_auto_smooth = True
                    obj.data.auto_smooth_angle = math.radians(a["smooth_angle"])
            result["ops"].append({"op": op, **info})
        result["after"] = _counts(obj.data)
        result["status"] = "OK"
    except Exception as exc:
        result["status"] = "ERROR"
        result["error"] = "%s: %s" % (type(exc).__name__, exc)
    finally:
        try:
            if prev_mode != "OBJECT" and obj.mode != prev_mode:
                bpy.context.view_layer.objects.active = obj
                bpy.ops.object.mode_set(mode=prev_mode)
            bpy.context.view_layer.objects.active = prev_active
        except Exception:
            pass
    return result


BUS_RESULT = run()
print("BUS_JSON:" + json.dumps(BUS_RESULT, separators=(",", ":")))
