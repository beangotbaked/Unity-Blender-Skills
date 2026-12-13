// Blender/Unity Skills - put on the ROOT ParticleSystem of a pooled effect prefab.
using UnityEngine;

namespace BlenderUnitySkills
{
    [RequireComponent(typeof(ParticleSystem))]
    [DisallowMultipleComponent]
    public class BUSPooledEffect : MonoBehaviour
    {
        ParticleSystem _root;
        ParticleSystem[] _systems;
        BUSVFXPool _owner;
        int _maxParticles = -1;

        public string Key { get; private set; }

        /// <summary>Sum of maxParticles over all child systems (the effect's worst case).</summary>
        public int MaxParticles
        {
            get
            {
                if (_maxParticles < 0)
                {
                    Cache();
                    _maxParticles = 0;
                    foreach (var ps in _systems) _maxParticles += ps.main.maxParticles;
                }
                return _maxParticles;
            }
        }

        void Cache()
        {
            if (_systems != null) return;
            _root = GetComponent<ParticleSystem>();
            _systems = GetComponentsInChildren<ParticleSystem>(true);
        }

        internal void Bind(BUSVFXPool owner, string key)
        {
            _owner = owner;
            Key = key;
            Cache();
            var main = _root.main;
            if (!main.loop) main.stopAction = ParticleSystemStopAction.Callback;
            main.playOnAwake = false;
        }

        public int ParticleCount()
        {
            Cache();
            int n = 0;
            foreach (var ps in _systems) n += ps.particleCount;
            return n;
        }

        internal void PlayNow()
        {
            Cache();
            gameObject.SetActive(true);
            _root.Clear(true);
            _root.Play(true);
        }

        internal void StopNow()
        {
            Cache();
            _root.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            gameObject.SetActive(false);
        }

        /// <summary>Stop a looping effect gracefully; it returns to the pool when its particles die.</summary>
        public void Release()
        {
            Cache();
            var main = _root.main;
            main.stopAction = ParticleSystemStopAction.Callback;
            _root.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        }

        void OnParticleSystemStopped()
        {
            if (_owner != null) _owner.Return(this);
            else gameObject.SetActive(false);
        }
    }
}
