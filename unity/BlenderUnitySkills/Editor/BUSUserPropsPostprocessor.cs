// Blender/Unity Skills - applies Blender custom properties written by /blender-vr-optimize on FBX import:
//   bus_static = 1        -> static editor flags (batching, occlusion, GI, reflection probes)
//   bus_cast_shadows = 0  -> renderer shadow casting off
// (export_fbx.py exports custom properties; Unity passes them in as FBX user properties.)
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace BlenderUnitySkills.Editor
{
    public class BUSUserPropsPostprocessor : AssetPostprocessor
    {
        static readonly HashSet<string> NoShadowPaths = new HashSet<string>();

        void OnPostprocessGameObjectWithUserProperties(GameObject go, string[] names, object[] values)
        {
            for (int i = 0; i < names.Length; i++)
            {
                if (names[i] == "bus_static" && Truthy(values[i]))
                    GameObjectUtility.SetStaticEditorFlags(go, GameObjectUtility.GetStaticEditorFlags(go)
                        | StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic
                        | StaticEditorFlags.ContributeGI | StaticEditorFlags.ReflectionProbeStatic);
                else if (names[i] == "bus_cast_shadows" && !Truthy(values[i]))
                    NoShadowPaths.Add(assetPath + "|" + go.name);
            }
        }

        // Renderers are guaranteed to exist here, after all GameObjects have been processed.
        void OnPostprocessModel(GameObject root)
        {
            if (NoShadowPaths.Count == 0) return;
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                if (NoShadowPaths.Remove(assetPath + "|" + r.gameObject.name))
                    r.shadowCastingMode = ShadowCastingMode.Off;
        }

        static bool Truthy(object v)
        {
            try { return Convert.ToSingle(v) != 0f; }
            catch { return v is string s && (s == "true" || s == "True" || s == "1"); }
        }
    }
}
