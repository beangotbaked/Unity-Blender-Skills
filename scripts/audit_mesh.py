"""
audit_mesh.py - Blender mesh QC audit (compact JSON report).

Run inside Blender (via Blender MCP `execute_blender_code`, or
`blender --background file.blend --python scripts/audit_mesh.py -- [ObjectName]`).

Behaviour:
  * Audits the object named by BUS_ARGS = {"target": "Name"} (or the legacy
    AUDIT_TARGET global, or the first arg after `--` on the CLI), otherwise the
    active object.
  * Read-only: never changes geometry, selection or mode. In edit mode the
    pending edits are synced and a *copy* of the edit-mesh is audited.
  * Always prints exactly one line:  BUS_JSON:{...}
    and also leaves the dict in the global `BUS_RESULT` when exec'd.

Report keys: object, status (PASS/WARN/FAIL/ERROR), issues[], loose_parts,
geometry, shading, transforms, budget.
"""
import json
import math
import sys

import bpy
import bmesh
from mathutils import Vector

# ---- tunables ---------------------------------------------------------------
SHARP_ANGLE_DEG = 30.0        # edges sharper than this are "hard" edges
FACET_SMOOTH_DEG = 40.0       # adjacent-face angle below this on a flat-shaded face = looks faceted
ZERO_AREA_EPS = 1e-8
DUP_VERT_EPS = 1e-5
MAX_LOOSE_LIST = 25           # cap list sizes to keep output compact
FLAT_FACET_RATIO = 0.35       # >35% of "should be smooth" edges on flat faces => needs smoothing
ORIGIN_TOL_FRAC = 0.05        # origin within 5% of bbox extents counts as aligned


def _target_name():
    args = globals().get("BUS_ARGS") or {}
    name = args.get("target") or globals().get("AUDIT_TARGET")
    if name:
        return name
    if "--" in sys.argv:
        rest = sys.argv[sys.argv.index("--") + 1:]
        if rest:
            return rest[0]
    return None


def _round(v, n=4):
    return round(float(v), n)


def _vec(v, n=4):
    return [_round(c, n) for c in v]


def _resolve_object():
    name = _target_name()
    if name:
        obj = bpy.data.objects.get(name)
        if obj is None:
            return None, f"Object '{name}' not found"
        return obj, None
    obj = bpy.context.view_layer.objects.active
    if obj is None:
        sel = list(bpy.context.selected_objects)
        if sel:
            obj = sel[0]
    if obj is None:
        return None, "No active or selected object"
    return obj, None


def _find_islands(bm):
    """Connected components over verts via edges. Returns list of vert-index lists."""
    bm.verts.ensure_lookup_table()
    seen = set()
    islands = []
    for v in bm.verts:
        if v.index in seen:
            continue
        stack = [v]
        seen.add(v.index)
        comp = []
        while stack:
            cur = stack.pop()
            comp.append(cur.index)
            for e in cur.link_edges:
                other = e.other_vert(cur)
                if other.index not in seen:
                    seen.add(other.index)
                    stack.append(other)
        islands.append(comp)
    return islands


def _audit_loose(bm, tri_total):
    islands = _find_islands(bm)
    isolated = [v.index for v in bm.verts if not v.link_edges]
    loose_edges = [e.index for e in bm.edges if not e.link_faces]
    # per-island face counts
    vert_island = {}
    for i, comp in enumerate(islands):
        for vi in comp:
            vert_island[vi] = i
    face_counts = [0] * len(islands)
    tri_counts = [0] * len(islands)
    for f in bm.faces:
        i = vert_island[f.verts[0].index]
        face_counts[i] += 1
        tri_counts[i] += max(len(f.verts) - 2, 1)
    order = sorted(range(len(islands)), key=lambda i: tri_counts[i], reverse=True)
    main = order[0] if order else None
    stray = []
    for i in order[1:]:
        stray.append({
            "island": i,
            "verts": len(islands[i]),
            "faces": face_counts[i],
            "tris": tri_counts[i],
            "pct_of_mesh": _round(100.0 * tri_counts[i] / max(tri_total, 1), 2),
        })
    # "floating" = tiny islands (<2% tris) - likely junk; larger ones are probably intentional parts
    tiny = [s for s in stray if s["pct_of_mesh"] < 2.0]
    return {
        "island_count": len(islands),
        "main_island_tris": tri_counts[main] if main is not None else 0,
        "stray_islands": stray[:MAX_LOOSE_LIST],
        "stray_island_total": len(stray),
        "tiny_floating_islands": len(tiny),
        "isolated_verts": len(isolated),
        "loose_edges_no_face": len(loose_edges),
    }


