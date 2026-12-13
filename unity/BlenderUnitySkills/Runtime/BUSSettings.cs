// Blender/Unity Skills - persistent game settings (JSON stored in PlayerPrefs).
// Static, scene-independent backend: BUSSettings.Set(s => s.sfx = 0.5f) applies, saves and raises Changed.
using System;
using UnityEngine;
using UnityEngine.Audio;

namespace BlenderUnitySkills
{
    [Serializable]
    public class BUSSettingsData
    {
        public int version = 1;
        [Range(0, 1)] public float master = 1f;
        [Range(0, 1)] public float music = 0.8f;
        [Range(0, 1)] public float sfx = 1f;
        [Range(0, 1)] public float voice = 1f;
        public int quality = -1;              // -1 = keep project default
        public bool smoothTurn = false;       // false = snap turn (more comfortable default)
        public float snapTurnAngle = 45f;
        public float smoothTurnSpeed = 90f;   // deg/s
        public bool micMuted = false;
        public bool comfortVignette = true;

        public BUSSettingsData Clone() => (BUSSettingsData)MemberwiseClone();
    }

    public static class BUSSettings
    {
        public const string PrefsKey = "BUS_Settings";

        static BUSSettingsData _data;
        public static BUSSettingsData Data { get { if (_data == null) Load(); return _data; } }

        /// <summary>Raised after any change is applied (and saved).</summary>
        public static event Action<BUSSettingsData> Changed;

        // Mixer routing (assigned by BUSSettingsApplier). Exposed parameter names must exist on the mixer.
        public static AudioMixer Mixer;
        public static string MasterParam = "MasterVolume", MusicParam = "MusicVolume", SfxParam = "SFXVolume", VoiceParam = "VoiceVolume";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Boot()
        {
            Load();
            Apply();
        }

        public static void Load()
        {
            _data = new BUSSettingsData();
            string json = PlayerPrefs.GetString(PrefsKey, "");
            if (!string.IsNullOrEmpty(json))
            {
                try { JsonUtility.FromJsonOverwrite(json, _data); }
                catch (Exception e) { Debug.LogWarning("[BUSSettings] Corrupt settings, using defaults: " + e.Message); }
            }
        }

        public static void Save()
        {
            PlayerPrefs.SetString(PrefsKey, JsonUtility.ToJson(Data));
            PlayerPrefs.Save();
        }

        /// <summary>Mutate, apply, save (optional) and notify.</summary>
        public static void Set(Action<BUSSettingsData> change, bool save = true)
        {
            change(Data);
            Apply();
            if (save) Save();
            Changed?.Invoke(Data);
        }

        public static void ResetToDefaults()
        {
            _data = new BUSSettingsData();
            Apply();
            Save();
            Changed?.Invoke(_data);
        }

        public static void Apply()
        {
            var d = Data;
            if (d.quality >= 0 && d.quality < QualitySettings.names.Length && QualitySettings.GetQualityLevel() != d.quality)
                QualitySettings.SetQualityLevel(d.quality, true);
            if (Mixer != null)
            {
                SetDb(MasterParam, d.master);
                SetDb(MusicParam, d.music);
                SetDb(SfxParam, d.sfx);
                SetDb(VoiceParam, d.voice);
            }
            else
            {
                AudioListener.volume = d.master; // no mixer: master volume only
            }
        }

        static void SetDb(string param, float linear)
        {
            if (string.IsNullOrEmpty(param)) return;
            Mixer.SetFloat(param, LinearToDb(linear));
        }

        public static float LinearToDb(float linear) => linear <= 0.0001f ? -80f : Mathf.Log10(linear) * 20f;
    }
}
