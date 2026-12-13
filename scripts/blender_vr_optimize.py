"""
blender_vr_optimize.py - Tiered VR optimizer for Blender scenes (audit / plan / apply).

Run inside Blender via Blender MCP `execute_blender_code`, with BUS_ARGS set first:

    BUS_ARGS = {
        "mode": "audit",          # "audit" (read-only stats) | "plan" (dry run) | "apply"
        "level": "medium",        # low | medium | high | ultra   (plan/apply only)
        "target": None,           # object or collection name; None = whole .blend scene
        "backup": True,           # apply: save '<file>_pre_vr_<level>.blend' copy first
        "texture_dir": "//BUS_textures/",  # where down-sized texture copies are written
        "strip_details": False,   # ultra: actually delete detail/clutter candidates
        "top_n": 10,
    }

Tiers are cumulative (Medium includes Low, etc.):
  LOW    merge duplicate materials, clean zero-area/loose geometry, delete objects hidden
         in viewport AND render, share identical mesh data (instancing), flag non-convex colliders
  MEDIUM decimate ~25% (meshes > 500 tris), cap textures 1024px, no shadows on small props
         (< 0.5 m), tag static objects (bus_static=1 custom prop -> Unity static flags)
  HIGH   decimate ~50%, LOD chains for meshes > 2000 tris, cap textures 512px, strip costly
         Principled features (coat/sheen/subsurface/transmission), colliders -> box primitives
  ULTRA  decimate ~70%, join static meshes per collection+material set into batches,
         strip normal/roughness/metallic maps (base colour / vertex colour only),
         disable light shadows, remove particle systems, list (optionally delete) detail clutter

Skinned (armature) meshes are never decimated or joined. Originals of textures are never
overwritten - resized copies are written to texture_dir.
Prints exactly one line:  BUS_JSON:{...}
"""
import json
import math
import os
import re
import sys

import bpy
import bmesh
from mathutils import Matrix, Vector

DEFAULTS = {"mode": "audit", "level": "medium", "target": None, "backup": True,
            "texture_dir": "//BUS_textures/", "strip_details": False, "top_n": 10}

LEVELS = ["low", "medium", "high", "ultra"]
TIER = {
    "low":    {"decimate": None, "min_tris": 0,   "tex": None, "lods": False},
    "medium": {"decimate": 0.75, "min_tris": 500, "tex": 1024, "lods": False},
    "high":   {"decimate": 0.50, "min_tris": 300, "tex": 512,  "lods": True},
    "ultra":  {"decimate": 0.30, "min_tris": 200, "tex": 512,  "lods": False},
}
SMALL_PROP_M = 0.5
DETAIL_M = 0.1
LOD_MIN_TRIS = 2000
COLLIDER_RE = re.compile(r"(^U(CX|BX|SP|CP)_)|(collider)|(_col$)|(_col\.)", re.I)
DETAIL_RE = re.compile(r"(detail|decal|debris|pebble|grass|clutter|scatter)", re.I)
DUP_SUFFIX_RE = re.compile(r"^(.*)\.\d{3}$")
COSTLY_INPUTS = ["Coat Weight", "Sheen Weight", "Subsurface Weight", "Transmission Weight",
                 "Clearcoat", "Sheen", "Subsurface", "Transmission"]  # 4.x + 3.x names
STRIP_INPUTS = ["Normal", "Roughness", "Metallic", "Specular", "Specular IOR Level",
                "Coat Normal", "Anisotropic"]


# ----------------------------------------------------------------- helpers ---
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
    a["level"] = str(a["level"]).lower()
    return a


def _descendants(o):
    out = [o]
    for c in o.children:
        out += _descendants(c)
    return out


def _scope(a):
    scene = bpy.context.scene
    t = a["target"]
    if not t:
        return list(scene.objects), "whole_file:" + scene.name
    if t in bpy.data.collections:
        return list(bpy.data.collections[t].all_objects), "collection:" + t
    o = bpy.data.objects.get(t)
    if o is None:
        raise LookupError("Target '%s' is not an object or collection" % t)
    return _descendants(o), "object:" + t


