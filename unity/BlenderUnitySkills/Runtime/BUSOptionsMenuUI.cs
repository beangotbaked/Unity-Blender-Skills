// Blender/Unity Skills - binds uGUI controls to BUSSettings. Every field is optional.
// Dropdowns may be legacy UnityEngine.UI.Dropdown or TextMeshPro TMP_Dropdown (handled by reflection).
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace BlenderUnitySkills
{
    public class BUSOptionsMenuUI : MonoBehaviour
    {
        [Header("Volume (0-1 sliders)")]
        public Slider master;
        public Slider music;
        public Slider sfx;
        public Slider voice;

        [Header("Graphics")]
        [Tooltip("Dropdown or TMP_Dropdown; filled with QualitySettings.names")]
        public Selectable qualityDropdown;

        [Header("Comfort / Locomotion")]
        public Toggle smoothTurn;
        [Tooltip("Whole-number slider 1..6 => 15..90 degrees")]
        public Slider snapAngle;
        public Text snapAngleLabel;
        public Slider smoothTurnSpeed;
        public Toggle comfortVignette;

        [Header("Voice")]
        public Toggle micMuted;

        [Header("Buttons")]
        public Button resetButton;
        public Button closeButton;

        void Awake()
        {
            Hook(master, v => BUSSettings.Set(s => s.master = v));
            Hook(music, v => BUSSettings.Set(s => s.music = v));
            Hook(sfx, v => BUSSettings.Set(s => s.sfx = v));
            Hook(voice, v => BUSSettings.Set(s => s.voice = v));
            if (snapAngle)
            {
                snapAngle.minValue = 1; snapAngle.maxValue = 6; snapAngle.wholeNumbers = true;
                Hook(snapAngle, v => { BUSSettings.Set(s => s.snapTurnAngle = v * 15f); UpdateLabels(); });
            }
            if (smoothTurnSpeed) { smoothTurnSpeed.minValue = 30; smoothTurnSpeed.maxValue = 180; Hook(smoothTurnSpeed, v => BUSSettings.Set(s => s.smoothTurnSpeed = v)); }
            Hook(smoothTurn, v => { BUSSettings.Set(s => s.smoothTurn = v); UpdateInteractable(); });
            Hook(comfortVignette, v => BUSSettings.Set(s => s.comfortVignette = v));
            Hook(micMuted, v => BUSSettings.Set(s => s.micMuted = v));
            SetupQualityDropdown();
            if (resetButton) resetButton.onClick.AddListener(() => { BUSSettings.ResetToDefaults(); Refresh(); });
            if (closeButton) closeButton.onClick.AddListener(() => gameObject.SetActive(false));
        }

        void OnEnable() => Refresh();

        /// <summary>Pull current values into the controls without re-triggering listeners.</summary>
        public void Refresh()
        {
            var d = BUSSettings.Data;
            if (master) master.SetValueWithoutNotify(d.master);
            if (music) music.SetValueWithoutNotify(d.music);
            if (sfx) sfx.SetValueWithoutNotify(d.sfx);
            if (voice) voice.SetValueWithoutNotify(d.voice);
            if (snapAngle) snapAngle.SetValueWithoutNotify(Mathf.Clamp(Mathf.Round(d.snapTurnAngle / 15f), 1, 6));
            if (smoothTurnSpeed) smoothTurnSpeed.SetValueWithoutNotify(d.smoothTurnSpeed);
            if (smoothTurn) smoothTurn.SetIsOnWithoutNotify(d.smoothTurn);
            if (comfortVignette) comfortVignette.SetIsOnWithoutNotify(d.comfortVignette);
            if (micMuted) micMuted.SetIsOnWithoutNotify(d.micMuted);
            SetDropdownValue(d.quality >= 0 ? d.quality : QualitySettings.GetQualityLevel());
            UpdateLabels();
            UpdateInteractable();
        }

        void UpdateLabels()
        {
            if (snapAngleLabel) snapAngleLabel.text = "Snap angle: " + BUSSettings.Data.snapTurnAngle.ToString("0") + "°";
        }

        void UpdateInteractable()
        {
            bool smooth = BUSSettings.Data.smoothTurn;
            if (snapAngle) snapAngle.interactable = !smooth;
            if (smoothTurnSpeed) smoothTurnSpeed.interactable = smooth;
        }

        static void Hook(Slider s, UnityAction<float> a) { if (s) s.onValueChanged.AddListener(a); }
        static void Hook(Toggle t, UnityAction<bool> a) { if (t) t.onValueChanged.AddListener(a); }

        // ---- dropdown (legacy or TMP) ------------------------------------------------------
        void SetupQualityDropdown()
        {
            if (!qualityDropdown) return;
            var names = new List<string>(QualitySettings.names);
            if (qualityDropdown is Dropdown dd)
            {
                dd.ClearOptions();
                dd.AddOptions(names);
                dd.onValueChanged.AddListener(i => BUSSettings.Set(s => s.quality = i));
                return;
            }
            // TMP_Dropdown: ClearOptions(), AddOptions(List<string>), onValueChanged : UnityEvent<int>
            var t = qualityDropdown.GetType();
            t.GetMethod("ClearOptions", BindingFlags.Instance | BindingFlags.Public)?.Invoke(qualityDropdown, null);
            t.GetMethod("AddOptions", new[] { typeof(List<string>) })?.Invoke(qualityDropdown, new object[] { names });
            var evt = t.GetProperty("onValueChanged")?.GetValue(qualityDropdown) as UnityEvent<int>;
            evt?.AddListener(i => BUSSettings.Set(s => s.quality = i));
        }

        void SetDropdownValue(int i)
        {
            if (!qualityDropdown) return;
            if (qualityDropdown is Dropdown dd) { dd.SetValueWithoutNotify(i); return; }
            qualityDropdown.GetType().GetMethod("SetValueWithoutNotify", new[] { typeof(int) })?.Invoke(qualityDropdown, new object[] { i });
        }
    }
}