def _audit_geometry(bm):
    bm.normal_update()
    non_manifold = [e for e in bm.edges if not e.is_manifold]
    boundary = [e for e in non_manifold if e.is_boundary]
    wire = [e for e in non_manifold if e.is_wire]
    multi = [e for e in non_manifold if not e.is_boundary and not e.is_wire]
    zero_area = [f for f in bm.faces if f.calc_area() < ZERO_AREA_EPS]
    zero_len = [e for e in bm.edges if e.calc_length() < ZERO_AREA_EPS]

    # duplicate verts via spatial hash
    inv = 1.0 / DUP_VERT_EPS
    buckets = {}
    dup = 0
    for v in bm.verts:
        key = (round(v.co.x * inv), round(v.co.y * inv), round(v.co.z * inv))
        if key in buckets:
            dup += 1
        else:
            buckets[key] = v.index

    # flipped normals: only meaningful for closed meshes. Compare each face normal
    # with the direction from the mesh centroid; majority wins, minority is "flipped".
    flipped = 0
    inconsistent = 0
    closed = len(non_manifold) == 0 and len(bm.faces) > 0
    if bm.faces:
        # winding consistency: neighbouring manifold faces should traverse the shared edge in opposite order
        for e in bm.edges:
            if e.is_manifold and len(e.link_faces) == 2:
                if not e.is_contiguous:
                    inconsistent += 1
        if closed:
            # signed volume: negative => whole mesh inside-out
            vol = 0.0
            for f in bm.faces:
                vs = f.verts
                for i in range(1, len(vs) - 1):
                    vol += vs[0].co.dot(vs[i].co.cross(vs[i + 1].co))
            vol /= 6.0
            inside_out = vol < 0
            if inside_out:
                flipped = len(bm.faces)
        else:
            inside_out = False
    else:
        inside_out = False

    ngons = sum(1 for f in bm.faces if len(f.verts) > 4)
    return {
        "non_manifold_edges": len(multi) + len(wire),
        "ngons": ngons,
        "boundary_edges": len(boundary),
        "zero_area_faces": len(zero_area),
        "zero_length_edges": len(zero_len),
        "duplicate_verts": dup,
        "inconsistent_normal_edges": inconsistent,
        "closed_mesh": closed,
        "inside_out": inside_out,
        "flipped_faces_est": flipped if inside_out else inconsistent,
    }


def _audit_shading(me, bm):
    thr = math.radians(SHARP_ANGLE_DEG)
    facet = math.radians(FACET_SMOOTH_DEG)
    smooth_faces = sum(1 for p in me.polygons if p.use_smooth)
    total = len(me.polygons)
    flat_faces = total - smooth_faces

    # Curved-surface heuristic: edges between two faces with a *small* dihedral angle
    # (surface is curved, not a hard edge) where either face is flat-shaded => faceted look.
    gentle = 0
    gentle_on_flat = 0
    sharp = 0
    marked_sharp = sum(1 for e in me.edges if getattr(e, "use_edge_sharp", False))
    for e in bm.edges:
        if len(e.link_faces) != 2:
            continue
        try:
            ang = e.calc_face_angle()
        except ValueError:
            continue
        if ang >= thr:
            sharp += 1
        elif ang > math.radians(2.0):
            gentle += 1
            f1, f2 = e.link_faces
            if not (f1.smooth and f2.smooth):
                gentle_on_flat += 1
    ratio = gentle_on_flat / gentle if gentle else 0.0
    needs_smooth = gentle >= 8 and ratio > FLAT_FACET_RATIO

    has_custom = bool(getattr(me, "has_custom_normals", False))
    has_weighted = False
    obj = None
    for o in bpy.data.objects:
        if o.data is me:
            obj = o
            break
    if obj is not None:
        has_weighted = any(m.type == "WEIGHTED_NORMAL" for m in obj.modifiers)
    suggestion = "none"
    if needs_smooth:
        suggestion = "smooth_by_angle_%d" % int(SHARP_ANGLE_DEG)
        if total > 200:
            suggestion += "+weighted_normal"
    return {
        "smooth_faces": smooth_faces,
        "flat_faces": flat_faces,
        "shading": "smooth" if flat_faces == 0 and total else ("flat" if smooth_faces == 0 else "mixed"),
        "sharp_angle_threshold_deg": SHARP_ANGLE_DEG,
        "sharp_edges_by_angle": sharp,
        "edges_marked_sharp": marked_sharp,
        "gentle_edges": gentle,
        "gentle_edges_on_flat_faces": gentle_on_flat,
        "looks_faceted": needs_smooth,
        "has_custom_normals": has_custom,
        "has_weighted_normal_modifier": has_weighted,
        "suggested_fix": suggestion,
    }