def _is_backup(o):
    return o.name.endswith("_BUS_backup")


def _skinned(o):
    return any(m.type == "ARMATURE" for m in o.modifiers) or (o.parent is not None and o.parent.type == "ARMATURE")


def _is_lod_member(o):
    return bool(re.search(r"_LOD\d+$", o.name)) or o.name.endswith("_LODs")


def _is_lower_lod(o):
    """LOD1+ never renders together with LOD0, so it is excluded from frame budgets."""
    return bool(re.search(r"_LOD[1-9]\d*$", o.name))


def _alive(o):
    try:
        o.name
        return True
    except ReferenceError:
        return False


def _tris(o, dg):
    ev = o.evaluated_get(dg)
    try:
        me = ev.to_mesh()
    except RuntimeError:
        return 0
    me.calc_loop_triangles()
    n = len(me.loop_triangles)
    ev.to_mesh_clear()
    return n


def _max_dim(o):
    return max(o.dimensions) if o.type == "MESH" else 0.0


def _mat_signature(m):
    if m is None:
        return None
    sig = [round(c, 3) for c in m.diffuse_color]
    if getattr(m, "node_tree", None):
        for n in sorted(m.node_tree.nodes, key=lambda n: (n.bl_idname, n.name)):
            item = [n.bl_idname]
            if n.bl_idname == "ShaderNodeTexImage" and n.image:
                item.append(n.image.name)
            for s in n.inputs:
                if not s.is_linked and hasattr(s, "default_value"):
                    v = s.default_value
                    try:
                        item.append(tuple(round(x, 3) for x in v))
                    except TypeError:
                        item.append(round(v, 3) if isinstance(v, float) else v)
            sig.append(tuple(item))
        sig.append(len(m.node_tree.links))
    return hash(repr(sig))


def _images_of(mats):
    imgs = set()
    for m in mats:
        if m and getattr(m, "node_tree", None):
            for n in m.node_tree.nodes:
                if n.bl_idname == "ShaderNodeTexImage" and n.image:
                    imgs.add(n.image)
    return imgs


def _geo_key(me):
    if len(me.vertices) > 20000:
        return None
    return (len(me.vertices), len(me.polygons),
            hash(tuple(round(c, 4) for v in me.vertices for c in v.co)))


def _non_convex(o):
    me = o.data
    if len(me.vertices) > 2000 or not len(me.polygons):
        return False
    co = [v.co for v in me.vertices]
    for p in me.polygons:
        n = p.normal
        d = n.dot(me.vertices[p.vertices[0]].co)
        for c in co:
            if n.dot(c) - d > 1e-4:
                return True
    return False


