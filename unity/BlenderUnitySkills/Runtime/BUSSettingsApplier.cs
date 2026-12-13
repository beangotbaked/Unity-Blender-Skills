// Blender/Unity Skills - pushes BUSSettings into the scene: audio mixer, XR turn providers, mic mute.
// XR Interaction Toolkit is optional and accessed by reflection, so this compiles without it.
using System;
using System.Reflection;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.Events;

namespace BlenderUnitySkills
{
    [Serializable] public class BUSBoolEvent : UnityEvent<bool> { }

    public class BUSSettingsApplier : MonoBehaviour
    {
        [Header("Audio (optional - without a mixer only master volume is applied)")]
        public AudioMixer mixer;
        public string masterParam = "MasterVolume";
        public string musicParam = "MusicVolume";
        public string sfxParam = "SFXVolume";
        public string voiceParam = "VoiceVolume";

        [Header("Turning (leave empty to auto-find XRI snap/continuous turn providers)")]
        public Behaviour snapTurnProvider;
        public Behaviour smoothTurnProvider;

        [Header("Voice chat")]
        [Tooltip("Wire to your voice SDK, e.g. Photon Recorder.TransmitEnabled (invert), Vivox mute, Normcore mute.")]
        public BUSBoolEvent onMicMutedChanged = new BUSBoolEvent();

        static readonly string[] SnapTypes = { "ActionBasedSnapTurnProvider", "SnapTurnProvider", "DeviceBasedSnapTurnProvider" };
        static readonly string[] SmoothTypes = { "ActionBasedContinuousTurnProvider", "ContinuousTurnProvider", "DeviceBasedContinuousTurnProvider" };

        void OnEnable()
        {
            BUSSettings.Changed += OnChanged;
        }

        void OnDisable()
        {
            BUSSettings.Changed -= OnChanged;
        }

        void Start()
        {
            // Mixer values set in Awake can be overwritten by the default snapshot, so apply in Start.
            if (mixer)
            {
                BUSSettings.Mixer = mixer;
                BUSSettings.MasterParam = masterParam;
                BUSSettings.MusicParam = musicParam;
                BUSSettings.SfxParam = sfxParam;
                BUSSettings.VoiceParam = voiceParam;
            }
            if (!snapTurnProvider) snapTurnProvider = FindByTypeName(SnapTypes);
            if (!smoothTurnProvider) smoothTurnProvider = FindByTypeName(SmoothTypes);
            BUSSettings.Apply();
            OnChanged(BUSSettings.Data);
        }

        void OnChanged(BUSSettingsData d)
        {
            if (snapTurnProvider) snapTurnProvider.enabled = !d.smoothTurn;
            if (smoothTurnProvider) smoothTurnProvider.enabled = d.smoothTurn;
            SetMember(snapTurnProvider, "turnAmount", d.snapTurnAngle);
            SetMember(smoothTurnProvider, "turnSpeed", d.smoothTurnSpeed);
            onMicMutedChanged.Invoke(d.micMuted);
        }

        static Behaviour FindByTypeName(string[] names)
        {
#if UNITY_2023_1_OR_NEWER
            var all = FindObjectsByType<Behaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None);
#else
            var all = FindObjectsOfType<Behaviour>(true);
#endif
            foreach (var b in all)
                if (b != null && Array.IndexOf(names, b.GetType().Name) >= 0) return b;
            return null;
        }

        static void SetMember(Component c, string name, float value)
        {
            if (!c) return;
            const BindingFlags F = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var t = c.GetType();
            var p = t.GetProperty(name, F);
            if (p != null && p.CanWrite && p.PropertyType == typeof(float)) { p.SetValue(c, value); return; }
            var f = t.GetField(name, F) ?? t.GetField("m_" + char.ToUpperInvariant(name[0]) + name.Substring(1), F);
            if (f != null && f.FieldType == typeof(float)) f.SetValue(c, value);
        }
    }
}
