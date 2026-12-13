// Blender/Unity Skills - model placement, verification and prefab generation for Blender exports.
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace BlenderUnitySkills.Editor
{
    public static class BUSAssetOps
    {
        /// <summary>Import (refresh) a model, drop it into the active scene, then verify it.</summary>
        public static Dictionary<string, object> PlaceModel(BUSRequest r)
        {
            if (string.IsNullOrEmpty(r.path)) return BUSBridge.Error("path (Assets/...fbx) is required");
            AssetDatabase.ImportAsset(r.path, ImportAssetOptions.ForceUpdate);
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(r.path);
            if (model == null) return BUSBridge.Error("No model at '" + r.path + "' (is the file inside Assets/?)");
            var go = (GameObject)PrefabUtility.InstantiatePrefab(model);
            Undo.RegisterCreatedObjectUndo(go, "BUS Place Model");
            if (!string.IsNullOrEmpty(r.name)) go.name = r.name;
            if (r.usePosition) go.transform.position = new Vector3(r.x, r.y, r.z);
            Selection.activeGameObject = go;
            var v = VerifyObject(go);
            v["placed"] = BUSUtil.PathOf(go.transform);
            v["asset"] = r.path;
            return v;
        }

        public static Dictionary<string, object> Verify(BUSRequest r)
        {
            var go = BUSUtil.FindTarget(r.target);
            if (go == null) return BUSBridge.Error("Target '" + r.target + "' not found in loaded scenes");
            return VerifyObject(go);
        }

        /// <summary>Checks a Blender import: identity rotation/scale, plausible metric size, valid materials.</summary>
        public static Dictionary<string, object> VerifyObject(GameObject go)
        {
            var b = BUSUtil.WorldBounds(go);
            var rends = go.GetComponentsInChildren<Renderer>(true);
            var mats = rends.SelectMany(x => x.sharedMaterials).ToList();
            var meshes = go.GetComponentsInChildren<MeshFilter>(true).Select(f => f.sharedMesh)
                .Concat(go.GetComponentsInChildren<SkinnedMeshRenderer>(true).Select(s => s.sharedMesh)).Where(m => m).ToList();
            var issues = new List<object>();
            var t = go.transform;
            var rot = t.localEulerAngles;
            if ((t.localScale - Vector3.one).sqrMagnitude > 1e-4f)
                issues.Add("Root scale " + t.localScale + " (expected 1,1,1: apply transforms / FBX_SCALE_UNITS)");
            if (Quaternion.Angle(t.localRotation, Quaternion.identity) > 0.5f)
                issues.Add("Root rotation " + rot + " (expected 0: export with Apply Transform, -Z forward, Y up)");
            foreach (var child in go.GetComponentsInChildren<Transform>(true).Skip(1))
                if (Mathf.Abs(Mathf.Abs(child.localEulerAngles.x) - 270f) < 0.5f || Mathf.Abs(child.localEulerAngles.x - 90f) < 0.5f)
                { issues.Add("Child '" + child.name + "' has a +/-90 X rotation (axis conversion not baked)"); break; }
            float maxDim = Mathf.Max(b.size.x, b.size.y, b.size.z);
            if (maxDim > 0 && maxDim < 0.01f) issues.Add("Tiny bounds (" + maxDim + " m): unit scale problem (cm vs m?)");
            if (maxDim > 200f) issues.Add("Huge bounds (" + maxDim + " m): unit scale problem?");
            int broken = mats.Count(BUSUtil.IsErrorMaterial);
            if (broken > 0) issues.Add(broken + " missing/pink material slot(s)");
            if (rends.Length == 0) issues.Add("No renderers");
            return new Dictionary<string, object>
            {
                {"status", issues.Count == 0 ? "PASS" : "WARN"},
                {"object", go.name},
                {"bounds_size_m", b.size},
                {"bounds_center", b.center},
                {"pivot_to_bottom_m", t.position.y - b.min.y},
                {"rotation", rot},
                {"scale", t.localScale},
                {"renderers", rends.Length},
                {"tris", meshes.Sum(BUSUtil.Tris)},
                {"materials", BUSUtil.Cap(mats.Where(m => m).Select(m => m.name + " [" + m.shader.name + "]").Distinct(), 10)},
                {"lodgroup", go.GetComponentInChildren<LODGroup>() != null},
                {"issues", issues},
            };
        }

        /// <summary>One prefab (variant of the model) per model under r.path; optional box collider.</summary>
        public static Dictionary<string, object> MakePrefabs(BUSRequest r)
        {
            if (string.IsNullOrEmpty(r.path)) return BUSBridge.Error("path (model or folder under Assets/) is required");
            AssetDatabase.Refresh();
            IEnumerable<string> models = AssetDatabase.IsValidFolder(r.path)
                ? AssetDatabase.FindAssets("t:Model", new[] { r.path }).Select(AssetDatabase.GUIDToAssetPath)
                : new[] { r.path };
            string outDir = BUSUtil.EnsureFolder(string.IsNullOrEmpty(r.outDir)
                ? "Assets/Prefabs/" + Path.GetFileName(r.path.TrimEnd('/'))
                : r.outDir);
            string collider = string.IsNullOrEmpty(r.preset) ? "box" : r.preset.ToLowerInvariant(); // box | convex | none
            var results = new List<object>();
            int made = 0, skipped = 0;
            foreach (var p in models.Distinct())
            {
                var mi = AssetImporter.GetAtPath(p) as ModelImporter;
                if (mi == null) continue;
                if (mi.importCameras || mi.importLights)
                {
                    mi.importCameras = false;
                    mi.importLights = false;
                    mi.SaveAndReimport();
                }
                var model = AssetDatabase.LoadAssetAtPath<GameObject>(p);
                string prefabPath = outDir + "/" + Path.GetFileNameWithoutExtension(p) + ".prefab";
                if (File.Exists(prefabPath) && !r.overwrite)
                {
                    skipped++;
                    results.Add(new Dictionary<string, object> { { "prefab", prefabPath }, { "skipped", "exists (set overwrite=true)" } });
                    continue;
                }
                if (r.dryRun)
                {
                    results.Add(new Dictionary<string, object> { { "model", p }, { "prefab", prefabPath } });
                    continue;
                }
                var inst = (GameObject)PrefabUtility.InstantiatePrefab(model);
                try
                {
                    if (collider != "none" && inst.GetComponentInChildren<Collider>() == null)
                    {
                        if (collider == "convex")
                        {
                            var mf = inst.GetComponentInChildren<MeshFilter>();
                            if (mf && mf.sharedMesh) { var mc = mf.gameObject.AddComponent<MeshCollider>(); mc.sharedMesh = mf.sharedMesh; mc.convex = true; }
                        }
                        else
                        {
                            var b = BUSUtil.WorldBounds(inst);
                            var bc = inst.AddComponent<BoxCollider>();
                            bc.center = inst.transform.InverseTransformPoint(b.center);
                            bc.size = b.size;
                        }
                    }
                    PrefabUtility.SaveAsPrefabAsset(inst, prefabPath, out bool ok);
                    var v = VerifyObject(inst);
                    results.Add(new Dictionary<string, object>
                    {
                        {"prefab", prefabPath}, {"ok", ok}, {"tris", v["tris"]}, {"size_m", v["bounds_size_m"]},
                        {"lodgroup", v["lodgroup"]}, {"issues", v["issues"]},
                    });
                    if (ok) made++;
                }
                finally
                {
                    Object.DestroyImmediate(inst);
                }
            }
            AssetDatabase.SaveAssets();
            return new Dictionary<string, object>
            {
                {"status", r.dryRun ? "DRY_RUN" : "OK"}, {"out_dir", outDir}, {"made", made}, {"skipped", skipped},
                {"collider", collider}, {"prefabs", BUSUtil.Cap(results, 50)},
            };
        }
    }
}
