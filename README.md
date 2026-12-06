<p align="left">
  <img src="images/icon.png" alt="Helesthetic Studio Logo" width="96" height="96">
</p>

# Helesthetic Studio (`v2.0.0`)

[![License: GPL v3](https://img.shields.io/badge/License-GPLv3-blue.svg)](https://www.gnu.org/licenses/gpl-3.0)
[![Dalamud API 15](https://img.shields.io/badge/Dalamud-API%2015-brightgreen.svg)](#dalamud-custom-repository)
[![ReShade 6.0+](https://img.shields.io/badge/ReShade-6.0%2B%20Add--on%20Support-orange.svg)](#dalamud-custom-repository)

**Helesthetic Studio** is a **100% free, original, zero-dependency** all-in-one virtual photography studio for **Final Fantasy XIV** (GPose & Gameplay). Powered by **Engine v2.0**, it combines a unified Dalamud plugin (`/hstudio`), an auto-loaded native ReShade 6 add-on bridge (`v1.6.9`), and **6 core studio shaders** (plus 13 standalone shaders) — built to complement **Ktisis** & **Brio** with Native Pre-UI rendering, surface-aware PBR lighting, GPose Stacked Optical DoF, True Pre-Tonemap HDR color grading, 4K/8K hotsampling support, and a Live 90° Vertical Previewer with lossless Auto-Rotate & Auto-Crop.

Every module includes an independent **ON/OFF** toggle and **GPose-Only** guard with **0% GPU overhead** when inactive.

---

## Feature Summary

* **Engine v2.0 Native Bridge, Pre-UI & Guided Setup:** Automatically loads the bundled `HelestheticStudioBridge.addon64` (`v1.6.9`) straight from the plugin folder with **Native Pre-UI Rendering** (shaders render cleanly underneath FFXIV menus & HUD), **Surface-Aware PBR Lighting** (real skin, hair, fabric, and metal response), **True Pre-Tonemap HDR**, **4K/8K Hotsampling Scaling** with live resolution badge, **GShade safety** (never writes to managed `gshade-shaders`), and **1-Click Smart Fast Reload**.
* **Studio Lighting, Live-FOV SSGI & Volumetric GodRays (`/hlight`):**
  * Up to **20 world-space studio lights** — Softbox, Spotlight (with Gobos), Point, Sun, **Tube**, **Ring**, **3D Curved Spline** *(Arch / S-Curve / Halo Loop)*, **Plane Light**, and **IES Photometric** *(real `.ies` LM-63 import + 6 built-in profiles)* — with optional depth-occluded **Visible 3D Neon** and **8 Dynamic Soft Shadow Slots**.
  * 3D viewport badge selection (`1–20`), **3D Rotation Trackball (X/Y/Z)**, **ImGuizmo** (`Move / Rotate / Scale`), `Shift+Click` group select, `Alt+Drag` instant duplicate, 40-step Undo/Redo, Darkroom backdrop dimming, Skin SSS, and 6 Quick Rigs.
  * **Live-FOV & Motion-Aware SSGI/AO** (`Helesthetic_SSGI_Studio.fx`) with real-time FFXIV camera FOV sync, 3D camera-motion anti-ghosting, Auto Quality (GPose Ultra / Gameplay Fast), 4K/8K-consistent denoising, and Darkroom sky-bounce dimming.
  * **Volumetric GodRays** (`Helesthetic_GodRays.fx`): Dual-mode (Bridge + Standalone) with 4 source modes — **Directional Angle** *(Compass Dial for parallel shafts)*, **Screen Source** *(2D Pad + Viewport Drag)*, **3D World Gizmo**, and **Link Studio Light**.
* **Camera Science, Stacked Optical DoF & True HDR Color Grading (`/hcolor` / `/hgrade`):**
  * **GPose Stacked Optical DoF & Portrait Auto-Blur** (`Helesthetic_OpticsDOF.fx`): Cinema-grade multi-frame physical bokeh with **zero hair halos**, luminous HDR night bokeh, **Portrait Auto-Blur** with fine hair-edge protection, **Auto-Stack on 4K/8K Upscale**, and **True 3D Head-Bone Eye-AF** (`j_kao`) across all races, emotes, and Ktisis/Brio poses.
  * **33 Camera ISP Profiles & Starter Looks** across 7 iconic brands *(Hasselblad, Leica, Sony, Fujifilm, Canon, Nikon, Kodak 35mm)*.
  * **32-Bit HDR Color Studio** (`Helesthetic_ColorStudio.fx`): True HDR Highlight Recovery & Optical Halation, Live HDR Inspector, Bradford LMS White Balance, Exposure EV, Pivot Contrast, Tone Zones, Half-Res Bilateral Clarity, 2D Lift/Gamma/Gain Color Wheels, Skin-Safe Oklab Vibrance/Saturation, 6-Band Selective HSL, Monotone PCHIP Spline Curves, Filmic Tonemappers *(AgX / ACES / Neutral / Soft Print)*, A/B Compare, and 4-mode Split-Screen Wipe.
* **Unified Hub, Vertical Previewer & Lossless Auto-Crop (`/hstudio`):**
  * Glass / Soft Accent UI with quick vector toggles, **Full-Scene Presets** *(Lights + SSGI + GodRays + Lens DoF + Color in one JSON)*, built-in **User Guide & Patch Notes**, and **Live 90° Rotated Vertical Previewer** (`Helesthetic_VerticalPreview.fx`) with **Lossless Auto-Rotate & Pixel-Exact Auto-Crop** (`9:16`, `4:5`, `1:1`, etc., automatically saved to a non-destructive `Cropped\` folder and always hidden in screenshots).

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
4. Type **`/hstudio`** in-game, open **Settings (Gear icon) → Guided Shader Setup**, verify the destination (`GShade Custom Shaders\Shaders` or `reshade-shaders\Shaders` — never `gshade-shaders`), click **Install / Update Core Shaders**, and click **Reload ReShade**.
5. Verify your Depth Buffer is configured in the ReShade **Add-ons → Depth** tab.

> **Upgrading from v1.1.0 or earlier?** Close FFXIV and delete any old manual `HelestheticStudioBridge.addon64` from your FFXIV `game\` folder so the auto-updating embedded bridge loads cleanly.

> **Official Presets (v2.0.0+):** Starting with v2.0.0, Helesthetic Studio officially supports **2 Master Base Presets** (`Helesthetic_Studio_Master_GPose.ini` and `Helesthetic_Studio_Master_Gameplay.ini`), both bundled directly inside the plugin via **Settings → Guided Shader Setup**. Legacy standalone `.ini` presets are no longer supported — all 33 Camera ISP profiles and starter looks are now built directly into `/hstudio`.
>
> **Want the full standalone shader pack too?** Download `Helesthetic_Shaders_And_Presets.zip` from the [**Latest Release**](https://github.com/Helesthetic/Helesthetic-Suite/releases/latest) and copy `Shaders\` and `Presets\` into your ReShade folder.

---

## Native Shader Suite (19 Shaders — Zero External Textures)
Located in [`Shaders/`](Shaders/):
* **Core Bridge Shaders (6 Bundled in Plugin):** `Helesthetic_SSGI_Studio.fx`, `Helesthetic_StudioLight.fx`, `Helesthetic_GodRays.fx`, `Helesthetic_OpticsDOF.fx`, `Helesthetic_ColorStudio.fx`, `Helesthetic_VerticalPreview.fx`
* **Standalone Lighting & AO:** `Helesthetic_SSGI.fx`, `Helesthetic_GTAO.fx`
* **Anti-Aliasing:** `Helesthetic_AA.fx` *(Procedural Morphological + Subpixel + Depth-Aware FXAA + Optional Temporal Anti-Shimmer)*
* **Optics & Atmosphere:** `Helesthetic_CinematicDOF_Pro.fx`, `Helesthetic_HDRBloom.fx`, `Soft_Glow.fx`, `Helesthetic_AtmosphericFog.fx` *(plus dual-mode `Helesthetic_GodRays.fx`)*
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
 -> Helesthetic_VerticalPreview   (Optional Live 90° Upright Previewer — Hidden In Screenshots)
 -> FFRestoreUI
```

---

## Building From Source
* **Bridge (`Bridge/`):** Requires Visual Studio Build Tools (MSVC x64, C++17). Run `Bridge\build_bridge.bat` → outputs `Bridge\out\HelestheticStudioBridge.addon64` *(static CRT `/MT`, `/W4`, `/guard:cf`)*.
* **Dalamud Plugin (`HelestheticStudio/`):** Requires .NET 10 SDK. Place your local Dalamud assemblies into `HelestheticStudio\lib\` (see `lib\README.txt`) and run `build_plugin.bat`. The project automatically bundles `Bridge\out\HelestheticStudioBridge.addon64` and the 6 core `.fx` shaders from `Shaders\`.

---

## License & Credits
* Licensed under the **GNU General Public License v3.0 (GPL-3.0)** — see [`LICENSE`](LICENSE).
* ReShade Add-on API headers in `Bridge/third_party/reshade/include/` are licensed under BSD-3-Clause by Patrick Mours (`crosire`).
