// Blender/Unity Skills - read-only audit of every loaded scene. Never modifies anything.
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace BlenderUnitySkills.Editor
{
    public static class BUSSceneAuditor
    {
        static readonly HashSet<string> SkipProps = new HashSet<string>
        {
            "m_GameObject", "m_Father", "m_Children", "m_CorrespondingSourceObject", "m_PrefabInstance",
            "m_PrefabAsset", "m_Script", "m_PrefabInternal", "m_PrefabParentObject", "m_EditorClassIdentifier"
        };

        public const float HotspotCell = 10f; // metres

        public static Dictionary<string, object> Run(BUSRequest r)
        {
            GameObject scopeRoot = BUSUtil.FindTarget(r.target);
            if (!string.IsNullOrEmpty(r.target) && scopeRoot == null)
                return BUSBridge.Error("Target '" + r.target + "' not found in loaded scenes");
            var gos = scopeRoot ? scopeRoot.GetComponentsInChildren<Transform>(true).Select(t => t.gameObject).ToList()
                                : BUSUtil.AllSceneObjects().ToList();

            var missingScripts = new List<object>();
            var missingRefs = new List<object>();
            var unassigned = new Dictionary<string, int>();
            var missingPrefabs = new List<object>();
            var errorMats = new List<object>();
            var nonConvex = new List<KeyValuePair<int, string>>();
            var illegalNonConvex = new List<object>();
            int missingScriptTotal = 0, missingRefTotal = 0;

            foreach (var go in gos)
            {
                if (go.CompareTag("EditorOnly")) continue;
                string path = BUSUtil.PathOf(go.transform);
                int ms = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(go);
                if (ms > 0) { missingScriptTotal += ms; if (missingScripts.Count < 25) missingScripts.Add(path + " (" + ms + ")"); }
                if (PrefabUtility.IsPrefabAssetMissing(go) && missingPrefabs.Count < 25) missingPrefabs.Add(path);

                foreach (var c in go.GetComponents<Component>())
                {
                    if (c == null || c is Transform) continue;
                    var so = new SerializedObject(c);
                    var it = so.GetIterator();
                    bool enter = true;
                    while (it.Next(enter))
                    {
                        enter = it.propertyType == SerializedPropertyType.Generic || it.isArray;
                        if (it.propertyType != SerializedPropertyType.ObjectReference || SkipProps.Contains(it.name)) continue;
                        if (it.objectReferenceValue != null) continue;
                        if (it.objectReferenceInstanceIDValue != 0)
                        {
                            missingRefTotal++;
                            if (missingRefs.Count < 25) missingRefs.Add(path + " :: " + c.GetType().Name + "." + it.propertyPath);
                        }
                        else if (c is MonoBehaviour && !it.propertyPath.Contains(".Array.data["))
                        {
                            string key = c.GetType().Name + "." + it.propertyPath;
                            unassigned[key] = unassigned.TryGetValue(key, out int n) ? n + 1 : 1;
                        }
                    }
                }

                var rend = go.GetComponent<Renderer>();
                if (rend != null && !(rend is ParticleSystemRenderer))
                {
                    var mats = rend.sharedMaterials;
                    if (mats.Length == 0 || mats.Any(BUSUtil.IsErrorMaterial))
                        if (errorMats.Count < 25) errorMats.Add(path);
                }
                foreach (var mc in go.GetComponents<MeshCollider>())
                {
                    if (mc.convex || mc.sharedMesh == null) continue;
                    nonConvex.Add(new KeyValuePair<int, string>(mc.sharedMesh.vertexCount, path));
                    var rb = mc.attachedRigidbody;
                    if (rb != null && !rb.isKinematic) illegalNonConvex.Add(path);
                }
            }

            var dc = DrawCalls(gos);
            var issues = new List<object>();
            System.Action<string, string, string> Add = (sev, code, msg) =>
                issues.Add(new Dictionary<string, object> { { "severity", sev }, { "code", code }, { "message", msg } });
            if (missingScriptTotal > 0) Add("FAIL", "MISSING_SCRIPTS", missingScriptTotal + " missing script component(s)");
            if (missingRefTotal > 0) Add("FAIL", "MISSING_REFERENCES", missingRefTotal + " reference(s) to deleted objects/assets");
            if (missingPrefabs.Count > 0) Add("FAIL", "MISSING_PREFABS", missingPrefabs.Count + " prefab instance(s) whose asset is gone");
            if (errorMats.Count > 0) Add("FAIL", "BROKEN_MATERIALS", errorMats.Count + " renderer(s) with missing/pink materials");
            if (illegalNonConvex.Count > 0) Add("FAIL", "NONCONVEX_DYNAMIC", illegalNonConvex.Count + " non-convex MeshCollider(s) on non-kinematic Rigidbodies");
            if (nonConvex.Count > 0) Add("WARN", "NONCONVEX_COLLIDERS", nonConvex.Count + " non-convex MeshCollider(s)");
            if ((int)dc["est_draw_calls"] > 150) Add("WARN", "DRAW_CALLS", dc["est_draw_calls"] + " estimated draw calls (Quest target ~100-150)");
            if (unassigned.Count > 0) Add("INFO", "UNASSIGNED_FIELDS", unassigned.Values.Sum() + " empty object fields on scripts (may be intentional)");

            string status = issues.Cast<Dictionary<string, object>>().Any(i => (string)i["severity"] == "FAIL") ? "FAIL"
                          : issues.Cast<Dictionary<string, object>>().Any(i => (string)i["severity"] == "WARN") ? "WARN" : "PASS";
            return new Dictionary<string, object>
            {
                {"status", status},
                {"scope", scopeRoot ? "object:" + BUSUtil.PathOf(scopeRoot.transform) : "scenes:" + string.Join(",", LoadedScenes())},
                {"objects_scanned", gos.Count},
                {"issues", issues},
                {"missing_scripts", missingScripts},
                {"missing_references", missingRefs},
                {"missing_prefab_assets", missingPrefabs},
                {"broken_materials", errorMats},
                {"nonconvex_mesh_colliders", nonConvex.OrderByDescending(k => k.Key).Take(15)
                    .Select(k => (object)(k.Value + " (" + k.Key + " verts)")).ToList()},
                {"nonconvex_on_dynamic_rigidbody", illegalNonConvex},
                {"unassigned_fields_top", unassigned.OrderByDescending(k => k.Value).Take(10)
                    .Select(k => (object)(k.Key + " x" + k.Value)).ToList()},
                {"rendering", dc},
            };
        }

        /// <summary>Removes missing-script components (Undo-able). dryRun lists them only.</summary>
        public static Dictionary<string, object> RemoveMissingScripts(BUSRequest r)
        {
            GameObject scopeRoot = BUSUtil.FindTarget(r.target);
            if (!string.IsNullOrEmpty(r.target) && scopeRoot == null)
                return BUSBridge.Error("Target '" + r.target + "' not found in loaded scenes");
            var gos = scopeRoot ? scopeRoot.GetComponentsInChildren<Transform>(true).Select(t => t.gameObject).ToList()
                                : BUSUtil.AllSceneObjects().ToList();
            var touched = new List<object>();
            int removed = 0;
            foreach (var go in gos)
            {
                int n = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(go);
                if (n == 0) continue;
                if (touched.Count < 40) touched.Add(BUSUtil.PathOf(go.transform) + " (" + n + ")");
                if (r.dryRun) { removed += n; continue; }
                Undo.RegisterCompleteObjectUndo(go, "BUS Remove Missing Scripts");
                removed += GameObjectUtility.RemoveMonoBehavioursWithMissingScript(go);
                UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(go.scene);
            }
            return new Dictionary<string, object>
            {
                {"status", r.dryRun ? "DRY_RUN" : "OK"}, {"removed", removed}, {"objects", touched},
                {"note", r.dryRun ? "" : "Scene marked dirty, not saved. Ctrl+Z restores the components."},
            };
        }

        static IEnumerable<string> LoadedScenes()
        {
            for (int i = 0; i < SceneManager.sceneCount; i++)
                if (SceneManager.GetSceneAt(i).isLoaded) yield return SceneManager.GetSceneAt(i).name;
        }

        /// <summary>Rough draw-call model: static-batched and instanced renderers share batches, others cost one per material.</summary>
        public static Dictionary<string, object> DrawCalls(IEnumerable<GameObject> gos)
        {
            int dynamicCalls = 0, shadowCasters = 0, renderers = 0, transparent = 0;
            long tris = 0;
            var staticBatches = new HashSet<Material>();
            var instanced = new HashSet<string>();
            var cells = new Dictionary<Vector3Int, int>();
            var cellTop = new Dictionary<Vector3Int, string>();
            var heavy = new List<KeyValuePair<long, string>>();
            bool realtimeShadows = BUSUtil.FindAll<Light>().Any(l => l.isActiveAndEnabled && l.shadows != LightShadows.None
                                                                            && l.lightmapBakeType != LightmapBakeType.Baked);
            foreach (var go in gos)
            {
                if (!go.activeInHierarchy) continue;
                var r = go.GetComponent<Renderer>();
                if (r == null || !r.enabled) continue;
                renderers++;
                var mats = r.sharedMaterials;
                Mesh mesh = null;
                var mf = go.GetComponent<MeshFilter>();
                if (mf) mesh = mf.sharedMesh;
                else if (r is SkinnedMeshRenderer smr) mesh = smr.sharedMesh;
                long t = BUSUtil.Tris(mesh);
                tris += t;
                bool isStatic = GameObjectUtility.AreStaticEditorFlagsSet(go, StaticEditorFlags.BatchingStatic);
                int cost = 0;
                foreach (var m in mats)
                {
                    if (m == null) continue;
                    if (m.renderQueue >= 3000) transparent++;
                    if (isStatic && !(r is SkinnedMeshRenderer)) { if (staticBatches.Add(m)) cost++; }
                    else if (m.enableInstancing && mesh != null) { if (instanced.Add(mesh.GetInstanceID() + ":" + m.GetInstanceID())) cost++; }
                    else cost++;
                }
                if (r.shadowCastingMode != ShadowCastingMode.Off && realtimeShadows) { shadowCasters++; cost += mats.Length; }
                dynamicCalls += cost;
                var b = r.bounds;
                var cell = Vector3Int.FloorToInt(b.center / HotspotCell);
                cells[cell] = (cells.TryGetValue(cell, out int c) ? c : 0) + cost;
                heavy.Add(new KeyValuePair<long, string>(t * System.Math.Max(1, mats.Length), BUSUtil.PathOf(go.transform)));
                if (!cellTop.ContainsKey(cell)) cellTop[cell] = go.name;
            }
            return new Dictionary<string, object>
            {
                {"renderers", renderers},
                {"tris", tris},
                {"est_draw_calls", dynamicCalls},
                {"realtime_shadow_casters", shadowCasters},
                {"transparent_materials_in_use", transparent},
                {"hotspots_10m", cells.OrderByDescending(k => k.Value).Take(5).Select(k => (object)new Dictionary<string, object>
                    {
                        {"center", (Vector3)k.Key * HotspotCell + Vector3.one * (HotspotCell / 2)},
                        {"est_draw_calls", k.Value},
                        {"example", cellTop[k.Key]},
                    }).ToList()},
                {"heaviest", heavy.OrderByDescending(k => k.Key).Take(8).Select(k => (object)k.Value).ToList()},
            };
        }
    }
}
