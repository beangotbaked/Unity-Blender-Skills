// Blender/Unity Skills - builds VR-safe particle prefabs (strict caps, no collision/lights/trails,
// small max screen size) and registers them with a BUSVFXPool in the active scene.
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace BlenderUnitySkills.Editor
{
    public static class BUSVFXBuilder
    {
        public static readonly string[] Presets = { "sparks", "impact_burst", "push_wave", "cave_dust" };
        const string DefaultDir = "Assets/BlenderUnitySkills/Generated/VFX";

        public static Dictionary<string, object> Create(BUSRequest r)
        {
            string preset = (r.preset ?? "").ToLowerInvariant();
            if (!Presets.Contains(preset)) return BUSBridge.Error("preset must be one of: " + string.Join(", ", Presets));
            string dir = BUSUtil.EnsureFolder(string.IsNullOrEmpty(r.outDir) ? DefaultDir : r.outDir);
            string name = string.IsNullOrEmpty(r.name) ? "VFX_" + preset : r.name;
            bool additive = preset == "sparks";
            var mat = GetMaterial(dir, additive);

            var go = new GameObject(name);
            try
            {
                var ps = go.AddComponent<ParticleSystem>();
                var pr = go.GetComponent<ParticleSystemRenderer>();
                pr.sharedMaterial = mat;
                pr.shadowCastingMode = ShadowCastingMode.Off;
                pr.receiveShadows = false;
                pr.maxParticleSize = 0.25f;          // limits full-screen overdraw when an effect is at the face
                pr.sortMode = ParticleSystemSortMode.None;
                var main = ps.main;
                main.playOnAwake = false;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.scalingMode = ParticleSystemScalingMode.Hierarchy;
                var emission = ps.emission;
                var shape = ps.shape;
                var col = ps.colorOverLifetime;
                col.enabled = true;
                var size = ps.sizeOverLifetime;
                int cap;

                switch (preset)
                {
                    case "sparks":
                        cap = Cap(r, 24);
                        main.duration = 0.3f; main.loop = false;
                        main.startLifetime = new ParticleSystem.MinMaxCurve(0.25f, 0.6f);
                        main.startSpeed = new ParticleSystem.MinMaxCurve(2f, 6f);
                        main.startSize = new ParticleSystem.MinMaxCurve(0.008f, 0.02f);
                        main.gravityModifier = 1f;
                        main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.85f, 0.4f), new Color(1f, 0.45f, 0.1f));
                        emission.rateOverTime = 0;
                        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)Mathf.Min(14, cap), (short)cap) });
                        shape.shapeType = ParticleSystemShapeType.Cone; shape.angle = 25f; shape.radius = 0.01f;
                        col.color = Fade(Color.white, 0.7f);
                        size.enabled = true; size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0, 1, 1, 0.2f));
                        pr.renderMode = ParticleSystemRenderMode.Stretch; pr.velocityScale = 0.04f; pr.lengthScale = 1f;
                        break;
                    case "impact_burst":
                        cap = Cap(r, 16);
                        main.duration = 0.4f; main.loop = false;
                        main.startLifetime = new ParticleSystem.MinMaxCurve(0.2f, 0.45f);
                        main.startSpeed = new ParticleSystem.MinMaxCurve(0.6f, 2.5f);
                        main.startSize = new ParticleSystem.MinMaxCurve(0.04f, 0.12f);
                        main.startColor = new Color(0.85f, 0.8f, 0.75f, 0.8f);
                        emission.rateOverTime = 0;
                        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)Mathf.Min(10, cap)) });
                        shape.shapeType = ParticleSystemShapeType.Hemisphere; shape.radius = 0.03f;
                        col.color = Fade(Color.white, 0.25f);
                        size.enabled = true; size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0, 0.6f, 1, 1.4f));
                        var limit = ps.limitVelocityOverLifetime; limit.enabled = true; limit.limit = 1.5f; limit.dampen = 0.3f;
                        break;
                    case "push_wave":
                        cap = Cap(r, 3);
                        main.duration = 0.35f; main.loop = false;
                        main.startLifetime = 0.35f;
                        main.startSpeed = 0f;
                        main.startSize = 0.3f;
                        main.startColor = new Color(0.7f, 0.9f, 1f, 0.6f);
                        main.startRotation3D = false;
                        emission.rateOverTime = 0;
                        emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 1) });
                        shape.enabled = false;
                        col.color = Fade(Color.white, 0f);
                        size.enabled = true; size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0, 0.3f, 1, 6f));
                        pr.renderMode = ParticleSystemRenderMode.HorizontalBillboard; // flat ring on the ground plane of the effect
                        pr.alignment = ParticleSystemRenderSpace.Local;
                        pr.maxParticleSize = 3f;   // the wave is meant to be large, but there is only one particle
                        break;
                    default: // cave_dust (ambient, looping, not pooled)
                        cap = Cap(r, 60);
                        main.duration = 10f; main.loop = true; main.prewarm = true; main.playOnAwake = true;
                        main.startLifetime = new ParticleSystem.MinMaxCurve(8f, 12f);
                        main.startSpeed = new ParticleSystem.MinMaxCurve(0.01f, 0.05f);
                        main.startSize = new ParticleSystem.MinMaxCurve(0.006f, 0.02f);
                        main.startColor = new Color(1f, 0.95f, 0.85f, 0.35f);
                        emission.rateOverTime = Mathf.Max(1f, cap / 10f);
                        shape.shapeType = ParticleSystemShapeType.Box; shape.scale = new Vector3(8f, 4f, 8f);
                        col.color = FadeInOut(0.35f);
                        var noise = ps.noise; noise.enabled = true; noise.strength = 0.05f; noise.frequency = 0.2f;
                        noise.quality = ParticleSystemNoiseQuality.Low; noise.octaveCount = 1;
                        main.cullingMode = ParticleSystemCullingMode.Pause;
                        break;
                }
                main.maxParticles = cap;
                main.stopAction = main.loop ? ParticleSystemStopAction.None : ParticleSystemStopAction.Callback;
                if (preset != "cave_dust") go.AddComponent<BUSPooledEffect>();

                string path = AssetDatabase.GenerateUniqueAssetPath(dir + "/" + name + ".prefab");
                if (r.overwrite) path = dir + "/" + name + ".prefab";
                var prefab = PrefabUtility.SaveAsPrefabAsset(go, path);
                string pool = preset == "cave_dust" ? "n/a (ambient: place the prefab in the cave)" : RegisterInPool(preset, prefab.GetComponent<BUSPooledEffect>());
                return new Dictionary<string, object>
                {
                    {"status", "OK"}, {"prefab", path}, {"preset", preset}, {"max_particles", cap},
                    {"material", AssetDatabase.GetAssetPath(mat)}, {"pool", pool},
                    {"usage", preset == "cave_dust" ? "Drag into the scene" : "BUSVFXPool.Spawn(\"" + preset + "\", pos, rot)"},
                };
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        static int Cap(BUSRequest r, int def) => r.maxParticles > 0 ? Mathf.Min(r.maxParticles, def * 4) : def;

        static ParticleSystem.MinMaxGradient Fade(Color c, float endAlpha)
        {
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(c, 0), new GradientColorKey(c, 1) },
                      new[] { new GradientAlphaKey(1, 0), new GradientAlphaKey(endAlpha, 1) });
            return new ParticleSystem.MinMaxGradient(g);
        }

        static ParticleSystem.MinMaxGradient FadeInOut(float peak)
        {
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                      new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(peak, 0.3f), new GradientAlphaKey(peak, 0.7f), new GradientAlphaKey(0, 1) });
            return new ParticleSystem.MinMaxGradient(g);
        }

        static string RegisterInPool(string key, BUSPooledEffect fx)
        {
            var pool = BUSUtil.FindAll<BUSVFXPool>().FirstOrDefault();
            if (pool == null)
            {
                var go = new GameObject("BUS_VFXPool");
                Undo.RegisterCreatedObjectUndo(go, "BUS VFX Pool");
                pool = go.AddComponent<BUSVFXPool>();
            }
            Undo.RecordObject(pool, "BUS VFX Pool");
            var e = pool.effects.FirstOrDefault(x => x.key == key);
            if (e == null) pool.effects.Add(e = new BUSVFXPool.Entry { key = key });
            e.prefab = fx;
            e.prewarm = key == "push_wave" ? 2 : 4;
            e.maxInstances = key == "push_wave" ? 3 : 8;
            EditorUtility.SetDirty(pool);
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(pool.gameObject.scene);
            return BUSUtil.PathOf(pool.transform) + " [" + key + "] budget " + pool.globalParticleBudget;
        }

        /// <summary>Unlit particle material for the active pipeline (URP, built-in), additive or alpha-blended.</summary>
        static Material GetMaterial(string dir, bool additive)
        {
            string path = dir + (additive ? "/BUS_Particle_Additive.mat" : "/BUS_Particle_Alpha.mat");
            var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (existing) return existing;
            bool urp = GraphicsSettings.currentRenderPipeline != null;
            Shader shader = null;
            foreach (var n in new[] { urp ? "Universal Render Pipeline/Particles/Unlit" : null, "Particles/Standard Unlit",
                                      additive ? "Legacy Shaders/Particles/Additive" : "Legacy Shaders/Particles/Alpha Blended", "Sprites/Default" })
            {
                if (n == null) continue;
                shader = Shader.Find(n);
                if (shader) break;
            }
            var m = new Material(shader) { name = System.IO.Path.GetFileNameWithoutExtension(path), enableInstancing = true };
            var tex = AssetDatabase.GetBuiltinExtraResource<Texture2D>("Default-Particle.psd");
            if (tex)
            {
                if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
                if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
            }
            // Transparent + blend mode (URP Particles/Unlit and Standard Unlit use these property names).
            if (m.HasProperty("_Surface")) { m.SetFloat("_Surface", 1); m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT"); }
            if (m.HasProperty("_Blend")) m.SetFloat("_Blend", additive ? 2 : 0);
            if (m.HasProperty("_Mode")) m.SetFloat("_Mode", additive ? 4 : 2);
            if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)(additive ? BlendMode.SrcAlpha : BlendMode.SrcAlpha));
            if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", (float)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0);
            m.renderQueue = (int)RenderQueue.Transparent;
            AssetDatabase.CreateAsset(m, path);
            return m;
        }
    }
}