# ------------------------------------------------------------------- audit ---
def audit(objs, label, a):
    dg = bpy.context.evaluated_depsgraph_get()
    meshes = [o for o in objs if o.type == "MESH" and not _is_backup(o)]
    per = []
    total = 0
    lod_extra = 0
    draw_calls = 0
    for o in meshes:
        t = _tris(o, dg)
        if _is_lower_lod(o):
            lod_extra += t
            continue
        total += t
        visible = not o.hide_get() if o.name in bpy.context.view_layer.objects else False
        if visible:
            draw_calls += max(1, len([s for s in o.material_slots if s.material]))
        per.append((t, o))
    per.sort(key=lambda x: x[0], reverse=True)
    mats = {s.material for o in meshes for s in o.material_slots if s.material}
    groups = {}
    for m in mats:
        base = DUP_SUFFIX_RE.match(m.name)
        groups.setdefault((base.group(1) if base else m.name, _mat_signature(m)), []).append(m.name)
    dup_groups = [{"keep": sorted(v)[0], "merge": sorted(v)[1:]} for v in groups.values() if len(v) > 1]
    imgs = _images_of(mats)
    sizes = []
    for im in imgs:
        w, h = (im.size[0], im.size[1]) if im.has_data or im.source == "FILE" else (0, 0)
        sizes.append((max(w, h), im.name))
    sizes.sort(reverse=True)
    geo = {}
    for o in meshes:
        k = _geo_key(o.data)
        if k:
            geo.setdefault(k, set()).add(o.data.name)
    inst = [sorted(v) for v in geo.values() if len(v) > 1]
    colliders = [o for o in meshes if COLLIDER_RE.search(o.name)]
    hidden_both = [o.name for o in meshes if o.hide_render and (o.name not in bpy.context.view_layer.objects or o.hide_get())]
    zero_faces = 0
    loose_verts = 0
    for o in meshes:
        me = o.data
        zero_faces += sum(1 for p in me.polygons if p.area < 1e-8)
        used = set()
        for e in me.edges:
            used.update(e.vertices)
        loose_verts += len(me.vertices) - len(used)
    particles = sum(1 for o in objs for m in o.modifiers if m.type == "PARTICLE_SYSTEM")
    lights = [o for o in objs if o.type == "LIGHT"]
    return {
        "scope": label,
        "objects": len(objs),
        "mesh_objects": len(meshes),
        "skinned_meshes": sum(1 for o in meshes if _skinned(o)),
        "total_tris": total,
        "lower_lod_tris_excluded": lod_extra,
        "est_draw_calls": draw_calls,
        "heaviest": [{"name": o.name, "tris": t, "mats": len(o.material_slots)} for t, o in per[: a["top_n"]]],
        "materials": len(mats),
        "duplicate_material_groups": dup_groups[:20],
        "images": len(imgs),
        "images_over": {str(px): sum(1 for s, _ in sizes if s > px) for px in (2048, 1024, 512)},
        "largest_images": [{"name": n, "px": s} for s, n in sizes[:5]],
        "instancing_candidates": [g for g in inst][:10],
        "instancing_saved_meshes": sum(len(g) - 1 for g in inst),
        "colliders": len(colliders),
        "non_convex_colliders": [o.name for o in colliders if _non_convex(o)][:20],
        "hidden_viewport_and_render": hidden_both[:20],
        "zero_area_faces": zero_faces,
        "loose_verts": loose_verts,
        "small_props": sum(1 for o in meshes if _max_dim(o) < SMALL_PROP_M),
        "detail_candidates": sum(1 for o in meshes if _max_dim(o) < DETAIL_M or DETAIL_RE.search(o.name)),
        "particle_systems": particles,
        "shadow_lights": sum(1 for o in lights if getattr(o.data, "use_shadow", False)),
        "budget_reference": {"quest_scene_tris": 750000, "quest_draw_calls": 150,
                             "pcvr_scene_tris": 2000000, "note": "rough per-frame targets"},
    }


