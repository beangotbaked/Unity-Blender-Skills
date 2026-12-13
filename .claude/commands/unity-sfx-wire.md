---
description: Configure 3D spatial AudioSources with realistic rolloff and pitch randomization, and add AudioReverbZone presets (caves, large halls, outdoors)
argument-hint: "[Object] [footstep|impact|voice|ambience|ui] [--clips Assets/Audio/Hits] [--reverb cave|hall|large_hall|outdoors|corridor|room [Area]]"
---

# /unity-sfx-wire

Arguments: `$ARGUMENTS`

Rules: follow `CLAUDE.md` in the Blender/Unity Skills bundle (compact JSON via the bridge, Unity-only check).

## 0. Preflight (needs **Unity MCP only**)
A trivial Unity MCP read must succeed; otherwise print the Unity setup message (CLAUDE.md §1) and stop.
Resolve `BUS_ROOT`, find the project root, install or update the bridge, and `ping`.

## 1. Interpret the request
One request can do both parts:

**A. Spatial sources** (`sfx_wire`). Pick the target (object path/name, else the current selection) and a preset:

| Preset | Distances (min → max) | Variation | Notes |
|---|---|---|---|
| `footstep` | 0.5 → 15 m | pitch 0.90–1.10, volume 0.85–1, 0.12 s retrigger guard | priority 160 |
| `impact` (default) | 1 → 30 m | pitch 0.92–1.08, volume scaled by collision speed | auto-plays `OnCollisionEnter` |
| `voice` | 1 → 25 m | none | priority 64 |
| `ambience` | 3 → 40 m | loop, spread 90°, plays on awake | |
| `ui` | 2D | none | spatial blend 0 |

Every 3D preset uses a **custom rolloff curve**: inverse-distance falloff like real sound, fading to silence
at max distance (so distant sources really stop using voices). Doppler is off (head movement in VR makes it warble).
`spatialize` is on, so a spatializer plugin (Meta XR Audio, Steam Audio, …) is used if the project has one.
Clips: `--clips <folder or clip>` assigns all AudioClips in it. Never-the-same-twice random selection
avoids repetitive hits and footsteps.
Importer hygiene on those clips: 3D clips are forced to mono; clips < 2 s DecompressOnLoad, 2–10 s
CompressedInMemory, > 10 s Streaming (Vorbis q0.6). Mention this, because it reimports the clips.

**B. Reverb zones** (`reverb_zone`). `--reverb <preset> [Area]`:

| Say | Unity preset |
|---|---|
| cave | Cave |
| hall | Concerthall |
| large_hall, hangar, cathedral | Hangar |
| corridor, tunnel | StoneCorridor |
| room, indoor | Room |
| outdoors, field | Plain • forest → Forest • city → City • mountains → Mountains |
| underwater / sewer | Underwater / SewerPipe |

With an `Area` object, the zone is centered on its collider/renderer bounds: min distance = 70 % of the
radius (full effect inside), max = radius + 4 m (blends out past the walls). Without one, it's created
at the given position (or the origin) with 10 / 25 m.

## 2. Run (additive; ask only when replacing existing settings)
If the target already has an AudioSource with non-default distances or a mixer group, show what will
change and ask first. Otherwise run directly:
```json
{"command":"sfx_wire","target":"Player/Feet","preset":"footstep","path":"Assets/Audio/Footsteps"}
{"command":"reverb_zone","preset":"cave","target":"Level/CaveInterior"}
```
Mixer routing: an AudioMixer group named `SFX` / `Voice` / `Ambience` is assigned automatically if one exists.

## 3. Report
```
✅ Player/Feet → footstep • 0.5–15 m custom rolloff • pitch 0.90–1.10 • 6 clips (6 importers optimized) • Mixer/SFX
✅ ReverbZone_cave under Level/CaveInterior • Cave • 8.4 → 16.0 m
Play: GetComponent<BUSSpatialAudio>().Play();   // footsteps: call from the animation event / step timer
```
