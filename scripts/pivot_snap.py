"""
pivot_snap.py - Snap object origins (pivots) and align modular pieces to a grid.

Run inside Blender via Blender MCP `execute_blender_code`, with BUS_ARGS set first:

    BUS_ARGS = {
        "targets": None,          # list of names; None = selected objects (or the active object)
        "collection": None,       # or every mesh in this collection
        "mode": "bottom_center",  # see MODES below, or None to leave origins alone
        "grid": 0.0,              # > 0: snap locations to this grid in metres (e.g. 0.5, 1, 2, 4)
        "snap_rotation": False,   # True: round rotations to 90 deg steps
        "socket_name": None,      # override the empty's name for socket modes
        "dry_run": False,
    }

MODES
  bottom_center      floor props, furniture, modular walls (Unity: sits on y=0)
  center             pickups, physics props that spin around their middle
  top_center         hanging lamps, ceiling pieces
  back_bottom_center wall-mounted props (origin on the wall side, Blender +Y)
  corner_<xyz>       modular kits: each of x,y,z is n (min) or p (max), e.g. corner_nnn
  cursor             origin at the 3D cursor (manual grip/pivot point)
  socket_head        wearables (hats, helmets): origin at the bottom-center of the bbox, plus a
                     'Socket_Head' empty child at the origin (for attaching to the head bone)
  socket_hand        held items: origin at the grip, i.e. the 3D cursor if it is inside the bbox,
                     else 15 % along the longest axis from its min end, plus a 'Socket_Hand' empty

Geometry never moves in world space; only the origin and object transform change.
Prints exactly one line:  BUS_JSON:{...}
"""
import json
import sys

import bpy
from mathutils import Matrix, Vector

DEFAULTS = {"targets": None, "collection": None, "mode": "bottom_center", "grid": 0.0,
            "snap_rotation": False, "socket_name": None, "dry_run": False}
HALF_PI = 1.5707963267948966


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


def _bbox(me):
    if not len(me.vertices):
        return Vector((0, 0, 0)), Vector((0, 0, 0))
    xs = [v.co.x for v in me.vertices]
    ys = [v.co.y for v in me.vertices]
    zs = [v.co.z for v in me.vertices]
    return Vector((min(xs), min(ys), min(zs))), Vector((max(xs), max(ys), max(zs)))


def _pivot(obj, mode):
    """Return the new origin in the object's LOCAL space."""
    mn, mx = _bbox(obj.data)
    c = (mn + mx) * 0.5
    if mode in ("bottom_center", "socket_head"):
        return Vector((c.x, c.y, mn.z))
    if mode == "center":
        return c
    if mode == "top_center":
        return Vector((c.x, c.y, mx.z))
    if mode == "back_bottom_center":
        return Vector((c.x, mx.y, mn.z))
    if mode.startswith("corner_") and len(mode) == 10 and set(mode[7:]) <= {"n", "p"}:
        return Vector([(mn[i] if mode[7 + i] == "n" else mx[i]) for i in range(3)])
    cursor_local = obj.matrix_world.inverted() @ bpy.context.scene.cursor.location
    if mode == "cursor":
        return cursor_local
    if mode == "socket_hand":
        inside = all(mn[i] - 1e-4 <= cursor_local[i] <= mx[i] + 1e-4 for i in range(3))
        if inside:
            return cursor_local
        size = mx - mn
        ax = max(range(3), key=lambda i: size[i])
        p = c.copy()
        p[ax] = mn[ax] + size[ax] * 0.15
        return p
    raise ValueError("unknown mode '%s'" % mode)


def _set_origin(obj, p_local):
    if obj.data.users > 1:
        obj.data = obj.data.copy()
    obj.data.transform(Matrix.Translation(-p_local))
    obj.matrix_basis = obj.matrix_basis @ Matrix.Translation(p_local)
    obj.data.update()


def _socket(obj, name):
    sock = next((c for c in obj.children if c.name == name or c.name.startswith(name + ".")), None)
    if sock is None:
        sock = bpy.data.objects.new(name, None)
        sock.empty_display_type = "ARROWS"
        sock.empty_display_size = 0.05
        for col in obj.users_collection:
            col.objects.link(sock)
        sock.parent = obj
    sock.matrix_parent_inverse = Matrix.Identity(4)
    sock.matrix_basis = Matrix.Identity(4)
    return sock.name


def _targets(a):
    if a["collection"]:
        col = bpy.data.collections.get(a["collection"])
        if col is None:
            raise LookupError("Collection '%s' not found" % a["collection"])
        return [o for o in col.all_objects if o.type == "MESH"]
    if a["targets"]:
        out = []
        for n in a["targets"]:
            o = bpy.data.objects.get(n)
            if o is None:
                raise LookupError("Object '%s' not found" % n)
            out.append(o)
        return out
    sel = [o for o in bpy.context.selected_objects]
    if not sel and bpy.context.view_layer.objects.active:
        sel = [bpy.context.view_layer.objects.active]
    if not sel:
        raise LookupError("Nothing selected and no targets given")
    return sel


def run():
    a = _args()
    try:
        objs = _targets(a)
    except LookupError as exc:
        return {"status": "ERROR", "error": str(exc)}
    active = bpy.context.view_layer.objects.active
    if active is not None and active.mode != "OBJECT":
        bpy.ops.object.mode_set(mode="OBJECT")
    results, skipped = [], []
    mode = a["mode"]
    try:
        for o in objs:
            entry = {"object": o.name}
            if mode:
                if o.type != "MESH":
                    skipped.append(o.name)
                    continue
                p = _pivot(o, mode)
                entry["origin_shift_local"] = [round(x, 4) for x in p]
                if not a["dry_run"]:
                    _set_origin(o, p)
                    if mode in ("socket_head", "socket_hand"):
                        default = "Socket_Head" if mode == "socket_head" else "Socket_Hand"
                        entry["socket"] = _socket(o, a["socket_name"] or default)
            if a["grid"] and a["grid"] > 0 and o.parent is None:
                g = float(a["grid"])
                loc = o.matrix_basis.to_translation()
                if mode and a["dry_run"]:
                    loc = (o.matrix_basis @ Matrix.Translation(_pivot(o, mode))).to_translation()
                snapped = Vector([round(loc[i] / g) * g for i in range(3)])
                entry["grid_move"] = [round(snapped[i] - loc[i], 4) for i in range(3)]
                if not a["dry_run"]:
                    o.location = snapped
            if a["snap_rotation"]:
                rot = o.rotation_euler
                new = [round(r / HALF_PI) * HALF_PI for r in rot]
                entry["rotation_deg"] = [round(x * 57.29578) for x in new]
                if not a["dry_run"]:
                    o.rotation_mode = "XYZ"
                    o.rotation_euler = new
            results.append(entry)
        bpy.context.view_layer.update()
    except Exception as exc:
        return {"status": "ERROR", "error": "%s: %s" % (type(exc).__name__, exc), "results": results}
    return {"status": "DRY_RUN" if a["dry_run"] else "OK", "mode": mode, "grid": a["grid"],
            "count": len(results), "results": results[:40], "skipped_non_mesh": skipped[:20]}


BUS_RESULT = run()
print("BUS_JSON:" + json.dumps(BUS_RESULT, separators=(",", ":")))