# --------------------------------------------------------------- planning ---
def plan(objs, a):
    lvl = a["level"]
    if lvl not in LEVELS:
        raise ValueError("level must be one of %s" % LEVELS)
    rank = LEVELS.index(lvl)
    cfg = TIER[lvl]
    dg = bpy.context.evaluated_depsgraph_get()
    meshes = [o for o in objs if o.type == "MESH" and not _is_backup(o)]
    rep = audit(objs, "", a)
    actions = []

    def act(tier, key, n, detail=""):
        if n:
            actions.append({"tier": tier, "action": key, "count": n, "detail": detail})

    act("low", "merge_duplicate_materials", sum(len(g["merge"]) for g in rep["duplicate_material_groups"]))
    act("low", "clean_zero_area_and_loose", rep["zero_area_faces"] + rep["loose_verts"], "faces+verts")
    act("low", "delete_hidden_objects", len(rep["hidden_viewport_and_render"]), ", ".join(rep["hidden_viewport_and_render"][:5]))
    act("low", "share_identical_mesh_data", rep["instancing_saved_meshes"])
    act("low", "flag_non_convex_colliders", len(rep["non_convex_colliders"]), "report only")
    before = rep["total_tris"]
    after = before
    if rank >= 1:
        dec = [(o, _tris(o, dg)) for o in meshes if _decimatable(o)]
        dec = [(o, t) for o, t in dec if t > cfg["min_tris"]]
        saved = sum(int(t * (1 - cfg["decimate"])) for _, t in dec)
        after -= saved
        act(lvl, "decimate_%d%%" % round((1 - cfg["decimate"]) * 100), len(dec), "-%d tris" % saved)
        act(lvl, "cap_textures_%dpx" % cfg["tex"], rep["images_over"].get(str(cfg["tex"]), 0))
        act("medium", "disable_shadows_small_props", rep["small_props"])
        act("medium", "tag_static", sum(1 for o in meshes if not _skinned(o) and not o.animation_data))
    if rank >= 2:
        n_lod = sum(1 for o in meshes if _decimatable(o) and _tris(o, dg) * cfg["decimate"] > LOD_MIN_TRIS)
        act("high", "generate_lods", n_lod)
        act("high", "strip_costly_shader_features", rep["materials"])
        act("high", "colliders_to_boxes", rep["colliders"])
    if rank >= 3:
        act("ultra", "join_static_batches", len([o for o in meshes if _joinable(o)]), "objects merged per collection+material set")
        act("ultra", "strip_normal_roughness_metal_maps", rep["materials"])
        act("ultra", "disable_light_shadows", rep["shadow_lights"])
        act("ultra", "remove_particle_systems", rep["particle_systems"])
        act("ultra", "delete_detail_clutter" if a["strip_details"] else "list_detail_clutter", rep["detail_candidates"])
    return {"level": lvl, "scope": rep["scope"], "tris_before": before, "tris_after_est": after,
            "reduction_pct_est": round(100.0 * (before - after) / before, 1) if before else 0.0,
            "actions": actions, "skinned_skipped": rep["skinned_meshes"]}


def _decimatable(o):
    return not _skinned(o) and not _is_lod_member(o) and not COLLIDER_RE.search(o.name) and not _is_backup(o)


def _joinable(o):
    return (o.type == "MESH" and not _skinned(o) and not o.animation_data and not o.children
            and not _is_lod_member(o) and not COLLIDER_RE.search(o.name) and not _is_backup(o)
            and o.name in bpy.context.view_layer.objects and not o.hide_get())


# ------------------------------------------------------------------ apply ---
def _clean_mesh(o):
    if o.data.users > 1:
        o.data = o.data.copy()
    bm = bmesh.new()
    bm.from_mesh(o.data)
    before = len(bm.faces) + len(bm.verts)
    bmesh.ops.dissolve_degenerate(bm, edges=bm.edges[:], dist=1e-6)
    zero = [f for f in bm.faces if f.calc_area() < 1e-8]
    if zero:
        bmesh.ops.delete(bm, geom=zero, context="FACES_ONLY")
    loose = [v for v in bm.verts if not v.link_edges]
    if loose:
        bmesh.ops.delete(bm, geom=loose, context="VERTS")
    after = len(bm.faces) + len(bm.verts)
    bm.to_mesh(o.data)
    bm.free()
    return before - after


def _bake_modifiers(o):
    bpy.context.view_layer.update()
    dg = bpy.context.evaluated_depsgraph_get()
    new_me = bpy.data.meshes.new_from_object(o.evaluated_get(dg), preserve_all_data_layers=True, depsgraph=dg)
    old = o.data
    o.modifiers.clear()
    o.data = new_me
    if old.users == 0:
        bpy.data.meshes.remove(old)


def _decimate(o, ratio):
    if o.data.users > 1:
        o.data = o.data.copy()
    # keep pre-existing modifiers (e.g. weighted normals) by baking them first
    m = o.modifiers.new("BUS_Decimate", "DECIMATE")
    m.decimate_type = "COLLAPSE"
    m.ratio = ratio
    m.use_collapse_triangulate = True
    _bake_modifiers(o)


