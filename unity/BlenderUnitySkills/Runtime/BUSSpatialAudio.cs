// Blender/Unity Skills - 3D spatial sound with realistic rolloff and anti-repetition variation.
// Call Play() for hits/footsteps: random clip (never the same twice in a row), random pitch and volume,
// and a tiny re-trigger guard so physics jitter cannot machine-gun the same sound.
using UnityEngine;

namespace BlenderUnitySkills
{
    [RequireComponent(typeof(AudioSource))]
    [DisallowMultipleComponent]
    public class BUSSpatialAudio : MonoBehaviour
    {
        public enum Preset { Footstep, Impact, Voice, Ambience, UI, Custom }

        public Preset preset = Preset.Impact;
        public AudioClip[] clips;
        [Tooltip("Random pitch range (0.92-1.08 = roughly +/- 1.4 semitones).")]
        public Vector2 pitchRange = new Vector2(0.92f, 1.08f);
        public Vector2 volumeRange = new Vector2(0.85f, 1f);
        [Tooltip("Minimum seconds between two Play() calls.")]
        public float retriggerGuard = 0.04f;
        [Tooltip("Scale volume by impact strength in PlayImpact (relative velocity at which volume is 1).")]
        public float fullVolumeSpeed = 4f;

        AudioSource _src;
        int _last = -1;
        float _lastTime = -1f;

        public AudioSource Source => _src ? _src : (_src = GetComponent<AudioSource>());

        void Reset()
        {
            ApplyPreset(GetComponent<AudioSource>(), preset);
        }

        void Awake()
        {
            _src = GetComponent<AudioSource>();
        }

        /// <summary>Configure an AudioSource for VR-correct 3D playback. Safe to call in edit mode.</summary>
        public static void ApplyPreset(AudioSource s, Preset p)
        {
            if (s == null || p == Preset.Custom) return;
            s.playOnAwake = p == Preset.Ambience;
            s.loop = p == Preset.Ambience;
            s.spatialBlend = p == Preset.UI ? 0f : 1f;
            s.dopplerLevel = 0f;              // doppler warble is uncomfortable in VR head motion
            s.spread = p == Preset.Ambience ? 90f : 0f;
            s.reverbZoneMix = p == Preset.UI ? 0f : 1f;
            s.spatialize = p != Preset.UI;    // uses the project's spatializer plugin (e.g. Meta XR Audio) if one is set
            float min, max;
            switch (p)
            {
                case Preset.Footstep: min = 0.5f; max = 15f; s.priority = 160; break;
                case Preset.Impact: min = 1f; max = 30f; s.priority = 128; break;
                case Preset.Voice: min = 1f; max = 25f; s.priority = 64; break;
                case Preset.Ambience: min = 3f; max = 40f; s.priority = 200; break;
                default: min = 1f; max = 10f; s.priority = 32; break;
            }
            s.minDistance = min;
            s.maxDistance = max;
            if (p == Preset.UI) { s.rolloffMode = AudioRolloffMode.Logarithmic; return; }
            // Custom curve: inverse-distance law (like Logarithmic) but fading to silence at maxDistance,
            // so far-away sources really stop costing voices.
            s.rolloffMode = AudioRolloffMode.Custom;
            s.SetCustomCurve(AudioSourceCurveType.CustomRolloff, InverseDistanceCurve(min / max));
        }

        public static AnimationCurve InverseDistanceCurve(float minNorm)
        {
            minNorm = Mathf.Clamp(minNorm, 0.005f, 0.9f);
            var keys = new Keyframe[10];
            keys[0] = new Keyframe(0f, 1f);
            keys[1] = new Keyframe(minNorm, 1f);
            for (int i = 2; i < 10; i++)
            {
                float x = Mathf.Lerp(minNorm, 1f, Mathf.Pow((i - 1) / 8f, 1.6f));
                float inv = minNorm / x;                                    // 1/d law
                float fade = Mathf.Clamp01((1f - x) / 0.25f);               // last 25% fades to zero
                keys[i] = new Keyframe(x, inv * Mathf.SmoothStep(0f, 1f, fade));
            }
            var c = new AnimationCurve(keys);
            for (int i = 0; i < c.length; i++) c.SmoothTangents(i, 0f);
            return c;
        }

        public void Play() => Play(1f);

        public void Play(float volumeScale)
        {
            if (clips == null || clips.Length == 0 || Source == null) return;
            if (Time.time - _lastTime < retriggerGuard) return;
            _lastTime = Time.time;
            int i = Random.Range(0, clips.Length);
            if (clips.Length > 1 && i == _last) i = (i + 1 + Random.Range(0, clips.Length - 1)) % clips.Length;
            _last = i;
            Source.pitch = Random.Range(pitchRange.x, pitchRange.y);
            Source.PlayOneShot(clips[i], volumeScale * Random.Range(volumeRange.x, volumeRange.y));
        }

        /// <summary>Volume scaled by collision speed; ignores feather-light touches.</summary>
        public void PlayImpact(float relativeSpeed)
        {
            if (relativeSpeed < 0.15f) return;
            Play(Mathf.Clamp01(relativeSpeed / Mathf.Max(0.01f, fullVolumeSpeed)));
        }

        void OnCollisionEnter(Collision c)
        {
            if (preset == Preset.Impact) PlayImpact(c.relativeVelocity.magnitude);
        }
    }
}
