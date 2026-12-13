// Blender/Unity Skills - request bridge between Claude Code (via Unity MCP) and Unity Editor.
//
// Protocol (token-light):
//   1. Claude writes  <Project>/Temp/BUS/request.json   e.g. {"command":"scene_audit"}
//   2. Claude runs the menu item  "Tools/Blender-Unity Skills/Run Request"  via Unity MCP
//   3. Result: one console line  "BUS_JSON:{...}"  and  <Project>/Temp/BUS/result.json
// Every command also works from the menu with defaults (current selection / whole project).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace BlenderUnitySkills.Editor
{
    [Serializable]
    public class BUSRequest
    {
        public string command = "";
        public string mode = "";        // audit | plan | apply
        public string level = "";       // low | medium | high | ultra
        public string target = "";      // GameObject path/name, asset path, or script name ("" = whole project / scene)
        public string path = "";        // asset path (model, folder)
        public string outDir = "";      // asset folder for generated assets
        public string preset = "";
        public string name = "";
        public bool noBackup;           // default false => backups ON
        public bool dryRun;
        public bool stripDetails;
        public bool overwrite;          // make_prefabs: replace existing prefabs
        public int maxParticles;
        public float x, y, z;           // optional spawn position
        public bool usePosition;
    }

    public static class BUSBridge
    {
        public const string Version = "1.0.0";
        public const string Menu = "Tools/Blender-Unity Skills/";

        public static string Dir => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Temp", "BUS"));

        [MenuItem(Menu + "Run Request", priority = 0)]
        public static void RunRequestMenu() => RunRequest();

        [MenuItem(Menu + "Ping", priority = 1)]
        public static void PingMenu() => Emit(Ping());

        [MenuItem(Menu + "Audit Active Scene", priority = 20)]
        public static void SceneAuditMenu() => Emit(BUSSceneAuditor.Run(new BUSRequest { command = "scene_audit" }));

        [MenuItem(Menu + "VR Audit (Selection or Whole Project)", priority = 21)]
        public static void VRAuditMenu()
        {
            var sel = Selection.activeGameObject;
            Emit(BUSVROptimizer.Run(new BUSRequest { command = "vr", mode = "audit", target = sel ? BUSUtil.PathOf(sel.transform) : "" }));
        }

        /// <summary>Reads Temp/BUS/request.json, runs it, writes result.json and logs BUS_JSON.</summary>
        public static string RunRequest()
        {
            string reqPath = Path.Combine(Dir, "request.json");
            if (!File.Exists(reqPath))
                return Emit(Error("No request file at " + reqPath + ". Write it first, then run this menu item."));
            BUSRequest req;
            try
            {
                req = JsonUtility.FromJson<BUSRequest>(File.ReadAllText(reqPath));
            }
            catch (Exception e)
            {
                return Emit(Error("Bad request.json: " + e.Message));
            }
            // Archive so an accidental second click does not repeat a destructive request.
            string done = Path.Combine(Dir, "request.last.json");
            if (File.Exists(done)) File.Delete(done);
            File.Move(reqPath, done);
            return Emit(Dispatch(req));
        }

        public static Dictionary<string, object> Dispatch(BUSRequest r)
        {
            try
            {
                switch ((r.command ?? "").Trim().ToLowerInvariant())
                {
                    case "ping": return Ping();
                    case "scene_audit": return BUSSceneAuditor.Run(r);
                    case "remove_missing_scripts": return BUSSceneAuditor.RemoveMissingScripts(r);
                    case "vr": return BUSVROptimizer.Run(r);
                    case "vr_audit": r.mode = "audit"; return BUSVROptimizer.Run(r);
                    case "vr_plan": r.mode = "plan"; return BUSVROptimizer.Run(r);
                    case "vr_apply": r.mode = "apply"; return BUSVROptimizer.Run(r);
                    case "place_model": return BUSAssetOps.PlaceModel(r);
                    case "verify": return BUSAssetOps.Verify(r);
                    case "make_prefabs": return BUSAssetOps.MakePrefabs(r);
                    case "vfx_create": return BUSVFXBuilder.Create(r);
                    case "sfx_wire": return BUSAudioWiring.Wire(r);
                    case "reverb_zone": return BUSAudioWiring.ReverbZone(r);
                    case "options_scaffold": return BUSOptionsScaffold.Create(r);
                    default: return Error("Unknown command '" + r.command + "'");
                }
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                return Error(e.GetType().Name + ": " + e.Message);
            }
        }

        public static Dictionary<string, object> Ping()
        {
            var rp = GraphicsSettings.currentRenderPipeline;
            return new Dictionary<string, object>
            {
                {"status", "OK"},
                {"bus_version", Version},
                {"unity", Application.unityVersion},
                {"project_assets_dir", Application.dataPath},
                {"active_scene", SceneManager.GetActiveScene().path},
                {"render_pipeline", rp ? rp.GetType().Name : "Built-in"},
                {"xri", BUSUtil.FindType("UnityEngine.XR.Interaction.Toolkit.XRBaseInteractor") != null
                        || BUSUtil.FindType("UnityEngine.XR.Interaction.Toolkit.Interactors.XRBaseInteractor") != null},
                {"mesh_simplifier", BUSUtil.FindType("UnityMeshSimplifier.MeshSimplifier") != null},
                {"platform", EditorUserBuildSettings.activeBuildTarget.ToString()},
            };
        }

        public static Dictionary<string, object> Error(string msg) =>
            new Dictionary<string, object> { { "status", "ERROR" }, { "error", msg } };

        public static string Emit(Dictionary<string, object> result)
        {
            string json = BUSJson.Serialize(result);
            Directory.CreateDirectory(Dir);
            File.WriteAllText(Path.Combine(Dir, "result.json"), json);
            // Very long results are summarised in the console; the full JSON is in result.json.
            Debug.Log("BUS_JSON:" + (json.Length <= 12000 ? json : json.Substring(0, 12000) + "...(truncated; read Temp/BUS/result.json)"));
            return json;
        }
    }

    public static class BUSUtil
    {
        public static IEnumerable<GameObject> AllSceneObjects(bool includeInactive = true)
        {
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var s = SceneManager.GetSceneAt(i);
                if (!s.isLoaded) continue;
                foreach (var root in s.GetRootGameObjects())
                    foreach (var t in root.GetComponentsInChildren<Transform>(includeInactive))
                        yield return t.gameObject;
            }
        }

        /// <summary>Find a scene GameObject by hierarchy path ("A/B/C") or by unique name (inactive included).</summary>
        public static GameObject FindTarget(string target)
        {
            if (string.IsNullOrEmpty(target)) return null;
            GameObject byName = null;
            foreach (var go in AllSceneObjects())
            {
                if (PathOf(go.transform) == target) return go;
                if (byName == null && go.name == target) byName = go;
            }
            return byName;
        }

        public static string PathOf(Transform t)
        {
            var parts = new List<string>();
            for (; t != null; t = t.parent) parts.Add(t.name);
            parts.Reverse();
            return string.Join("/", parts);
        }

        public static long Tris(Mesh m)
        {
            if (m == null) return 0;
            long n = 0;
            for (int i = 0; i < m.subMeshCount; i++)
                if (m.GetTopology(i) == MeshTopology.Triangles) n += m.GetIndexCount(i) / 3;
            return n;
        }

        public static Type FindType(string fullName)
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                var t = asm.GetType(fullName, false);
                if (t != null) return t;
            }
            return null;
        }

        public static T[] FindAll<T>(bool includeInactive = false) where T : Object
        {
#if UNITY_2023_1_OR_NEWER
            return Object.FindObjectsByType<T>(includeInactive ? FindObjectsInactive.Include : FindObjectsInactive.Exclude, FindObjectsSortMode.None);
#else
            return Object.FindObjectsOfType<T>(includeInactive);
#endif
        }

        public static List<object> Cap<T>(IEnumerable<T> items, int n = 20) => items.Take(n).Cast<object>().ToList();

        public static string EnsureFolder(string assetFolder)
        {
            assetFolder = assetFolder.Replace('\\', '/').TrimEnd('/');
            if (!assetFolder.StartsWith("Assets")) assetFolder = "Assets/" + assetFolder.TrimStart('/');
            if (AssetDatabase.IsValidFolder(assetFolder)) return assetFolder;
            string parent = "Assets";
            foreach (var part in assetFolder.Split('/').Skip(1))
            {
                string next = parent + "/" + part;
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(parent, part);
                parent = next;
            }
            return assetFolder;
        }

        public static Bounds WorldBounds(GameObject go)
        {
            var rs = go.GetComponentsInChildren<Renderer>(true);
            if (rs.Length == 0) return new Bounds(go.transform.position, Vector3.zero);
            var b = rs[0].bounds;
            foreach (var r in rs) b.Encapsulate(r.bounds);
            return b;
        }

        public static bool IsErrorMaterial(Material m) =>
            m == null || m.shader == null || m.shader.name == "Hidden/InternalErrorShader" || !m.shader.isSupported;
    }
}