def _resize_images(imgs, px, tex_dir):
    done, skipped = 0, []
    abs_dir = bpy.path.abspath(tex_dir)
    for im in imgs:
        if im.source not in {"FILE", "GENERATED"}:
            skipped.append(im.name)
            continue
        w, h = im.size[0], im.size[1]
        if not w or not h:
            skipped.append(im.name)
            continue
        if max(w, h) <= px:
            continue
        s = px / float(max(w, h))
        nw, nh = max(1, int(w * s)), max(1, int(h * s))
        was_packed = im.packed_file is not None
        im.scale(nw, nh)
        if im.source == "FILE" and not was_packed:
            if not bpy.data.filepath and tex_dir.startswith("//"):
                im.pack()  # unsaved .blend: relative dir is meaningless, keep it in-file
            else:
                os.makedirs(abs_dir, exist_ok=True)
                stem = os.path.splitext(bpy.path.basename(im.filepath) or im.name)[0]
                ext = ".png" if im.file_format not in {"JPEG"} else ".jpg"
                new_path = os.path.join(abs_dir, "%s_%d%s" % (bpy.path.clean_name(stem), px, ext))
                im.filepath_raw = new_path
                im.save()
        elif was_packed:
            im.pack()
        done += 1
    return done, skipped


def _box_collider(o):
    me = o.data
    if not len(me.vertices):
        return
    xs = [v.co.x for v in me.vertices]
    ys = [v.co.y for v in me.vertices]
    zs = [v.co.z for v in me.vertices]
    mn, mx = Vector((min(xs), min(ys), min(zs))), Vector((max(xs), max(ys), max(zs)))
    bm = bmesh.new()
    bmesh.ops.create_cube(bm, size=1.0)
    for v in bm.verts:
        v.co = Vector([mn[i] + (v.co[i] + 0.5) * (mx[i] - mn[i]) for i in range(3)])
    new = bpy.data.meshes.new(me.name + "_box")
    bm.to_mesh(new)
    bm.free()
    o.data = new
    if me.users == 0:
        bpy.data.meshes.remove(me)


def _strip_inputs(mats, names, zero=True):
    n = 0
    for m in mats:
        if not (m and getattr(m, "node_tree", None)):
            continue
        nt = m.node_tree
        for node in nt.nodes:
            if node.bl_idname != "ShaderNodeBsdfPrincipled":
                continue
            for name in names:
                sock = node.inputs.get(name)
                if sock is None:
                    continue
                for l in list(sock.links):
                    nt.links.remove(l)
                    n += 1
                if zero and hasattr(sock, "default_value") and isinstance(sock.default_value, float):
                    if sock.default_value != 0.0:
                        sock.default_value = 0.0
                        n += 1
    return n


def _make_lods(o):
    root_name = o.name + "_LODs"
    if bpy.data.objects.get(root_name):
        return 0
    cols = list(o.users_collection)
    root = bpy.data.objects.new(root_name, None)
    for c in cols:
        c.objects.link(root)
    root.parent = o.parent
    root.matrix_parent_inverse = o.matrix_parent_inverse.copy()
    root.matrix_basis = o.matrix_basis.copy()
    base = o.name
    o.name = base + "_LOD0"
    o.parent = root
    o.matrix_parent_inverse = Matrix.Identity(4)
    o.matrix_basis = Matrix.Identity(4)
    for i, r in ((1, 0.5), (2, 0.25)):
        d = o.copy()
        d.data = o.data.copy()
        d.name = "%s_LOD%d" % (base, i)
        for c in cols:
            c.objects.link(d)
        d.parent = root
        _decimate(d, r)
        d.hide_set(True)
    return 1