def _audit_transforms(obj, me):
    eps = 1e-4
    scale = tuple(obj.scale)
    unapplied_scale = any(abs(s - 1.0) > eps for s in scale)
    rot = tuple(obj.rotation_euler) if obj.rotation_mode != "QUATERNION" else tuple(obj.rotation_quaternion.to_euler())
    unapplied_rot = any(abs(r) > eps for r in rot)
    neg_scale = any(s < 0 for s in scale)

    dims = tuple(obj.dimensions)  # world-scaled by object scale
    # bbox in local space for origin analysis
    if len(me.vertices):
        xs = [v.co.x for v in me.vertices]
        ys = [v.co.y for v in me.vertices]
        zs = [v.co.z for v in me.vertices]
        mn = Vector((min(xs), min(ys), min(zs)))
        mx = Vector((max(xs), max(ys), max(zs)))
    else:
        mn = mx = Vector((0, 0, 0))
    size = mx - mn
    center = (mn + mx) * 0.5
    tol = [max(size[i] * ORIGIN_TOL_FRAC, 1e-4) for i in range(3)]
    at_center_xy = abs(center.x) <= tol[0] and abs(center.y) <= tol[1]
    at_bottom = abs(mn.z) <= tol[2]
    at_center_z = abs(center.z) <= tol[2]
    if at_center_xy and at_bottom:
        placement = "bottom_center"
    elif at_center_xy and at_center_z:
        placement = "geometric_center"
    elif at_center_xy:
        placement = "center_xy_offset_z"
    else:
        placement = "off_center"

    unit_scale = bpy.context.scene.unit_settings.scale_length
    return {
        "scale": _vec(scale),
        "rotation_euler_deg": [_round(math.degrees(r), 2) for r in rot],
        "unapplied_scale": unapplied_scale,
        "unapplied_rotation": unapplied_rot,
        "negative_scale": neg_scale,
        "has_parent": obj.parent is not None,
        "dimensions_m": _vec([d * unit_scale for d in dims], 3),
        "unit_scale_length": _round(unit_scale, 6),
        "bbox_local_min": _vec(mn),
        "bbox_local_max": _vec(mx),
        "origin_placement": placement,
        "origin_offset_from_bbox_center": _vec(-center),
    }


def _audit_budget(obj, me):
    me.calc_loop_triangles()
    tris = len(me.loop_triangles)
    mats = [s.material.name if s.material else None for s in obj.material_slots]
    empty_slots = sum(1 for m in mats if m is None)
    uvs = [uv.name for uv in me.uv_layers]
    return {
        "tris": tris,
        "verts": len(me.vertices),
        "faces": len(me.polygons),
        "material_slots": len(mats),
        "empty_material_slots": empty_slots,
        "materials": [m for m in mats if m][:10],
        "uv_maps": len(uvs),
        "uv_map_names": uvs[:4],
        "modifiers": [m.type for m in obj.modifiers][:10],
    }


