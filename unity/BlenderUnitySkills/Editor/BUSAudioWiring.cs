// Blender/Unity Skills - wires 3D AudioSources (BUSSpatialAudio) and AudioReverbZones.
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Audio;

namespace BlenderUnitySkills.Editor
{
    public static class BUSAudioWiring
    {
        /// <summary>target: scene object; preset: footstep|impact|voice|ambience|ui; path: optional folder/clip of AudioClips.</summary>
        public static Dictionary<string, object> Wire(BUSRequest r)
        {
            var go = string.IsNullOrEmpty(r.target) ? Selection.activeGameObject : BUSUtil.FindTarget(r.target);
            if (go == null) return BUSBridge.Error("Target not found (pass target or select an object)");
            if (!System.Enum.TryParse(string.IsNullOrEmpty(r.preset) ? "Impact" : r.preset, true, out BUSSpatialAudio.Preset preset))
                return BUSBridge.Error("preset must be footstep|impact|voice|ambience|ui");

            // Unity "fake null": never use ?? with UnityEngine.Object results.
            var src = go.GetComponent<AudioSource>();
            if (!src) src = Undo.AddComponent<AudioSource>(go);
            var sa = go.GetComponent<BUSSpatialAudio>();
            if (!sa) sa = Undo.AddComponent<BUSSpatialAudio>(go);
            Undo.RecordObject(src, "BUS SFX");
            Undo.RecordObject(sa, "BUS SFX");
            sa.preset = preset;
            BUSSpatialAudio.ApplyPreset(src, preset);
            if (preset == BUSSpatialAudio.Preset.Footstep) { sa.pitchRange = new Vector2(0.9f, 1.1f); sa.retriggerGuard = 0.12f; }
            if (preset == BUSSpatialAudio.Preset.Voice) { sa.pitchRange = Vector2.one; sa.volumeRange = Vector2.one; }

            var clips = new List<AudioClip>();
            var importerChanges = 0;
            if (!string.IsNullOrEmpty(r.path))
            {
                IEnumerable<string> paths = AssetDatabase.IsValidFolder(r.path)
                    ? AssetDatabase.FindAssets("t:AudioClip", new[] { r.path }).Select(AssetDatabase.GUIDToAssetPath)
                    : new[] { r.path };
                foreach (var p in paths)
                {
                    importerChanges += OptimizeImporter(p, preset) ? 1 : 0;
                    var c = AssetDatabase.LoadAssetAtPath<AudioClip>(p);
                    if (c) clips.Add(c);
                }
                if (clips.Count > 0)
                {
                    sa.clips = clips.ToArray();
                    if (preset == BUSSpatialAudio.Preset.Ambience) src.clip = clips[0];
                }
            }

            string group = AssignMixerGroup(src, preset);
            EditorUtility.SetDirty(go);
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(go.scene);
            return new Dictionary<string, object>
            {
                {"status", "OK"}, {"object", BUSUtil.PathOf(go.transform)}, {"preset", preset.ToString()},
                {"min_max_distance", new[] { src.minDistance, src.maxDistance }}, {"rolloff", src.rolloffMode.ToString()},
                {"pitch_range", new[] { sa.pitchRange.x, sa.pitchRange.y }}, {"clips", clips.Count},
                {"importers_optimized", importerChanges}, {"mixer_group", group},
                {"usage", preset == BUSSpatialAudio.Preset.Ambience ? "plays on awake (loop)" : "GetComponent<BUSSpatialAudio>().Play()  (Impact preset also auto-plays on collisions)"},
            };
        }

        /// <summary>3D clips must be mono; short SFX decompress on load, long beds stream.</summary>
        static bool OptimizeImporter(string path, BUSSpatialAudio.Preset preset)
        {
            var ai = AssetImporter.GetAtPath(path) as AudioImporter;
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(path);
            if (ai == null || clip == null) return false;
            bool changed = false;
            if (preset != BUSSpatialAudio.Preset.UI && preset != BUSSpatialAudio.Preset.Ambience && !ai.forceToMono) { ai.forceToMono = true; changed = true; }
            var s = ai.defaultSampleSettings;
            var load = clip.length > 10f ? AudioClipLoadType.Streaming : clip.length > 2f ? AudioClipLoadType.CompressedInMemory : AudioClipLoadType.DecompressOnLoad;
            if (s.loadType != load) { s.loadType = load; changed = true; }
            if (s.compressionFormat != AudioCompressionFormat.Vorbis && clip.length > 1f) { s.compressionFormat = AudioCompressionFormat.Vorbis; s.quality = 0.6f; changed = true; }
            if (!changed) return false;
            ai.defaultSampleSettings = s;
            ai.SaveAndReimport();
            return true;
        }

