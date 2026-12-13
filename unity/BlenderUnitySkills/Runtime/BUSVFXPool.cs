// Blender/Unity Skills - VR-safe pooled particle effects.
// Zero runtime Instantiate/Destroy after warm-up, per-effect instance caps and a global live
// particle budget: when the budget is full the oldest effect is recycled instead of spawning more,
// so a burst of hits can never spike the frame.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace BlenderUnitySkills
{
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-50)]
    public class BUSVFXPool : MonoBehaviour
    {
        [Serializable]
        public class Entry
        {
            public string key = "sparks";
            public BUSPooledEffect prefab;
            [Min(0)] public int prewarm = 4;
            [Min(1)] public int maxInstances = 8;
        }

        public static BUSVFXPool Instance { get; private set; }

        public List<Entry> effects = new List<Entry>();
        [Tooltip("Hard cap on live particles across every pooled effect.")]
        [Min(16)] public int globalParticleBudget = 1500;

        readonly Dictionary<string, Entry> _entries = new Dictionary<string, Entry>();
        readonly Dictionary<string, Stack<BUSPooledEffect>> _free = new Dictionary<string, Stack<BUSPooledEffect>>();
        readonly Dictionary<string, List<BUSPooledEffect>> _live = new Dictionary<string, List<BUSPooledEffect>>();
        readonly List<BUSPooledEffect> _allLive = new List<BUSPooledEffect>();
        readonly Dictionary<string, int> _created = new Dictionary<string, int>();

        void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            foreach (var e in effects)
            {
                if (e.prefab == null || string.IsNullOrEmpty(e.key)) continue;
                _entries[e.key] = e;
                _free[e.key] = new Stack<BUSPooledEffect>();
                _live[e.key] = new List<BUSPooledEffect>();
                _created[e.key] = 0;
                for (int i = 0; i < Mathf.Min(e.prewarm, e.maxInstances); i++) _free[e.key].Push(Create(e));
            }
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        BUSPooledEffect Create(Entry e)
        {
            var fx = Instantiate(e.prefab, transform);
            fx.name = e.prefab.name + "_" + _created[e.key]++;
            fx.Bind(this, e.key);
            fx.gameObject.SetActive(false);
            return fx;
        }

        /// <summary>Convenience static call: BUSVFXPool.Spawn("sparks", hit.point, Quaternion.LookRotation(hit.normal)).</summary>
        public static BUSPooledEffect Spawn(string key, Vector3 position, Quaternion rotation) =>
            Instance ? Instance.Play(key, position, rotation) : null;

        public BUSPooledEffect Play(string key, Vector3 position, Quaternion rotation, Transform parent = null)
        {
            if (!_entries.TryGetValue(key, out var e))
            {
                Debug.LogWarning("[BUSVFXPool] Unknown effect key '" + key + "'");
                return null;
            }
            BUSPooledEffect fx = null;
            if (_free[key].Count > 0) fx = _free[key].Pop();
            else if (_created[key] < e.maxInstances) fx = Create(e);
            else if (_live[key].Count > 0) fx = Steal(_live[key][0]);  // recycle the oldest of this type
            if (fx == null) return null;

            // Global budget: recycle oldest effects until the new one fits.
            int need = fx.MaxParticles;
            while (_allLive.Count > 0 && LiveParticles() + need > globalParticleBudget)
            {
                var oldest = Steal(_allLive[0]);
                if (oldest != null && oldest != fx) _free[oldest.Key].Push(oldest);
            }

            var t = fx.transform;
            t.SetParent(parent ? parent : transform, false);
            t.SetPositionAndRotation(position, rotation);
            _live[key].Add(fx);
            _allLive.Add(fx);
            fx.PlayNow();
            return fx;
        }

        BUSPooledEffect Steal(BUSPooledEffect fx)
        {
            if (fx == null) return null;
            _live[fx.Key].Remove(fx);
            _allLive.Remove(fx);
            fx.StopNow();
            return fx;
        }

        public int LiveParticles()
        {
            int n = 0;
            for (int i = 0; i < _allLive.Count; i++) n += _allLive[i].ParticleCount();
            return n;
        }

        internal void Return(BUSPooledEffect fx)
        {
            if (fx == null || !_live.ContainsKey(fx.Key)) return;
            if (!_live[fx.Key].Remove(fx)) return; // already returned or stolen
            _allLive.Remove(fx);
            fx.gameObject.SetActive(false);
            fx.transform.SetParent(transform, false);
            _free[fx.Key].Push(fx);
        }
    }
}
