---
description: Generate a persistent VR game-settings backend (PlayerPrefs/JSON) and a wired world-space options menu (Master/Music/SFX/Voice volume, quality presets, snap/smooth turn, mic mute)
argument-hint: "[--position x,y,z] [--no-ui] [--mixer MixerName]"
---

# /unity-options-menu

Arguments: `$ARGUMENTS`

Rules: follow `CLAUDE.md` in the Blender/Unity Skills bundle (compact JSON via the bridge, Unity-only check).

## 0. Preflight (needs **Unity MCP only**)
A trivial Unity MCP read must succeed; otherwise print the Unity setup message (CLAUDE.md §1) and stop.
Resolve `BUS_ROOT`, find the project root, install or update the bridge (this copies the runtime scripts
`BUSSettings`, `BUSSettingsApplier`, `BUSOptionsMenuUI`), and `ping` (note `xri: true/false`).

## 1. What gets built
**Backend (always):**
- `BUSSettings`: a static settings store. JSON lives in PlayerPrefs key `BUS_Settings`, is loaded before
  the first scene, and is applied immediately. API: `BUSSettings.Data`, `BUSSettings.Set(s => s.sfx = 0.5f)`,
  `ResetToDefaults()`, and the `Changed` event.
- Fields: `master, music, sfx, voice` (0–1), `quality` (QualitySettings index, -1 = keep), `smoothTurn`
  (false = snap, the comfortable default), `snapTurnAngle` (15–90°), `smoothTurnSpeed`, `micMuted`,
  `comfortVignette`.
- `BUSSettingsApplier` on `BUS_Settings`:
  - volumes → AudioMixer exposed params `MasterVolume`, `MusicVolume`, `SFXVolume`, `VoiceVolume`
    (linear → dB). With no mixer, master → `AudioListener.volume`.
  - turning → finds the XRI snap/continuous turn providers by type name (XRI 2.x and 3.x, no compile
    dependency), enables one, and sets `turnAmount` / `turnSpeed`.
  - mic → the `onMicMutedChanged(bool)` UnityEvent, to wire to the voice SDK.

**UI (unless `--no-ui`):** a world-space canvas `BUS_OptionsMenu` (0.6 × 0.82 m, default at (0, 1.4, 1.2)
or `--position`) with labelled sliders, a quality dropdown filled from QualitySettings, turn and mic
toggles, and Reset/Close buttons, all wired through `BUSOptionsMenuUI`. It uses XRI's
`TrackedDeviceGraphicRaycaster` and `XRUIInputModule` when present, and uGUI's otherwise.

## 2. Run (additive; refuses if a menu already exists unless the user says to add another)
```json
{"command":"options_scaffold","usePosition":true,"x":0,"y":1.4,"z":1.2}
```
For `--no-ui`, create only a `BUS_Settings` GameObject with `BUSSettingsApplier` via the Unity MCP.

## 3. Follow-ups (show only what applies, based on the result)
- `mixer: "... (expose these params: …)"` → tell the user how: in the Audio Mixer window, right-click the
  group's Volume ▸ "Expose to script", then rename it in Exposed Parameters. Without a mixer, offer to
  create one only if they want separate SFX/Voice/Music buses.
- `raycaster: GraphicRaycaster (no XRI found)` → the menu works with mouse/gaze; for controller rays
  install XR Interaction Toolkit and re-run.
- The mic: find the project's voice SDK (search for `Recorder`, `Vivox`, `Normcore`, `Dissonance` types)
  and propose the wiring for `onMicMutedChanged`, e.g. Photon Voice `recorder.TransmitEnabled = !muted`.
  Apply it only after the user confirms.
- Opening the menu: suggest binding the controller menu button to toggle `BUS_OptionsMenu` (show the
  3-line snippet and apply on request).

## 4. Report
```
✅ BUS_Settings (applier) • BUS_OptionsMenu at (0, 1.4, 1.2) • TrackedDeviceGraphicRaycaster • XRUIInputModule
Mixer: GameMixer (all params exposed) • Turn providers: auto-detected at runtime • Saved to PlayerPrefs "BUS_Settings"
Code: BUSSettings.Set(s => s.smoothTurn = true);  BUSSettings.Changed += OnSettingsChanged;
```