def _join_batches(objs):
    groups = {}
    for o in objs:
        if not _joinable(o):
            continue
        col = o.users_collection[0].name if o.users_collection else ""
        key = (col, tuple(sorted(s.material.name for s in o.material_slots if s.material)))
        groups.setdefault(key, []).append(o)
    made = []
    for (col, _), group in groups.items():
        if len(group) < 2:
            continue
        for g in group:
            if g.data.users > 1:
                g.data = g.data.copy()
        active = group[0]
        with bpy.context.temp_override(active_object=active, object=active,
                                       selected_objects=group, selected_editable_objects=group):
            bpy.ops.object.join()
        active.name = "%s_Batch_%d" % (bpy.path.clean_name(col or "Scene"), len(made))
        made.append({"name": active.name, "merged": len(group)})
    return made


def apply(objs, a):
    p = plan(objs, a)
    rank = LEVELS.index(a["level"])
    cfg = TIER[a["level"]]
    log = {}
    if a["backup"]:
        if not bpy.data.filepath:
            return {"status": "ERROR", "error": "File is unsaved: save the .blend first so a backup copy can be written, "
                                                "or rerun with backup=False after the user confirms."}
        root, ext = os.path.splitext(bpy.data.filepath)
        bk = "%s_pre_vr_%s%s" % (root, a["level"], ext)
        bpy.ops.wm.save_as_mainfile(filepath=bk, copy=True)
        log["backup_file"] = bk
    meshes = [o for o in objs if o.type == "MESH" and not _is_backup(o)]
    mats = {s.material for o in meshes for s in o.material_slots if s.material}

    # LOW ---------------------------------------------------------------
    merged = 0
    groups = {}
    for m in mats:
        base = DUP_SUFFIX_RE.match(m.name)
        groups.setdefault((base.group(1) if base else m.name, _mat_signature(m)), []).append(m)
    remap = {}
    for g in groups.values():
        if len(g) > 1:
            g.sort(key=lambda m: m.name)
            for m in g[1:]:
                remap[m] = g[0]
    for o in meshes:
        for s in o.material_slots:
            if s.material in remap:
                s.material = remap[s.material]
                merged += 1
    log["material_slots_remapped"] = merged
    log["geometry_elements_cleaned"] = sum(_clean_mesh(o) for o in meshes)
    hidden = [o for o in meshes if o.hide_render and (o.name not in bpy.context.view_layer.objects or o.hide_get())]
    log["hidden_objects_deleted"] = [o.name for o in hidden][:20]
    for o in hidden:
        bpy.data.objects.remove(o, do_unlink=True)
    objs = [o for o in objs if _alive(o)]
    meshes = [o for o in meshes if _alive(o)]
    shared = 0
    seen = {}
    for o in meshes:
        k = _geo_key(o.data)
        if not k:
            continue
        if k in seen and seen[k] is not o.data and not o.modifiers:
            o.data = seen[k]
            shared += 1
        else:
            seen.setdefault(k, o.data)
    log["meshes_now_shared"] = shared
    log["non_convex_colliders"] = [o.name for o in meshes if COLLIDER_RE.search(o.name) and _non_convex(o)][:20]

    # MEDIUM+ -----------------------------------------------------------
    if rank >= 1:
        dg = bpy.context.evaluated_depsgraph_get()
        dec = [o for o in meshes if _decimatable(o) and _tris(o, dg) > cfg["min_tris"]]
        by_data = {}
        for o in dec:
            by_data.setdefault(o.data, []).append(o)
        for users in by_data.values():
            first = users[0]
            _decimate(first, cfg["decimate"])
            for o in users[1:]:  # keep instancing: re-point plain users at the decimated mesh
                if o.modifiers:
                    _decimate(o, cfg["decimate"])
                else:
                    old = o.data
                    o.data = first.data
                    if old.users == 0:
                        bpy.data.meshes.remove(old)
        log["decimated_objects"] = len(dec)
        log["decimated_unique_meshes"] = len(by_data)
        n, skipped = _resize_images(_images_of(mats), cfg["tex"], a["texture_dir"])
        log["textures_resized"] = n
        if skipped:
            log["textures_skipped"] = skipped[:10]
        small = 0
        for o in meshes:
            if _max_dim(o) < SMALL_PROP_M:
                if hasattr(o, "visible_shadow"):
                    o.visible_shadow = False
                o["bus_cast_shadows"] = 0
                small += 1
            if not _skinned(o) and not o.animation_data:
                o["bus_static"] = 1
        log["small_props_shadows_off"] = small
    # HIGH+ -------------------------------------------------------------
    if rank >= 2:
        if cfg["lods"]:
            dg = bpy.context.evaluated_depsgraph_get()
            log["lod_chains"] = sum(_make_lods(o) for o in list(meshes)
                                    if _decimatable(o) and _tris(o, dg) > LOD_MIN_TRIS)
        log["shader_features_stripped"] = _strip_inputs(mats, COSTLY_INPUTS)
        cols = [o for o in meshes if COLLIDER_RE.search(o.name)]
        for o in cols:
            _box_collider(o)
        log["colliders_boxed"] = len(cols)
    # ULTRA -------------------------------------------------------------
    if rank >= 3:
        log["texture_maps_stripped"] = _strip_inputs(mats, STRIP_INPUTS, zero=False)
        for m in mats:  # drop now-orphaned normal-map nodes
            if m and getattr(m, "node_tree", None):
                for n in [n for n in m.node_tree.nodes if n.bl_idname == "ShaderNodeNormalMap" and not n.outputs[0].is_linked]:
                    m.node_tree.nodes.remove(n)
        lights = [o for o in objs if o.type == "LIGHT" and getattr(o.data, "use_shadow", False)]
        for o in lights:
            o.data.use_shadow = False
        log["light_shadows_off"] = len(lights)
        ps = 0
        for o in objs:
            for m in [m for m in o.modifiers if m.type == "PARTICLE_SYSTEM"]:
                o.modifiers.remove(m)
                ps += 1
        log["particle_systems_removed"] = ps
        live = [o for o in meshes if _alive(o)]
        details = [o for o in live if (_max_dim(o) < DETAIL_M or DETAIL_RE.search(o.name)) and not _is_lod_member(o)]
        log["detail_candidates"] = [o.name for o in details][:20]
        if a["strip_details"]:
            for o in details:
                bpy.data.objects.remove(o, do_unlink=True)
            log["details_deleted"] = len(details)
        live = [o for o in live if _alive(o)]
        log["batches"] = _join_batches(live)[:20]

    scope_objs, label = _scope(a)
    after = audit(scope_objs, label, a)
    return {"status": "OK", "level": a["level"], "scope": label, "tris_before": p["tris_before"],
            "tris_after": after["total_tris"], "draw_calls_after_est": after["est_draw_calls"],
            "log": log,
            "next": "Save the .blend; re-export with /blender-to-unity-batch. Textures written to %s" % a["texture_dir"]}


def run():
    a = _args()
    try:
        objs, label = _scope(a)
    except LookupError as exc:
        return {"status": "ERROR", "error": str(exc)}
    active = bpy.context.view_layer.objects.active
    if active is not None and active.mode != "OBJECT":
        bpy.ops.object.mode_set(mode="OBJECT")
    try:
        if a["mode"] == "audit":
            return {"status": "OK", **audit(objs, label, a)}
        if a["mode"] == "plan":
            return {"status": "PLAN", **plan(objs, a)}
        if a["mode"] == "apply":
            if a["level"] not in LEVELS:
                return {"status": "ERROR", "error": "level must be one of %s" % LEVELS}
            return apply(objs, a)
        return {"status": "ERROR", "error": "mode must be audit|plan|apply"}
    except Exception as exc:
        return {"status": "ERROR", "error": "%s: %s" % (type(exc).__name__, exc)}


BUS_RESULT = run()
print("BUS_JSON:" + json.dumps(BUS_RESULT, separators=(",", ":")))
