// Blender/Unity Skills - tiered VR optimizer for Unity (audit / plan / apply).
//
// Scope:  target ""                 -> whole project (all project textures/materials/models/scripts
//                                      + every loaded scene + quality/pipeline settings)
//         target "Path/To/Object"   -> that scene hierarchy (+ its materials, textures, models, scripts)
//         target "Assets/Folder"    -> assets under that folder
//         target "PlayerHands"      -> scene object by name, else a MonoScript by that name
// Tiers are cumulative: LOW < MEDIUM < HIGH < ULTRA (see README / command docs).
// apply backs up touched materials + scenes + importer settings to Assets/BUS_Backups/<stamp>/
// unless noBackup=true. Importer changes (texture size) are non-destructive import settings.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace BlenderUnitySkills.Editor
{
    public static class BUSVROptimizer
    {
        static readonly string[] Levels = { "low", "medium", "high", "ultra" };
        static readonly float[] DecimateQuality = { 1f, 0.75f, 0.5f, 0.3f };
        static readonly int[] TexCap = { 0, 1024, 512, 512 };
        const float SmallProp = 0.5f;
        static readonly Regex DetailRe = new Regex("(ambient|dust|mote|detail|decor|debris|clutter|grass|pebble|fog)", RegexOptions.IgnoreCase);
        static readonly Regex PlayerRe = new Regex(@"(xr ?origin|xr ?rig|player|camera ?rig|(left|right) ?hand|\bhands?\b|controller)", RegexOptions.IgnoreCase);
        static readonly string[] StripTexProps = { "_BumpMap", "_NormalMap", "_MetallicGlossMap", "_SpecGlossMap", "_OcclusionMap",
                                                   "_ParallaxMap", "_DetailNormalMap", "_DetailAlbedoMap", "_DetailMask", "_MaskMap" };
        static readonly string[] StripKeywords = { "_NORMALMAP", "_METALLICSPECGLOSSMAP", "_METALLICGLOSSMAP", "_SPECGLOSSMAP",
                                                   "_OCCLUSIONMAP", "_PARALLAXMAP", "_DETAIL_MULX2", "_DETAIL_SCALED", "_MASKMAP" };

        class Scope
        {
            public string label;
            public bool project;
            public List<GameObject> gos = new List<GameObject>();
            public HashSet<Material> mats = new HashSet<Material>();
            public HashSet<string> textures = new HashSet<string>();
            public HashSet<string> models = new HashSet<string>();
            public HashSet<string> scripts = new HashSet<string>();
        }

        public static Dictionary<string, object> Run(BUSRequest r)
        {
            string mode = string.IsNullOrEmpty(r.mode) ? "audit" : r.mode.ToLowerInvariant();
            int rank = Array.IndexOf(Levels, (r.level ?? "").ToLowerInvariant());
            if (mode != "audit" && rank < 0) return BUSBridge.Error("level must be low|medium|high|ultra");
            var scope = Resolve(r.target, out string err);
            if (scope == null) return BUSBridge.Error(err);
            var audit = Audit(scope);
            if (mode == "audit") { audit["status"] = "OK"; return audit; }
            var plan = Plan(scope, audit, rank, r.stripDetails);
            if (mode == "plan") return plan;
            if (mode == "apply") return Apply(scope, rank, r, plan);
            return BUSBridge.Error("mode must be audit|plan|apply");
        }

        // ------------------------------------------------------------------ scope
        static Scope Resolve(string target, out string err)
        {
            err = null;
            var s = new Scope();
            if (string.IsNullOrEmpty(target))
            {
                s.project = true;
                s.label = "whole_project";
                s.gos = BUSUtil.AllSceneObjects().ToList();
                foreach (var g in AssetDatabase.FindAssets("t:Material", new[] { "Assets" }))
                {
                    var m = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(g));
                    if (m) s.mats.Add(m);
                }
                foreach (var g in AssetDatabase.FindAssets("t:Texture2D", new[] { "Assets" })) s.textures.Add(AssetDatabase.GUIDToAssetPath(g));
                foreach (var g in AssetDatabase.FindAssets("t:Model", new[] { "Assets" })) s.models.Add(AssetDatabase.GUIDToAssetPath(g));
                foreach (var g in AssetDatabase.FindAssets("t:MonoScript", new[] { "Assets" })) s.scripts.Add(AssetDatabase.GUIDToAssetPath(g));
                AddSceneDeps(s);
                return s;
            }
            if (target.StartsWith("Assets/") || target == "Assets")
            {
                s.label = "assets:" + target;
                string[] folder = AssetDatabase.IsValidFolder(target) ? new[] { target } : null;
                if (folder == null)
                {
                    var deps = AssetDatabase.GetDependencies(target, true);
                    if (deps.Length == 0) { err = "Asset '" + target + "' not found"; return null; }
                    Classify(s, deps);
                    return s;
                }
                Classify(s, AssetDatabase.FindAssets("", folder).Select(AssetDatabase.GUIDToAssetPath).Distinct());
                return s;
            }
            var go = BUSUtil.FindTarget(target);
            if (go != null)
            {
                s.label = "object:" + BUSUtil.PathOf(go.transform);
                s.gos = go.GetComponentsInChildren<Transform>(true).Select(t => t.gameObject).ToList();
                AddSceneDeps(s);
                return s;
            }
            var scriptGuids = AssetDatabase.FindAssets(target + " t:MonoScript", new[] { "Assets" })
                .Select(AssetDatabase.GUIDToAssetPath).Where(p => Path.GetFileNameWithoutExtension(p) == target).ToList();
            if (scriptGuids.Count > 0)
            {
                s.label = "script:" + target;
                foreach (var p in scriptGuids) s.scripts.Add(p);
                return s;
            }
            err = "Target '" + target + "' is not a scene object, asset path or script";
            return null;
        }

        static void Classify(Scope s, IEnumerable<string> paths)
        {
            foreach (var p in paths)
            {
                var t = AssetDatabase.GetMainAssetTypeAtPath(p);
                if (t == null) continue;
                if (t == typeof(Material)) { var m = AssetDatabase.LoadAssetAtPath<Material>(p); if (m) s.mats.Add(m); }
                else if (typeof(Texture).IsAssignableFrom(t)) s.textures.Add(p);
                else if (t == typeof(MonoScript)) s.scripts.Add(p);
                else if (AssetImporter.GetAtPath(p) is ModelImporter) s.models.Add(p);
            }
        }

        static void AddSceneDeps(Scope s)
        {
            foreach (var go in s.gos)
            {
                foreach (var r in go.GetComponents<Renderer>())
                    foreach (var m in r.sharedMaterials) if (m) s.mats.Add(m);
                var mf = go.GetComponent<MeshFilter>();
                if (mf && mf.sharedMesh)
                {
                    string p = AssetDatabase.GetAssetPath(mf.sharedMesh);
                    if (AssetImporter.GetAtPath(p) is ModelImporter) s.models.Add(p);
                }
                foreach (var mb in go.GetComponents<MonoBehaviour>())
                {
                    if (mb == null) continue;
                    var ms = MonoScript.FromMonoBehaviour(mb);
                    string p = ms ? AssetDatabase.GetAssetPath(ms) : null;
                    if (!string.IsNullOrEmpty(p) && p.StartsWith("Assets/")) s.scripts.Add(p);
                }
            }
            foreach (var m in s.mats)
                foreach (var dep in AssetDatabase.GetDependencies(AssetDatabase.GetAssetPath(m), false))
                    if (typeof(Texture).IsAssignableFrom(AssetDatabase.GetMainAssetTypeAtPath(dep) ?? typeof(Object))) s.textures.Add(dep);
        }

        // ------------------------------------------------------------------ audit
        static Dictionary<string, object> Audit(Scope s)
        {
            var res = new Dictionary<string, object> { { "scope", s.label } };

            // textures (imported size = what ships)
            int over2048 = 0, over1024 = 0, over512 = 0, readable = 0, uncompressed = 0, noMips = 0;
            var largest = new List<KeyValuePair<int, string>>();
            foreach (var p in s.textures)
            {
                var ti = AssetImporter.GetAtPath(p) as TextureImporter;
                if (ti == null) continue;
                var tex = AssetDatabase.LoadAssetAtPath<Texture>(p);
                int px = tex ? Mathf.Max(tex.width, tex.height) : 0;
                if (px > 2048) over2048++;
                if (px > 1024) over1024++;
                if (px > 512) over512++;
                if (ti.isReadable) readable++;
                if (ti.textureCompression == TextureImporterCompression.Uncompressed) uncompressed++;
                if (!ti.mipmapEnabled && ti.textureType == TextureImporterType.Default) noMips++;
                largest.Add(new KeyValuePair<int, string>(px, p));
            }
            res["textures"] = new Dictionary<string, object>
            {
                {"count", s.textures.Count}, {"over_2048", over2048}, {"over_1024", over1024}, {"over_512", over512},
                {"read_write_enabled", readable}, {"uncompressed", uncompressed}, {"no_mipmaps", noMips},
                {"largest", largest.OrderByDescending(k => k.Key).Take(5).Select(k => (object)(k.Value + " " + k.Key + "px")).ToList()},
            };

            // models
            int rw = 0, noCompression = 0;
            long modelTris = 0;
            var heavyModels = new List<KeyValuePair<long, string>>();
            foreach (var p in s.models)
            {
                var mi = AssetImporter.GetAtPath(p) as ModelImporter;
                if (mi == null) continue;
                if (mi.isReadable) rw++;
                if (mi.meshCompression == ModelImporterMeshCompression.Off) noCompression++;
                long t = AssetDatabase.LoadAllAssetsAtPath(p).OfType<Mesh>().Sum(BUSUtil.Tris);
                modelTris += t;
                heavyModels.Add(new KeyValuePair<long, string>(t, p));
            }
            res["models"] = new Dictionary<string, object>
            {
                {"count", s.models.Count}, {"total_tris", modelTris}, {"read_write_enabled", rw}, {"mesh_compression_off", noCompression},
                {"heaviest", heavyModels.OrderByDescending(k => k.Key).Take(5).Select(k => (object)(k.Value + " " + k.Key + " tris")).ToList()},
            };

            // materials
            var dupGroups = DuplicateMaterials(s.mats);
            res["materials"] = new Dictionary<string, object>
            {
                {"count", s.mats.Count},
                {"instancing_off", s.mats.Count(m => !m.enableInstancing)},
                {"transparent", s.mats.Count(m => m.renderQueue >= 3000)},
                {"with_normal_or_mask_maps", s.mats.Count(HasDetailMaps)},
                {"duplicate_groups", dupGroups.Take(10).Select(g => (object)string.Join(" = ", g.Select(m => m.name))).ToList()},
                {"duplicates_mergeable", dupGroups.Sum(g => g.Count - 1)},
                {"broken", s.mats.Count(BUSUtil.IsErrorMaterial)},
            };

            // scene objects
            if (s.gos.Count > 0)
            {
                var rend = BUSSceneAuditor.DrawCalls(s.gos);
                var active = s.gos.Where(g => g.activeInHierarchy).ToList();
                res["scene"] = new Dictionary<string, object>
                {
                    {"objects", s.gos.Count},
                    {"rendering", rend},
                    {"static_candidates_not_static", active.Count(g => IsStaticCandidate(g) && !GameObjectUtility.AreStaticEditorFlagsSet(g, StaticEditorFlags.BatchingStatic))},
                    {"small_prop_shadow_casters", active.Count(g => { var r = g.GetComponent<MeshRenderer>(); return r && r.shadowCastingMode != ShadowCastingMode.Off && r.bounds.size.magnitude < SmallProp * 1.73f; })},
                    {"nonconvex_mesh_colliders", active.Count(g => g.GetComponents<MeshCollider>().Any(c => !c.convex))},
                    {"realtime_shadow_lights", active.Count(g => { var l = g.GetComponent<Light>(); return l && l.shadows != LightShadows.None && l.lightmapBakeType != LightmapBakeType.Baked; })},
                    {"realtime_reflection_probes", active.Count(g => { var p = g.GetComponent<ReflectionProbe>(); return p && p.mode == ReflectionProbeMode.Realtime; })},
                    {"particle_systems", active.Count(g => g.GetComponent<ParticleSystem>())},
                    {"particle_budget", active.Select(g => g.GetComponent<ParticleSystem>()).Where(p => p).Sum(p => p.main.maxParticles)},
                    {"detail_candidates", active.Count(IsDetail)},
                    {"post_process_volumes", active.Count(g => g.GetComponents<Behaviour>().Any(b => b && IsPostProcess(b)))},
                    {"lodgroups", active.Count(g => g.GetComponent<LODGroup>())},
                };
            }

            // scripts (hot-path scan)
            if (s.scripts.Count > 0) res["scripts"] = BUSScriptScanner.Scan(s.scripts);

            // settings (project scope only)
            if (s.project) res["settings"] = Settings();
            res["budget_reference"] = new Dictionary<string, object>
            {
                {"quest_draw_calls", 150}, {"quest_scene_tris", 750000}, {"quest_texture_px", 1024}, {"note", "rough per-frame targets"}
            };
            return res;
        }

        static Dictionary<string, object> Settings()
        {
            var d = new Dictionary<string, object>
            {
                {"quality_level", QualitySettings.names.Length > 0 ? QualitySettings.names[QualitySettings.GetQualityLevel()] : ""},
                {"shadows", QualitySettings.shadows.ToString()},
                {"shadow_distance", QualitySettings.shadowDistance},
                {"msaa", QualitySettings.antiAliasing},
                {"pixel_lights", QualitySettings.pixelLightCount},
                {"vsync", QualitySettings.vSyncCount},
                {"realtime_reflection_probes", QualitySettings.realtimeReflectionProbes},
                {"color_space", PlayerSettings.colorSpace.ToString()},
            };
            var rp = GraphicsSettings.currentRenderPipeline;
            if (rp)
            {
                d["pipeline_asset"] = rp.name;
                var so = new SerializedObject(rp);
                foreach (var prop in new[] { "m_RenderScale", "m_MSAA", "m_SupportsHDR", "m_MainLightShadowsSupported",
                                             "m_AdditionalLightShadowsSupported", "m_ShadowDistance", "m_SupportsCameraOpaqueTexture",
                                             "m_SupportsCameraDepthTexture" })
                {
                    var sp = so.FindProperty(prop);
                    if (sp == null) continue;
                    d[prop.Substring(2)] = sp.propertyType == SerializedPropertyType.Boolean ? (object)sp.boolValue
                                         : sp.propertyType == SerializedPropertyType.Float ? (object)sp.floatValue : sp.intValue;
                }
            }
            return d;
        }

        // ------------------------------------------------------------------ plan
        static Dictionary<string, object> Plan(Scope s, Dictionary<string, object> a, int rank, bool stripDetails)
        {
            var actions = new List<object>();
            Action<string, string, object, string> Act = (tier, action, count, note) =>
                actions.Add(new Dictionary<string, object> { { "tier", tier }, { "action", action }, { "count", count }, { "note", note } });
            var mats = (Dictionary<string, object>)a["materials"];
            var tex = (Dictionary<string, object>)a["textures"];
            var scene = a.ContainsKey("scene") ? (Dictionary<string, object>)a["scene"] : null;
            bool simplifier = BUSUtil.FindType("UnityMeshSimplifier.MeshSimplifier") != null;
            var meshRenderers = s.gos.Where(g => g.GetComponent<MeshFilter>() && g.GetComponent<MeshRenderer>()).ToList();

            Act("low", "merge_duplicate_materials", mats["duplicates_mergeable"], "");
            Act("low", "enable_gpu_instancing", mats["instancing_off"], "materials (SRP Batcher still preferred in URP)");
            Act("low", "remove_empty_or_degenerate_renderers", meshRenderers.Count(g => !g.GetComponent<MeshFilter>().sharedMesh || BUSUtil.Tris(g.GetComponent<MeshFilter>().sharedMesh) == 0), "renderers disabled, not deleted");
            Act("low", "flag_nonconvex_colliders", scene != null ? scene["nonconvex_mesh_colliders"] : 0, "report only");
            if (rank >= 1)
            {
                Act(Levels[rank], "decimate_" + Mathf.RoundToInt((1 - DecimateQuality[rank]) * 100) + "%",
                    simplifier ? (object)meshRenderers.Count(g => IsStaticCandidate(g)) : "skipped",
                    simplifier ? "UnityMeshSimplifier, new mesh assets" : "install com.whinarn.unitymeshsimplifier or run /blender-vr-optimize");
                Act(Levels[rank], "cap_textures_" + TexCap[rank] + "px", tex[TexCap[rank] == 1024 ? "over_1024" : "over_512"], "importer max size (Android+default)");
                Act("medium", "disable_shadows_small_props", scene != null ? scene["small_prop_shadow_casters"] : 0, "");
                Act("medium", "set_static_flags", scene != null ? scene["static_candidates_not_static"] : 0, "");
            }
            if (rank >= 2)
            {
                Act("high", "generate_lodgroups", simplifier ? (object)meshRenderers.Count(g => !g.GetComponentInParent<LODGroup>() && BUSUtil.Tris(g.GetComponent<MeshFilter>().sharedMesh) > 2000) : "skipped",
                    simplifier ? "LOD1 50%, LOD2 25%" : "existing *_LODn children are grouped; others need /blender-lod-generator");
                Act("high", "strip_specular_reflections", s.mats.Count, "_SpecularHighlights/_EnvironmentReflections off");
                Act("high", "colliders_to_primitives", scene != null ? scene["nonconvex_mesh_colliders"] : 0, "static -> Box/Sphere, dynamic -> convex");
                Act("high", "realtime_probes_to_baked", scene != null ? scene["realtime_reflection_probes"] : 0, "");
            }
            if (rank >= 3)
            {
                Act("ultra", "combine_static_meshes", scene != null ? scene["static_candidates_not_static"] : 0, "per material, originals disabled not deleted");
                Act("ultra", "strip_normal_mask_maps", mats["with_normal_or_mask_maps"], "base colour only");
                Act("ultra", "disable_realtime_shadows", scene != null ? scene["realtime_shadow_lights"] : 0, "+ quality/URP shadow settings");
                Act("ultra", "disable_post_processing", scene != null ? scene["post_process_volumes"] : 0, "volumes + camera post");
                Act("ultra", stripDetails ? "disable_detail_objects" : "list_detail_objects", scene != null ? scene["detail_candidates"] : 0, "set inactive, not deleted");
            }
            return new Dictionary<string, object>
            {
                {"status", "PLAN"}, {"level", Levels[rank]}, {"scope", s.label}, {"actions", actions},
                {"backup", "Assets/BUS_Backups/<timestamp>/ (materials, scenes, importer settings)"},
                {"note", s.project ? "Whole-project scope: scene actions apply to all loaded scenes only." : ""},
            };
        }

        // ------------------------------------------------------------------ apply
        static Dictionary<string, object> Apply(Scope s, int rank, BUSRequest r, Dictionary<string, object> plan)
        {
            var log = new Dictionary<string, object>();
            string backupDir = null;
            var importerLog = new List<string>();
            if (!r.noBackup)
            {
                backupDir = BUSUtil.EnsureFolder("Assets/BUS_Backups/" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_" + Levels[rank]);
                foreach (var m in s.mats)
                {
                    string p = AssetDatabase.GetAssetPath(m);
                    if (p.StartsWith("Assets/") && p.EndsWith(".mat")) AssetDatabase.CopyAsset(p, backupDir + "/" + Path.GetFileName(p));
                }
                for (int i = 0; i < SceneManager.sceneCount; i++)
                {
                    var sc = SceneManager.GetSceneAt(i);
                    if (sc.isLoaded && !string.IsNullOrEmpty(sc.path))
                        EditorSceneManager.SaveScene(sc, backupDir + "/" + sc.name + "_backup.unity", true);
                }
                log["backup"] = backupDir;
            }
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("BUS VR Optimize " + Levels[rank]);
            var active = s.gos.Where(g => g && g.activeInHierarchy).ToList();

            // LOW
            int remapped = 0;
            foreach (var group in DuplicateMaterials(s.mats))
            {
                var keep = group[0];
                var dupes = new HashSet<Material>(group.Skip(1));
                foreach (var g in s.gos)
                    foreach (var rend in g.GetComponents<Renderer>())
                    {
                        var arr = rend.sharedMaterials;
                        bool changed = false;
                        for (int i = 0; i < arr.Length; i++)
                            if (arr[i] && dupes.Contains(arr[i])) { arr[i] = keep; changed = true; remapped++; }
                        if (changed) { Undo.RecordObject(rend, "BUS"); rend.sharedMaterials = arr; }
                    }
            }
            log["material_slots_remapped"] = remapped;
            int inst = 0;
            foreach (var m in s.mats.Where(m => !m.enableInstancing && AssetDatabase.GetAssetPath(m).StartsWith("Assets/")))
            {
                Undo.RecordObject(m, "BUS");
                m.enableInstancing = true;
                inst++;
            }
            log["instancing_enabled"] = inst;
            int emptyR = 0;
            foreach (var g in active)
            {
                var mf = g.GetComponent<MeshFilter>();
                var mr = g.GetComponent<MeshRenderer>();
                if (mf && mr && mr.enabled && (!mf.sharedMesh || BUSUtil.Tris(mf.sharedMesh) == 0))
                {
                    Undo.RecordObject(mr, "BUS");
                    mr.enabled = false;
                    emptyR++;
                }
            }
            log["empty_renderers_disabled"] = emptyR;
            log["nonconvex_colliders"] = BUSUtil.Cap(active.Where(g => g.GetComponents<MeshCollider>().Any(c => !c.convex)).Select(g => g.name), 15);

            if (rank >= 1)
            {
                log["decimated"] = Decimate(active, DecimateQuality[rank], backupDir);
                int cap = TexCap[rank], capped = 0;
                foreach (var p in s.textures)
                {
                    var ti = AssetImporter.GetAtPath(p) as TextureImporter;
                    if (ti == null) continue;
                    var android = ti.GetPlatformTextureSettings("Android");
                    bool change = ti.maxTextureSize > cap || !android.overridden || android.maxTextureSize > cap;
                    if (!change) continue;
                    importerLog.Add(p + "\t" + ti.maxTextureSize);
                    ti.maxTextureSize = Mathf.Min(ti.maxTextureSize, cap);
                    android.overridden = true;
                    android.maxTextureSize = Mathf.Min(android.maxTextureSize, cap);
                    ti.SetPlatformTextureSettings(android);
                    ti.SaveAndReimport();
                    capped++;
                }
                log["textures_capped"] = capped;
                int shadowsOff = 0, statics = 0;
                foreach (var g in active)
                {
                    var mr = g.GetComponent<MeshRenderer>();
                    if (mr && mr.shadowCastingMode != ShadowCastingMode.Off && mr.bounds.size.magnitude < SmallProp * 1.73f)
                    {
                        Undo.RecordObject(mr, "BUS");
                        mr.shadowCastingMode = ShadowCastingMode.Off;
                        shadowsOff++;
                    }
                    if (IsStaticCandidate(g) && !GameObjectUtility.AreStaticEditorFlagsSet(g, StaticEditorFlags.BatchingStatic))
                    {
                        Undo.RecordObject(g, "BUS");
                        GameObjectUtility.SetStaticEditorFlags(g, GameObjectUtility.GetStaticEditorFlags(g)
                            | StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccludeeStatic | StaticEditorFlags.OccluderStatic
                            | StaticEditorFlags.ContributeGI | StaticEditorFlags.ReflectionProbeStatic);
                        statics++;
                    }
                }
                log["small_prop_shadows_off"] = shadowsOff;
                log["static_flags_set"] = statics;
            }
            if (rank >= 2)
            {
                log["lodgroups"] = BuildLODGroups(active, backupDir);
                int stripped = 0;
                foreach (var m in s.mats.Where(m => AssetDatabase.GetAssetPath(m).StartsWith("Assets/")))
                {
                    Undo.RecordObject(m, "BUS");
                    bool any = false;
                    if (m.HasProperty("_SpecularHighlights")) { m.SetFloat("_SpecularHighlights", 0); m.EnableKeyword("_SPECULARHIGHLIGHTS_OFF"); any = true; }
                    if (m.HasProperty("_EnvironmentReflections")) { m.SetFloat("_EnvironmentReflections", 0); m.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF"); any = true; }
                    if (m.HasProperty("_GlossyReflections")) { m.SetFloat("_GlossyReflections", 0); m.EnableKeyword("_GLOSSYREFLECTIONS_OFF"); any = true; }
                    if (any) { stripped++; EditorUtility.SetDirty(m); }
                }
                log["materials_reflections_stripped"] = stripped;
                int boxed = 0, convexed = 0;
                foreach (var g in active)
                    foreach (var mc in g.GetComponents<MeshCollider>().Where(c => !c.convex))
                    {
                        if (mc.attachedRigidbody != null || !IsStaticCandidate(g))
                        {
                            Undo.RecordObject(mc, "BUS");
                            mc.convex = true;
                            convexed++;
                            continue;
                        }
                        var b = mc.sharedMesh ? mc.sharedMesh.bounds : new Bounds(Vector3.zero, Vector3.one);
                        bool trigger = mc.isTrigger;
                        var pm = mc.sharedMaterial;
                        Undo.DestroyObjectImmediate(mc);
                        var ext = b.extents;
                        bool sphere = Mathf.Max(ext.x, ext.y, ext.z) / Mathf.Max(0.0001f, Mathf.Min(ext.x, ext.y, ext.z)) < 1.2f
                                      && g.name.ToLowerInvariant().Contains("ball");
                        Collider nc;
                        if (sphere) { var sc = Undo.AddComponent<SphereCollider>(g); sc.center = b.center; sc.radius = Mathf.Max(ext.x, ext.y, ext.z); nc = sc; }
                        else { var bc = Undo.AddComponent<BoxCollider>(g); bc.center = b.center; bc.size = b.size; nc = bc; }
                        nc.isTrigger = trigger;
                        nc.sharedMaterial = pm;
                        boxed++;
                    }
                log["colliders_to_primitives"] = boxed;
                log["colliders_made_convex"] = convexed;
                int probes = 0;
                foreach (var g in active)
                {
                    var p = g.GetComponent<ReflectionProbe>();
                    if (p && p.mode == ReflectionProbeMode.Realtime) { Undo.RecordObject(p, "BUS"); p.mode = ReflectionProbeMode.Baked; probes++; }
                }
                log["probes_to_baked"] = probes;
            }
            if (rank >= 3)
            {
                log["combined"] = Combine(active.Where(g => g.activeInHierarchy).ToList(), backupDir);
                int mapStrip = 0;
                foreach (var m in s.mats.Where(m => AssetDatabase.GetAssetPath(m).StartsWith("Assets/") && HasDetailMaps(m)))
                {
                    Undo.RecordObject(m, "BUS");
                    foreach (var p in StripTexProps) if (m.HasProperty(p)) m.SetTexture(p, null);
                    foreach (var k in StripKeywords) m.DisableKeyword(k);
                    EditorUtility.SetDirty(m);
                    mapStrip++;
                }
                log["materials_maps_stripped"] = mapStrip;
                int lightsOff = 0;
                foreach (var g in active)
                {
                    var l = g.GetComponent<Light>();
                    if (l && l.shadows != LightShadows.None) { Undo.RecordObject(l, "BUS"); l.shadows = LightShadows.None; lightsOff++; }
                }
                log["light_shadows_off"] = lightsOff;
                if (s.project)
                {
                    QualitySettings.shadows = ShadowQuality.Disable;
                    var rp = GraphicsSettings.currentRenderPipeline;
                    if (rp)
                    {
                        var so = new SerializedObject(rp);
                        foreach (var prop in new[] { "m_MainLightShadowsSupported", "m_AdditionalLightShadowsSupported", "m_SupportsHDR" })
                        {
                            var sp = so.FindProperty(prop);
                            if (sp != null && sp.propertyType == SerializedPropertyType.Boolean) sp.boolValue = false;
                        }
                        so.ApplyModifiedProperties();
                    }
                    log["project_shadows_disabled"] = true;
                }
                int pp = 0;
                foreach (var g in active)
                {
                    foreach (var b in g.GetComponents<Behaviour>().Where(b => b && b.enabled && IsPostProcess(b)))
                    { Undo.RecordObject(b, "BUS"); b.enabled = false; pp++; }
                    foreach (var c in g.GetComponents<Component>().Where(c => c && c.GetType().Name == "UniversalAdditionalCameraData"))
                    {
                        var so = new SerializedObject(c);
                        var sp = so.FindProperty("m_RenderPostProcessing");
                        if (sp != null && sp.boolValue) { sp.boolValue = false; so.ApplyModifiedProperties(); pp++; }
                    }
                }
                log["post_processing_disabled"] = pp;
                var details = active.Where(IsDetail).ToList();
                log["detail_candidates"] = BUSUtil.Cap(details.Select(g => g.name), 20);
                if (r.stripDetails)
                {
                    foreach (var g in details) { Undo.RecordObject(g, "BUS"); g.SetActive(false); }
                    log["details_disabled"] = details.Count;
                }
                foreach (var t in BUSUtil.FindAll<Terrain>())
                {
                    Undo.RecordObject(t, "BUS");
                    t.detailObjectDensity = 0f;
                    t.treeDistance = Mathf.Min(t.treeDistance, 100f);
                }
            }

            if (backupDir != null && importerLog.Count > 0)
                File.WriteAllText(Path.Combine(Path.GetDirectoryName(Application.dataPath), backupDir, "importer_max_sizes.tsv"),
                                  string.Join("\n", importerLog));
            for (int i = 0; i < SceneManager.sceneCount; i++)
                if (SceneManager.GetSceneAt(i).isLoaded) EditorSceneManager.MarkSceneDirty(SceneManager.GetSceneAt(i));
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            var after = Audit(s);
            return new Dictionary<string, object>
            {
                {"status", "OK"}, {"level", Levels[rank]}, {"scope", s.label}, {"log", log},
                {"after", after.ContainsKey("scene") ? ((Dictionary<string, object>)after["scene"])["rendering"] : null},
                {"next", "Scenes are marked dirty, not saved: review in Play mode, then save (Ctrl+S). Undo group: 'BUS VR Optimize'."},
            };
        }

        // ------------------------------------------------------------------ helpers
        static List<List<Material>> DuplicateMaterials(IEnumerable<Material> mats)
        {
            var groups = new Dictionary<string, List<Material>>();
            foreach (var m in mats)
            {
                if (!m || !AssetDatabase.GetAssetPath(m).StartsWith("Assets/")) continue;
                string sig = Regex.Replace(EditorJsonUtility.ToJson(m), "\"m_Name\":\"[^\"]*\",?", "");
                if (!groups.TryGetValue(sig, out var list)) groups[sig] = list = new List<Material>();
                list.Add(m);
            }
            return groups.Values.Where(g => g.Count > 1).Select(g => g.OrderBy(m => m.name.Length).ThenBy(m => m.name).ToList()).ToList();
        }

        static bool HasDetailMaps(Material m) => m && StripTexProps.Any(p => m.HasProperty(p) && m.GetTexture(p) != null);

        static bool IsStaticCandidate(GameObject g)
        {
            if (g.GetComponentInParent<Rigidbody>() || g.GetComponentInParent<Animator>() || g.GetComponentInParent<Animation>()) return false;
            if (g.GetComponent<ParticleSystem>() || g.GetComponent<SkinnedMeshRenderer>()) return false;
            for (var t = g.transform; t != null; t = t.parent)
                if (PlayerRe.IsMatch(t.name) || t.GetComponent<Camera>()) return false;
            return g.GetComponent<MeshRenderer>() != null;
        }

        static bool IsDetail(GameObject g)
        {
            if (!DetailRe.IsMatch(g.name)) return false;
            return g.GetComponent<ParticleSystem>() || g.GetComponent<Renderer>();
        }

        static bool IsPostProcess(Behaviour b)
        {
            string n = b.GetType().FullName ?? "";
            return n == "UnityEngine.Rendering.Volume" || n == "UnityEngine.Rendering.PostProcessing.PostProcessVolume"
                   || n == "UnityEngine.Rendering.PostProcessing.PostProcessLayer";
        }

        /// <summary>Decimate via UnityMeshSimplifier (reflection, optional). Writes new mesh assets; originals untouched.</summary>
        static object Decimate(List<GameObject> gos, float quality, string backupDir)
        {
            var t = BUSUtil.FindType("UnityMeshSimplifier.MeshSimplifier");
            if (t == null) return "skipped: UnityMeshSimplifier not installed (or use /blender-vr-optimize)";
            string outDir = BUSUtil.EnsureFolder("Assets/BUS_Generated/Meshes");
            var done = new Dictionary<Mesh, Mesh>();
            int n = 0;
            foreach (var g in gos.Where(IsStaticCandidate))
            {
                var mf = g.GetComponent<MeshFilter>();
                if (!mf || !mf.sharedMesh || BUSUtil.Tris(mf.sharedMesh) < 300) continue;
                if (mf.sharedMesh.name.Contains("_q")) continue; // already decimated
                if (!done.TryGetValue(mf.sharedMesh, out var simplified))
                {
                    simplified = Simplify(t, mf.sharedMesh, quality);
                    if (simplified == null) continue;
                    simplified.name = mf.sharedMesh.name + "_q" + Mathf.RoundToInt(quality * 100);
                    AssetDatabase.CreateAsset(simplified, AssetDatabase.GenerateUniqueAssetPath(outDir + "/" + simplified.name + ".asset"));
                    done[mf.sharedMesh] = simplified;
                }
                Undo.RecordObject(mf, "BUS");
                mf.sharedMesh = simplified;
                foreach (var mc in g.GetComponents<MeshCollider>()) { Undo.RecordObject(mc, "BUS"); mc.sharedMesh = simplified; }
                n++;
            }
            return n;
        }

        static Mesh Simplify(Type simplifierType, Mesh source, float quality)
        {
            if (!source.isReadable) return null; // enable Read/Write on the model importer to allow simplification
            var inst = Activator.CreateInstance(simplifierType);
            simplifierType.GetMethod("Initialize", new[] { typeof(Mesh) })?.Invoke(inst, new object[] { source });
            simplifierType.GetMethod("SimplifyMesh", new[] { typeof(float) })?.Invoke(inst, new object[] { quality });
            return simplifierType.GetMethod("ToMesh", Type.EmptyTypes)?.Invoke(inst, null) as Mesh;
        }

        static object BuildLODGroups(List<GameObject> gos, string backupDir)
        {
            int grouped = 0, generated = 0;
            // 1) group existing *_LOD0.._LODn siblings (e.g. from /blender-lod-generator)
            var parents = gos.Where(g => Regex.IsMatch(g.name, "_LOD0$") && g.transform.parent).Select(g => g.transform.parent.gameObject).Distinct();
            foreach (var p in parents.ToList())
            {
                if (p.GetComponent<LODGroup>()) continue;
                var levels = new List<Renderer[]>();
                for (int i = 0; i < 8; i++)
                {
                    var child = p.transform.Cast<Transform>().FirstOrDefault(c => Regex.IsMatch(c.name, "_LOD" + i + "$"));
                    if (child == null) break;
                    levels.Add(child.GetComponentsInChildren<Renderer>());
                }
                if (levels.Count < 2) continue;
                var lg = Undo.AddComponent<LODGroup>(p);
                lg.SetLODs(levels.Select((rs, i) => new LOD(LodHeight(i, levels.Count), rs)).ToArray());
                lg.RecalculateBounds();
                grouped++;
            }
            // 2) generate LOD1/LOD2 with UnityMeshSimplifier when available
            var t = BUSUtil.FindType("UnityMeshSimplifier.MeshSimplifier");
            if (t != null)
            {
                string outDir = BUSUtil.EnsureFolder("Assets/BUS_Generated/LODs");
                foreach (var g in gos.Where(IsStaticCandidate).ToList())
                {
                    var mf = g.GetComponent<MeshFilter>();
                    var mr = g.GetComponent<MeshRenderer>();
                    if (!mf || !mr || !mf.sharedMesh || g.GetComponentInParent<LODGroup>() || BUSUtil.Tris(mf.sharedMesh) <= 2000) continue;
                    var renderers = new List<Renderer[]> { new Renderer[] { mr } };
                    foreach (var q in new[] { 0.5f, 0.25f })
                    {
                        var m = Simplify(t, mf.sharedMesh, q);
                        if (m == null) break;
                        m.name = mf.sharedMesh.name + "_LOD" + renderers.Count;
                        AssetDatabase.CreateAsset(m, AssetDatabase.GenerateUniqueAssetPath(outDir + "/" + m.name + ".asset"));
                        var child = new GameObject(g.name + "_LOD" + renderers.Count);
                        Undo.RegisterCreatedObjectUndo(child, "BUS");
                        child.transform.SetParent(g.transform, false);
                        child.AddComponent<MeshFilter>().sharedMesh = m;
                        var cr = child.AddComponent<MeshRenderer>();
                        cr.sharedMaterials = mr.sharedMaterials;
                        cr.shadowCastingMode = ShadowCastingMode.Off;
                        GameObjectUtility.SetStaticEditorFlags(child, GameObjectUtility.GetStaticEditorFlags(g));
                        renderers.Add(new Renderer[] { cr });
                    }
                    if (renderers.Count < 2) continue;
                    var lg = Undo.AddComponent<LODGroup>(g);
                    lg.SetLODs(renderers.Select((rs, i) => new LOD(LodHeight(i, renderers.Count), rs)).ToArray());
                    lg.RecalculateBounds();
                    generated++;
                }
            }
            return new Dictionary<string, object> { { "grouped_existing", grouped }, { "generated", t != null ? (object)generated : "skipped: no UnityMeshSimplifier" } };
        }

        static float LodHeight(int i, int count)
        {
            float[] h = { 0.5f, 0.2f, 0.07f, 0.03f, 0.015f, 0.008f, 0.004f, 0.002f };
            return i == count - 1 ? Mathf.Min(h[Mathf.Min(i, h.Length - 1)], 0.02f) : h[Mathf.Min(i, h.Length - 1)];
        }

        /// <summary>Combine static MeshRenderers per scene+material into BUS_Combined/*. Originals are disabled, not deleted.</summary>
        static object Combine(List<GameObject> gos, string backupDir)
        {
            var candidates = gos.Where(g => IsStaticCandidate(g) && !g.GetComponentInParent<LODGroup>()).ToList();
            var groups = new Dictionary<string, List<CombineInstance>>();
            var mats = new Dictionary<string, Material>();
            var sources = new Dictionary<string, List<GameObject>>();
            foreach (var g in candidates)
            {
                var mf = g.GetComponent<MeshFilter>();
                var mr = g.GetComponent<MeshRenderer>();
                if (!mf || !mf.sharedMesh || !mr || !mr.enabled || !mf.sharedMesh.isReadable) continue;
                var sm = mr.sharedMaterials;
                for (int i = 0; i < Mathf.Min(sm.Length, mf.sharedMesh.subMeshCount); i++)
                {
                    if (!sm[i]) continue;
                    string key = g.scene.name + "|" + sm[i].GetInstanceID();
                    if (!groups.ContainsKey(key)) { groups[key] = new List<CombineInstance>(); mats[key] = sm[i]; sources[key] = new List<GameObject>(); }
                    groups[key].Add(new CombineInstance { mesh = mf.sharedMesh, subMeshIndex = i, transform = g.transform.localToWorldMatrix });
                    sources[key].Add(g);
                }
            }
            string outDir = BUSUtil.EnsureFolder("Assets/BUS_Generated/Combined");
            int made = 0;
            var disabled = new HashSet<GameObject>();
            foreach (var kv in groups.Where(k => k.Value.Count > 1))
            {
                var scene = sources[kv.Key][0].scene;
                var root = scene.GetRootGameObjects().FirstOrDefault(r => r.name == "BUS_Combined");
                if (!root)
                {
                    root = new GameObject("BUS_Combined");
                    SceneManager.MoveGameObjectToScene(root, scene);
                    Undo.RegisterCreatedObjectUndo(root, "BUS");
                }
                var mesh = new Mesh { name = "Combined_" + mats[kv.Key].name };
                if (kv.Value.Sum(c => (long)c.mesh.vertexCount) > 65000) mesh.indexFormat = IndexFormat.UInt32;
                mesh.CombineMeshes(kv.Value.ToArray(), true, true);
                AssetDatabase.CreateAsset(mesh, AssetDatabase.GenerateUniqueAssetPath(outDir + "/" + mesh.name + ".asset"));
                var go = new GameObject(mesh.name);
                Undo.RegisterCreatedObjectUndo(go, "BUS");
                go.transform.SetParent(root.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                go.AddComponent<MeshRenderer>().sharedMaterial = mats[kv.Key];
                GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccludeeStatic | StaticEditorFlags.ContributeGI);
                foreach (var src in sources[kv.Key]) disabled.Add(src);
                made++;
            }
            foreach (var g in disabled)
            {
                var mr = g.GetComponent<MeshRenderer>();
                Undo.RecordObject(mr, "BUS");
                mr.enabled = false; // colliders/scripts stay alive; only rendering moves to the combined mesh
            }
            return new Dictionary<string, object> { { "combined_meshes", made }, { "renderers_disabled", disabled.Count },
                                                     { "skipped_not_readable", candidates.Count(g => g.GetComponent<MeshFilter>() && g.GetComponent<MeshFilter>().sharedMesh && !g.GetComponent<MeshFilter>().sharedMesh.isReadable) } };
        }
    }

    /// <summary>Regex scan of Update/LateUpdate/FixedUpdate/OnGUI bodies for per-frame VR costs.</summary>
    public static class BUSScriptScanner
    {
        static readonly (string code, Regex re)[] Rules =
        {
            ("GetComponent", new Regex(@"\bGetComponents?(InChildren|InParent)?\s*<|\bGetComponent\s*\(")),
            ("Find", new Regex(@"\b(GameObject\.Find\w*|FindObjects?OfType|FindFirstObjectByType|FindAnyObjectByType|FindObjectsByType)\s*[<(]")),
            ("Camera.main", new Regex(@"\bCamera\.main\b")),
            ("LINQ", new Regex(@"\.(Where|Select|OrderBy|ToList|ToArray|Any|First|Count)\s*\(")),
            ("Alloc", new Regex(@"\bnew\s+(List|Dictionary|HashSet|Queue|Stack)\s*<|\bnew\s+\w+\s*\[")),
            ("StringConcat", new Regex("(\"\\s*\\+|\\+\\s*\"|string\\.Format|\\$\")")),
            ("Instantiate", new Regex(@"\b(Instantiate|Destroy)\s*\(")),
            ("DebugLog", new Regex(@"\bDebug\.Log\w*\s*\(")),
            ("SendMessage", new Regex(@"\b(SendMessage|BroadcastMessage)\s*\(")),
        };
        static readonly Regex HotMethod = new Regex(@"\bvoid\s+(Update|LateUpdate|FixedUpdate|OnGUI|OnTriggerStay|OnCollisionStay)\s*\(\s*\)");

        public static Dictionary<string, object> Scan(IEnumerable<string> assetPaths)
        {
            var files = new List<KeyValuePair<int, Dictionary<string, object>>>();
            var totals = new Dictionary<string, int>();
            int scanned = 0;
            foreach (var p in assetPaths)
            {
                if (!p.EndsWith(".cs") || !File.Exists(p)) continue;
                scanned++;
                string src = File.ReadAllText(p);
                var hits = new Dictionary<string, int>();
                var lines = new List<object>();
                foreach (Match m in HotMethod.Matches(src))
                {
                    int open = src.IndexOf('{', m.Index);
                    if (open < 0) continue;
                    int depth = 0, end = open;
                    for (; end < src.Length; end++)
                    {
                        if (src[end] == '{') depth++;
                        else if (src[end] == '}' && --depth == 0) break;
                    }
                    string body = src.Substring(open, Math.Max(0, end - open));
                    int baseLine = src.Take(open).Count(c => c == '\n') + 1;
                    var bodyLines = body.Split('\n');
                    for (int i = 0; i < bodyLines.Length; i++)
                    {
                        string line = bodyLines[i].Trim();
                        if (line.StartsWith("//")) continue;
                        foreach (var rule in Rules)
                        {
                            if (!rule.re.IsMatch(line)) continue;
                            hits[rule.code] = hits.TryGetValue(rule.code, out int n) ? n + 1 : 1;
                            totals[rule.code] = totals.TryGetValue(rule.code, out int tn) ? tn + 1 : 1;
                            if (lines.Count < 4) lines.Add(m.Groups[1].Value + ":" + (baseLine + i) + " " + rule.code);
                        }
                    }
                }
                int score = hits.Values.Sum();
                if (score > 0)
                    files.Add(new KeyValuePair<int, Dictionary<string, object>>(score, new Dictionary<string, object>
                    { { "file", p }, { "hits", hits }, { "examples", lines } }));
            }
            return new Dictionary<string, object>
            {
                {"scanned", scanned},
                {"files_with_hot_path_costs", files.Count},
                {"totals", totals},
                {"worst", files.OrderByDescending(k => k.Key).Take(10).Select(k => (object)k.Value).ToList()},
            };
        }
    }
}
