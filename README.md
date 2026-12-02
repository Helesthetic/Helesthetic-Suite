<p align="left">
  <img src="images/icon.png" alt="Helesthetic Studio Logo" width="96" height="96">
</p>

# Helesthetic Studio (`v1.2.0`)

[![License: GPL v3](https://img.shields.io/badge/License-GPLv3-blue.svg)](https://www.gnu.org/licenses/gpl-3.0)
[![Dalamud API 15](https://img.shields.io/badge/Dalamud-API%2015-brightgreen.svg)](#dalamud-custom-repository)
[![ReShade 6.0+](https://img.shields.io/badge/ReShade-6.0%2B%20Add--on%20Support-orange.svg)](#dalamud-custom-repository)

**Helesthetic Studio** is a **100% free, original, zero-dependency** all-in-one virtual photography studio for **Final Fantasy XIV** (GPose & Gameplay). It combines a single unified Dalamud plugin (`/hstudio`), an auto-loaded ReShade add-on bridge, and **18 native ReShade shaders** — built to complement **Ktisis** & **Brio** with 3D studio lighting, global illumination, physically-based lens DoF, and 32-bit camera color grading.

Every module includes an independent **ON/OFF** toggle and **GPose-Only** guard with **0% GPU overhead** when inactive.

---

## Feature Summary

* **Zero-Step ReShade Bridge & Guided Shader Setup:** Automatically loads the bundled `HelestheticStudioBridge.addon64` straight from the plugin folder (no manual copying to `game\`, no game restarts on updates, full multi-client PID isolation). Includes an opt-in **Guided Shader Setup** in Settings that detects your `ReShade.ini` shader folder, tracks SHA-256 hashes, and never overwrites user-modified shaders unless forced.
* **Studio Lighting & Live-FOV SSGI (`/hlight`):**
  * Up to **20 world-space studio lights** — Softbox, Spotlight (with Gobos), Point, Sun, **Tube**, **Ring**, **3D Curved Spline** *(Arch / S-Curve / Halo Loop)*, **Plane Light**, and **IES Photometric** *(real `.ies` LM-63 import + 6 built-in profiles)* — with optional depth-occluded **Visible 3D Neon** and **8 Dynamic Soft Shadow Slots**.
  * 3D viewport badge selection (`1–20`), **3D Rotation Trackball (X/Y/Z)**, **ImGuizmo** (`Move / Rotate / Scale`), `Shift+Click` group select, `Alt+Drag` instant duplicate, 40-step Undo/Redo, Darkroom backdrop dimming, Skin SSS, and 6 Quick Rigs.
  * **Live-FOV & Motion-Aware SSGI/AO** (`Helesthetic_SSGI_Studio.fx`) with real-time FFXIV camera FOV sync, 3D camera-motion anti-ghosting, Auto Quality (GPose Ultra / Gameplay Fast), and Darkroom sky-bounce dimming.
* **Camera Science, Lens DoF & 32-Bit Color Grading (`/hcolor` / `/hgrade`):**
  * **33 Camera ISP Profiles & Starter Looks** across 7 iconic brands *(Hasselblad, Leica, Sony, Fujifilm, Canon, Nikon, Kodak 35mm)*.
  * **Physically-Based Lens DoF + True 3D Head-Bone Eye-AF** (`Helesthetic_OpticsDOF.fx`) reading the character's live Havok face bone (`j_kao`) across all races, emotes, and Ktisis/Brio poses — with Live GPose FOV sync, Medium Format / Full Frame / APS-C presets, polygonal bokeh blades, Anamorphic squeeze, Cat-Eye, and LoCA.
  * **32-Bit Color Studio** (`Helesthetic_ColorStudio.fx`): Bradford LMS White Balance, Exposure EV, Pivot Contrast, Tone Zones, Half-Res Bilateral Clarity, 2D Lift/Gamma/Gain Color Wheels, Skin-Safe Oklab Vibrance/Saturation, 6-Band Selective HSL, Monotone PCHIP Spline Curves, Filmic Tonemappers *(AgX / ACES / Neutral / Soft Print)*, Soft Light Pop, A/B Compare, and 4-mode Split-Screen Wipe.
* **Unified Hub, Full-Scene Presets & Settings (`/hstudio`):**
  * Save/load **Lights + SSGI + Lens DoF + Color** together in a single JSON preset, browse built-in **User Guide & Patch Notes**, and configure GPose auto-open/close, auto-load presets, window opacity, 3D gizmo scale, and live 4-channel telemetry in **Settings**.

---

## Dalamud Custom Repository

### Requirements
* **ReShade 6.0+** installed with **Full Add-on Support** enabled *(GShade without ReShade 6 add-on API is not supported)*.
* **FFXIV / Dalamud** (API 15).

### 1-Click Installation
1. In FFXIV, open **Dalamud Settings (`/xlsettings`) → Experimental → Custom Plugin Repositories**.
2. Add this repository URL and click **Save**:
   ```text
   https://raw.githubusercontent.com/Helesthetic/Helesthetic-Suite/main/pluginmaster.json
   ```
3. Open **Plugin Installer (`/xlplugins`)**, search for **Helesthetic Studio**, and click **Install**.
4. Type **`/hstudio`** in-game, open **Settings (Gear icon) → Guided Shader Setup**, and click **Install / Update Core Shaders** (then click **Reload** in ReShade).
5. Verify your Depth Buffer is configured in the ReShade **Add-ons → Depth** tab.

> **Upgrading from v1.1.0 or earlier?** Close FFXIV and delete any old manual `HelestheticStudioBridge.addon64` from your FFXIV `game\` folder so the auto-updating embedded v1.2.0 bridge loads cleanly.

> **Want all 18 standalone shaders & presets?** Download `Helesthetic_Shaders_And_Presets.zip` from the [**Latest Release**](https://github.com/Helesthetic/Helesthetic-Suite/releases/latest) and copy `Shaders\` and `Presets\` into your ReShade folder.

---

## Native Shader Suite (18 Shaders — Zero External Textures)
Located in [`Shaders/`](Shaders/):
* **Core Bridge Shaders (Bundled in Plugin):** `Helesthetic_SSGI_Studio.fx`, `Helesthetic_StudioLight.fx`, `Helesthetic_OpticsDOF.fx`, `Helesthetic_ColorStudio.fx`
* **Standalone Lighting & AO:** `Helesthetic_SSGI.fx`, `Helesthetic_GTAO.fx`
* **Anti-Aliasing:** `Helesthetic_AA.fx` *(Procedural Morphological + Subpixel + Depth-Aware FXAA + Optional Temporal Anti-Shimmer)*
* **Optics & Atmosphere:** `Helesthetic_CinematicDOF_Pro.fx`, `Helesthetic_HDRBloom.fx`, `Soft_Glow.fx`, `Helesthetic_AtmosphericFog.fx`, `Helesthetic_GodRays.fx`
* **Finishing:** `Helesthetic_FinishingSuite.fx` *(CAS Sharpen + 7-Tap Spectral CA + Soft Light + Silver-Halide Film Grain)*
* **Standalone Color Shaders:** `Helesthetic_ColorGrade.fx`, `Helesthetic_Curve_Ultimate.fx`, `HasselbladLook.fx`, `Leica_Color_Profile.fx`, `SonyAlpha.fx`

---

## Recommended ReShade Pipeline Order

```text
FFKeepUI
 -> Helesthetic_SSGI_Studio       (Live-FOV SSGI & AO)
 -> Helesthetic_StudioLight       (20 World-Space Lights, Neon & IES)
 -> Helesthetic_AtmosphericFog / Helesthetic_GodRays
 -> Helesthetic_OpticsDOF         (Lens Optics & 3D Head-Bone Eye-AF)
 -> Soft_Glow / Helesthetic_HDRBloom
 -> Helesthetic_ColorStudio       (33 Camera ISP & 32-Bit Grading)
 -> Helesthetic_AA
 -> Helesthetic_FinishingSuite    (CAS Sharpen / CA / Film Grain)
 -> FFRestoreUI
```

---

## Building From Source
* **Bridge (`Bridge/`):** Requires Visual Studio Build Tools (MSVC x64, C++17). Run `Bridge\build_bridge.bat` → outputs `Bridge\out\HelestheticStudioBridge.addon64` *(static CRT `/MT`, `/W4`, `/guard:cf`)*.
* **Dalamud Plugin (`HelestheticStudio/`):** Requires .NET 10 SDK. Place your local Dalamud assemblies into `HelestheticStudio\lib\` (see `lib\README.txt`) and run `build_plugin.bat`. The project automatically bundles `Bridge\out\HelestheticStudioBridge.addon64` and the 4 core `.fx` shaders from `Shaders\`.

---

## License & Credits
* Licensed under the **GNU General Public License v3.0 (GPL-3.0)** — see [`LICENSE`](LICENSE).
* ReShade Add-on API headers in `Bridge/third_party/reshade/include/` are licensed under BSD-3-Clause by Patrick Mours (`crosire`).