def _evaluate(report):
    """Turn the numbers into a Pass/Warn/Fail checklist."""
    issues = []

    def add(sev, code, msg):
        issues.append({"severity": sev, "code": code, "message": msg})

    L, G, S, T, B = (report[k] for k in ("loose_parts", "geometry", "shading", "transforms", "budget"))
    if L["tiny_floating_islands"] or L["isolated_verts"]:
        add("FAIL", "LOOSE_PARTS",
            f"{L['tiny_floating_islands']} tiny floating island(s), {L['isolated_verts']} stray vert(s)")
    elif L["stray_island_total"]:
        add("WARN", "MULTI_ISLAND", f"{L['stray_island_total']} extra island(s) - confirm they are intentional")
    if L["loose_edges_no_face"]:
        add("WARN", "LOOSE_EDGES", f"{L['loose_edges_no_face']} edge(s) without faces")
    if G["inside_out"]:
        add("FAIL", "FLIPPED_NORMALS", "Closed mesh is inside-out")
    elif G["inconsistent_normal_edges"]:
        add("FAIL", "INCONSISTENT_NORMALS", f"{G['inconsistent_normal_edges']} edge(s) with inconsistent winding")
    if G["non_manifold_edges"]:
        add("WARN", "NON_MANIFOLD", f"{G['non_manifold_edges']} non-manifold edge(s)")
    if G["zero_area_faces"]:
        add("FAIL", "ZERO_AREA", f"{G['zero_area_faces']} zero-area face(s)")
    if G["ngons"]:
        add("WARN", "NGONS", f"{G['ngons']} ngon(s) - triangulate or tangents may break on export")
    if G["duplicate_verts"]:
        add("WARN", "DUP_VERTS", f"{G['duplicate_verts']} duplicate vert(s)")
    if S["looks_faceted"]:
        add("WARN", "NEEDS_SMOOTHING",
            f"{S['gentle_edges_on_flat_faces']}/{S['gentle_edges']} curved-surface edges are flat-shaded; suggest {S['suggested_fix']}")
    if T["unapplied_scale"]:
        add("FAIL", "UNAPPLIED_SCALE", f"Scale is {T['scale']}")
    if T["unapplied_rotation"]:
        add("WARN", "UNAPPLIED_ROTATION", f"Rotation {T['rotation_euler_deg']} deg")
    if T["negative_scale"]:
        add("FAIL", "NEGATIVE_SCALE", "Negative scale flips normals on export")
    if T["origin_placement"] == "off_center":
        add("WARN", "ORIGIN_OFF", "Origin is outside the bounding-box center axis")
    if B["empty_material_slots"]:
        add("WARN", "EMPTY_MATERIAL_SLOT", f"{B['empty_material_slots']} empty material slot(s)")
    if B["uv_maps"] == 0:
        add("WARN", "NO_UV", "No UV map")
    elif B["uv_maps"] > 2:
        add("WARN", "MANY_UVS", f"{B['uv_maps']} UV maps")
    if B["material_slots"] > 4:
        add("WARN", "MANY_MATERIALS", f"{B['material_slots']} material slots (draw calls)")
    if B["tris"] > 50000:
        add("WARN", "HIGH_TRIS", f"{B['tris']} tris")

    if any(i["severity"] == "FAIL" for i in issues):
        status = "FAIL"
    elif issues:
        status = "WARN"
    else:
        status = "PASS"
    return status, issues


def audit():
    obj, err = _resolve_object()
    if err:
        return {"status": "ERROR", "error": err, "hint": "Select a mesh object (or set AUDIT_TARGET) and retry."}
    if obj.type != "MESH":
        return {"status": "ERROR", "object": obj.name,
                "error": f"'{obj.name}' is type {obj.type}, not MESH",
                "hint": "Select a mesh object, or convert curves/text with Object > Convert > Mesh."}

    in_edit = obj.mode == "EDIT"
    bm = None
    try:
        me = obj.data
        if in_edit:
            # Sync pending edit-mode changes into obj.data without leaving edit mode,
            # then audit a *copy* so the user's edit session is never disturbed.
            obj.update_from_editmode()
            bm = bmesh.from_edit_mesh(me).copy()
        else:
            bm = bmesh.new()
            bm.from_mesh(me)
        if len(bm.verts) == 0:
            return {"status": "ERROR", "object": obj.name, "error": "Mesh has no vertices"}
        bm.verts.ensure_lookup_table()
        bm.edges.ensure_lookup_table()
        bm.faces.ensure_lookup_table()
        bm.verts.index_update()
        bm.edges.index_update()
        bm.faces.index_update()

        budget = _audit_budget(obj, me)
        report = {
            "object": obj.name,
            "mode_at_audit": obj.mode,
            "loose_parts": _audit_loose(bm, budget["tris"]),
            "geometry": _audit_geometry(bm),
            "shading": _audit_shading(me, bm),
            "transforms": _audit_transforms(obj, me),
            "budget": budget,
        }
        report["status"], report["issues"] = _evaluate(report)
        return report
    except Exception as exc:  # never crash the MCP call
        return {"status": "ERROR", "object": getattr(obj, "name", None), "error": f"{type(exc).__name__}: {exc}"}
    finally:
        if bm is not None:
            bm.free()


BUS_RESULT = audit()
AUDIT_RESULT = BUS_RESULT  # backwards-compatible alias
print("BUS_JSON:" + json.dumps(BUS_RESULT, separators=(",", ":")))
