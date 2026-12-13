// Blender/Unity Skills - scaffolds a world-space VR options menu wired to BUSSettings.
// Uses XRI's TrackedDeviceGraphicRaycaster / XRUIInputModule when present (reflection), uGUI otherwise.
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace BlenderUnitySkills.Editor
{
    public static class BUSOptionsScaffold
    {
        static readonly Vector2 PanelSize = new Vector2(600, 820);

        public static Dictionary<string, object> Create(BUSRequest r)
        {
            if (BUSUtil.FindAll<BUSOptionsMenuUI>(true).Length > 0 && !r.overwrite)
                return BUSBridge.Error("An options menu already exists in the scene (set overwrite=true to add another)");
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("BUS Options Menu");

            // Settings applier (mixer, turn providers, mic event)
            var applier = BUSUtil.FindAll<BUSSettingsApplier>(true).FirstOrDefault();
            string mixerInfo = "none found: master volume drives AudioListener.volume";
            if (applier == null)
            {
                var sgo = new GameObject("BUS_Settings");
                Undo.RegisterCreatedObjectUndo(sgo, "BUS");
                applier = sgo.AddComponent<BUSSettingsApplier>();
            }
            var mixer = AssetDatabase.FindAssets("t:AudioMixer", new[] { "Assets" })
                .Select(g => AssetDatabase.LoadAssetAtPath<AudioMixer>(AssetDatabase.GUIDToAssetPath(g))).FirstOrDefault(m => m);
            var missingParams = new List<string>();
            if (mixer)
            {
                applier.mixer = mixer;
                foreach (var p in new[] { applier.masterParam, applier.musicParam, applier.sfxParam, applier.voiceParam })
                    if (!mixer.GetFloat(p, out _)) missingParams.Add(p);
                mixerInfo = mixer.name + (missingParams.Count > 0 ? " (expose these params: " + string.Join(", ", missingParams) + ")" : " (all params exposed)");
            }

            // Canvas
            var res = new DefaultControls.Resources
            {
                standard = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd"),
                background = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Background.psd"),
                knob = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Knob.psd"),
                checkmark = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Checkmark.psd"),
                dropdown = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/DropdownArrow.psd"),
                mask = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UIMask.psd"),
            };
            var canvasGo = new GameObject("BUS_OptionsMenu", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            Undo.RegisterCreatedObjectUndo(canvasGo, "BUS");
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            var rt = (RectTransform)canvasGo.transform;
            rt.sizeDelta = PanelSize;
            rt.localScale = Vector3.one * 0.001f;                    // 1 px = 1 mm -> 0.6 x 0.82 m panel
            rt.position = r.usePosition ? new Vector3(r.x, r.y, r.z) : new Vector3(0f, 1.4f, 1.2f);
            canvasGo.GetComponent<CanvasScaler>().dynamicPixelsPerUnit = 3f;
            string raycaster = AddByName(canvasGo, "UnityEngine.XR.Interaction.Toolkit.UI.TrackedDeviceGraphicRaycaster") ? "TrackedDeviceGraphicRaycaster" : null;
            if (raycaster == null) { canvasGo.AddComponent<GraphicRaycaster>(); raycaster = "GraphicRaycaster (no XRI found)"; }
            string inputModule = EnsureEventSystem();

            var panel = DefaultControls.CreatePanel(res);
            panel.name = "Panel";
            panel.transform.SetParent(canvasGo.transform, false);
            var prt = (RectTransform)panel.transform;
            prt.anchorMin = Vector2.zero; prt.anchorMax = Vector2.one; prt.offsetMin = prt.offsetMax = Vector2.zero;
            panel.GetComponent<Image>().color = new Color(0.08f, 0.09f, 0.11f, 0.92f);
            var layout = panel.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(32, 32, 28, 28);
            layout.spacing = 12;
            layout.childControlHeight = true; layout.childControlWidth = true;
            layout.childForceExpandHeight = false; layout.childForceExpandWidth = true;

            var ui = canvasGo.AddComponent<BUSOptionsMenuUI>();
            Label(panel, res, "Options", 40, FontStyle.Bold);
            Label(panel, res, "Audio", 26, FontStyle.Bold);
            ui.master = SliderRow(panel, res, "Master");
            ui.music = SliderRow(panel, res, "Music");
            ui.sfx = SliderRow(panel, res, "Effects");
            ui.voice = SliderRow(panel, res, "Voice");
            Label(panel, res, "Graphics", 26, FontStyle.Bold);
            var dd = DefaultControls.CreateDropdown(res);
            dd.name = "Quality";
            dd.transform.SetParent(panel.transform, false);
            Row(dd, 56);
            ui.qualityDropdown = dd.GetComponent<Dropdown>();
            Label(panel, res, "Comfort", 26, FontStyle.Bold);
            ui.smoothTurn = ToggleRow(panel, res, "Smooth turning (off = snap)");
            ui.snapAngleLabel = Label(panel, res, "Snap angle: 45°", 22, FontStyle.Normal);
            ui.snapAngle = SliderRow(panel, res, null);
            ui.comfortVignette = ToggleRow(panel, res, "Comfort vignette");
            Label(panel, res, "Voice chat", 26, FontStyle.Bold);
            ui.micMuted = ToggleRow(panel, res, "Mute microphone");
            var buttons = new GameObject("Buttons", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            buttons.transform.SetParent(panel.transform, false);
            Row(buttons, 60);
            var hl = buttons.GetComponent<HorizontalLayoutGroup>();
            hl.spacing = 16; hl.childForceExpandWidth = true; hl.childControlWidth = true; hl.childControlHeight = true;
            ui.resetButton = Button(buttons, res, "Reset");
            ui.closeButton = Button(buttons, res, "Close");

            EditorUtility.SetDirty(ui);
            EditorSceneManager.MarkSceneDirty(canvasGo.scene);
            Selection.activeGameObject = canvasGo;
            return new Dictionary<string, object>
            {
                {"status", "OK"}, {"menu", BUSUtil.PathOf(canvasGo.transform)}, {"settings", BUSUtil.PathOf(applier.transform)},
                {"raycaster", raycaster}, {"input_module", inputModule}, {"mixer", mixerInfo},
                {"turn_providers", "auto-detected at runtime (XRI snap/continuous); assign on BUS_Settings to override"},
                {"mic", "wire BUS_Settings.onMicMutedChanged to your voice SDK"},
                {"persistence", "PlayerPrefs key '" + BUSSettings.PrefsKey + "' (JSON)"},
            };
        }

        static bool AddByName(GameObject go, string typeName)
        {
            var t = BUSUtil.FindType(typeName);
            if (t == null || !typeof(Component).IsAssignableFrom(t)) return false;
            go.AddComponent(t);
            return true;
        }

        static string EnsureEventSystem()
        {
            var es = BUSUtil.FindAll<EventSystem>(true).FirstOrDefault();
            if (es) return "existing " + es.name + " (check it uses XRUIInputModule for XR rays)";
            var go = new GameObject("EventSystem", typeof(EventSystem));
            Undo.RegisterCreatedObjectUndo(go, "BUS");
            foreach (var n in new[] { "UnityEngine.XR.Interaction.Toolkit.UI.XRUIInputModule",
                                      "UnityEngine.InputSystem.UI.InputSystemUIInputModule" })
                if (AddByName(go, n)) return n.Substring(n.LastIndexOf('.') + 1);
            go.AddComponent<StandaloneInputModule>();
            return "StandaloneInputModule";
        }

        static void Row(GameObject go, float height)
        {
            var le = go.GetComponent<LayoutElement>();
            if (!le) le = go.AddComponent<LayoutElement>();
            le.minHeight = height;
            le.preferredHeight = height;
        }

        static Text Label(GameObject parent, DefaultControls.Resources res, string text, int size, FontStyle style)
        {
            var go = DefaultControls.CreateText(res);
            go.name = "Label_" + text.Split(':')[0];
            go.transform.SetParent(parent.transform, false);
            var t = go.GetComponent<Text>();
            t.text = text; t.fontSize = size; t.fontStyle = style; t.color = Color.white;
            Row(go, size + 12);
            return t;
        }

        static Slider SliderRow(GameObject parent, DefaultControls.Resources res, string label)
        {
            if (label != null) Label(parent, res, label, 22, FontStyle.Normal);
            var go = DefaultControls.CreateSlider(res);
            go.name = "Slider_" + (label ?? "Value");
            go.transform.SetParent(parent.transform, false);
            Row(go, 36);
            return go.GetComponent<Slider>();
        }

        static Toggle ToggleRow(GameObject parent, DefaultControls.Resources res, string label)
        {
            var go = DefaultControls.CreateToggle(res);
            go.name = "Toggle_" + label;
            go.transform.SetParent(parent.transform, false);
            var t = go.GetComponentInChildren<Text>();
            if (t) { t.text = label; t.fontSize = 22; t.color = Color.white; }
            Row(go, 40);
            return go.GetComponent<Toggle>();
        }

        static Button Button(GameObject parent, DefaultControls.Resources res, string label)
        {
            var go = DefaultControls.CreateButton(res);
            go.name = "Button_" + label;
            go.transform.SetParent(parent.transform, false);
            var t = go.GetComponentInChildren<Text>();
            if (t) { t.text = label; t.fontSize = 24; }
            return go.GetComponent<Button>();
        }
    }
}