        static string AssignMixerGroup(AudioSource src, BUSSpatialAudio.Preset preset)
        {
            string want = preset == BUSSpatialAudio.Preset.Voice ? "Voice" : preset == BUSSpatialAudio.Preset.Ambience ? "Ambience" : "SFX";
            foreach (var guid in AssetDatabase.FindAssets("t:AudioMixer", new[] { "Assets" }))
            {
                var mixer = AssetDatabase.LoadAssetAtPath<AudioMixer>(AssetDatabase.GUIDToAssetPath(guid));
                if (!mixer) continue;
                var g = mixer.FindMatchingGroups(want).FirstOrDefault()
                        ?? (want == "Ambience" ? mixer.FindMatchingGroups("SFX").FirstOrDefault() : null);
                if (g != null) { src.outputAudioMixerGroup = g; return mixer.name + "/" + g.name; }
            }
            return "none (no AudioMixer group named " + want + ")";
        }

        /// <summary>preset: cave|hall|large_hall|corridor|room|outdoors|forest|city|underwater; target optional (sized from its bounds).</summary>
        public static Dictionary<string, object> ReverbZone(BUSRequest r)
        {
            var presets = new Dictionary<string, AudioReverbPreset>
            {
                {"cave", AudioReverbPreset.Cave}, {"hall", AudioReverbPreset.Concerthall}, {"large_hall", AudioReverbPreset.Hangar},
                {"corridor", AudioReverbPreset.StoneCorridor}, {"room", AudioReverbPreset.Room}, {"outdoors", AudioReverbPreset.Plain},
                {"forest", AudioReverbPreset.Forest}, {"city", AudioReverbPreset.City}, {"mountains", AudioReverbPreset.Mountains},
                {"underwater", AudioReverbPreset.Underwater}, {"sewer", AudioReverbPreset.SewerPipe},
            };
            string key = (r.preset ?? "").ToLowerInvariant();
            if (!presets.TryGetValue(key, out var preset))
                return BUSBridge.Error("preset must be one of: " + string.Join(", ", presets.Keys));
            var area = BUSUtil.FindTarget(r.target);
            if (!string.IsNullOrEmpty(r.target) && area == null) return BUSBridge.Error("Target '" + r.target + "' not found");

            var go = new GameObject(string.IsNullOrEmpty(r.name) ? "ReverbZone_" + key : r.name);
            Undo.RegisterCreatedObjectUndo(go, "BUS Reverb Zone");
            var zone = go.AddComponent<AudioReverbZone>();
            zone.reverbPreset = preset;
            if (area != null)
            {
                var b = BUSUtil.WorldBounds(area);
                var cols = area.GetComponentsInChildren<Collider>();
                if (cols.Length > 0) { b = cols[0].bounds; foreach (var c in cols) b.Encapsulate(c.bounds); }
                go.transform.position = b.center;
                go.transform.SetParent(area.transform, true);
                float radius = Mathf.Max(1f, b.extents.magnitude);
                zone.minDistance = radius * 0.7f;   // full effect inside the space
                zone.maxDistance = radius + 4f;     // blends out just past the walls
            }
            else
            {
                if (r.usePosition) go.transform.position = new Vector3(r.x, r.y, r.z);
                zone.minDistance = 10f;
                zone.maxDistance = 25f;
            }
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(go.scene);
            return new Dictionary<string, object>
            {
                {"status", "OK"}, {"zone", BUSUtil.PathOf(go.transform)}, {"preset", preset.ToString()},
                {"min_distance", zone.minDistance}, {"max_distance", zone.maxDistance},
                {"note", "Zones blend by distance; overlapping zones mix. One zone per acoustic space is enough."},
            };
        }
    }
}
