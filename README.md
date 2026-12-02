<p align="left">
  <img src="images/icon.png" alt="Helesthetic Studio Logo" width="96" height="96">
</p>

# Helesthetic Studio — FFXIV All-in-One Virtual Photography Ecosystem (`v1.1.0`)

[![License: GPL v3](https://img.shields.io/badge/License-GPLv3-blue.svg)](https://www.gnu.org/licenses/gpl-3.0)
[![Dalamud API 15](https://img.shields.io/badge/Dalamud-API%2015-brightgreen.svg)](#installation)
[![ReShade / GShade](https://img.shields.io/badge/ReShade%20%2F%20GShade-100%25%20Native-orange.svg)](#native-shader-suite-18-shaders)

**Helesthetic Studio** is a **100% free, original, zero-dependency** all-in-one lighting, global illumination, camera science, physically-based lens DoF, and 32-bit color grading suite built for **Final Fantasy XIV** (GPose & Gameplay).

It pairs a **Single Unified Dalamud Plugin (`/hstudio`)** with a **Quad-Channel ReShade Add-on Bridge (`v1.1.0`)** and **18 native ReShade shaders** (zero external textures, zero paid shader dependencies).

---

## Architecture Overview

```mermaid
flowchart LR
    CORE["Helesthetic Studio v1.1 (/hstudio)"] -->|"Native FFXIV Engine Lights"| GAME["Scene.Light / Render.Light (16 Game Lights)"]
    CORE -->|"1x/frame Shared 3D Camera & Head Bone Tracker"| BR["HelestheticStudioBridge.addon64 (v1.1.0 Quad-Channel + IES)"]
    BR -->|"Ch 4: SsgiIPC_v1"| S4["Helesthetic_SSGI_Studio.fx"]
    BR -->|"Ch 1: StudioIPC_v5 + IesIPC_v1"| S1["Helesthetic_StudioLight.fx"]
    BR -->|"Ch 3: OpticsIPC_v1"| S3["Helesthetic_OpticsDOF.fx"]
    BR -->|"Ch 2: ColorIPC_v1"| S2["Helesthetic_ColorStudio.fx"]
    S4 --> S1 --> S3 --> S2 --> AA["Helesthetic_AA.fx"] --> FIN["Helesthetic_FinishingSuite.fx"]
```

Every module has an independent **ON/OFF** toggle and **GPose-Only** guard with **0% GPU passthrough** when inactive.

---

## Studio Hub, Two Unified Workspaces & Settings

Open `/hstudio` (or `/helesthetic`) from Gameplay or GPose to launch the **Studio Hub** with visual hero cards, quick module toggles, **Full-Scene Presets** *(Lights + Game Lights + SSGI + Lens DoF + Color in 1 JSON)*, built-in **User Guide & Patch Notes**, a dedicated **Settings Tab** *(GPose auto-open/close, auto-load presets, opacity, gizmo scale, live 4-channel telemetry)*, and a persistent 1-click **Workspace Switcher** (`Hub` | `Lighting & GI` | `Camera & Color` | `Settings`) — all engines run live simultaneously while you switch!
* Direct shortcuts: `/hlight` (opens **Lighting & GI**) and `/hcolor` / `/hgrade` (opens **Camera & Color**).

### Workspace 1 — Unified Hybrid Lighting & GI Engine
* **20 World-Space Studio Lights (`Helesthetic_StudioLight.fx` v1.5.0):** Softbox, Spotlight (with Gobo patterns), Point, Sun, **Tube (3D LED Bar)**, **Ring (3D Halo)**, **3D Curved Spline (Arch / S-Curve / Closed Halo Loop)**, **Plane Light (W×H Oriented Rect Softbox)**, and **IES Photometric Light (real `.ies` LM-63 import + 6 built-in profiles)** — with optional depth-occluded **Visible 3D Neon** and **8 Dynamic Contact-Hardening Shadow Slots** (zero extra VRAM, 0% extra GPU cost for unused lights).
* **16 Native FFXIV Game Engine Lights (Zero Brio/Ktisis Dependency):** Spawn true native FFXIV **Game Point**, **Game Spot**, **Game Flat**, and **Game Sun** lights directly in the same Light Lister with real engine character/object shadow maps and PBR material specular — controlled with the exact same 3D ImGuizmo, 3D Trackball, Group Multi-Select, and Presets!
* **Pro 3D Viewport & Trackball Workflow:** Direct on-screen badge clicking (`1–20` Studio + `G1–G16` Game), **Axis-Selectable 3D Rotation Trackball (X/Y/Z rings)**, **Whole-Object vs Edit Points** gizmo modes (`Move / Rotate / Scale`), **`Shift+Click`** group multi-select, **`Alt+Drag` & `Alt+Click`** instant duplicate, **`Delete`** key removal, 40-step Undo/Redo, and 6 Quick Rigs (`3-Point`, `Rembrandt`, `Clamshell`, `Gobo Spot`, `Dual Neon Tubes`, `Beauty Ring + Spline Halo`).
* **Next-Gen Screen-Space Shadow & Skin Engine:** Median5 Depth+Shadow Seal for clean dithered hair, 4-Step Micro-Contact Shadow Pass, 3-Step Binary Search refinement, Progressive multi-frame convergence, Close-Up Adaptive Curved-Surface A-Trous Normal Smoothing, Darkroom backdrop falloff, and Skin Subsurface Scattering (SSS).
* **Live-FOV & Motion-Aware SSGI/AO (`Helesthetic_SSGI_Studio.fx`):** Real-time FFXIV camera FOV 3D projection sync, true 3D camera-motion anti-ghosting, Auto Quality (GPose Ultra / Gameplay Fast), and Darkroom Sky-Bounce auto-attenuation.

### Workspace 2 — Camera, Lens & Color Engine
* **33 Curated Camera ISP Profiles & 33 Signature-Lens Starter Looks** across **7 iconic brands:** Hasselblad (3), Leica (7), Sony (6), Fujifilm (6), Canon (3), Nikon (4), and Kodak / 35mm Film (4).
* **Physically-Based Lens Optics & True 3D Head-Bone Eye-AF (`Helesthetic_OpticsDOF.fx`):** Reads the character's live posed 3D face bone (`j_kao`) straight from FFXIV's Havok skeleton — locks cleanly onto eyes across every race, emote, sitting/lying pose, and Ktisis/Brio custom pose! Includes Live GPose Zoom/FOV Sync, Sensor Format presets (Medium Format 53.7mm / Full Frame 36.0mm / APS-C 23.5mm), polygonal/rounded bokeh blades, Anamorphic squeeze, Cat-Eye vignetting, and LoCA.
* **Pro 32-Bit Grading (`Helesthetic_ColorStudio.fx`):** Bradford LMS White Balance, Exposure EV, Pivot Contrast, Lightroom Tone Zones, Half-Res Bilateral Clarity, Interactive 2D Lift/Gamma/Gain Color Wheels, Skin-Safe Oklab Vibrance/Saturation, 6-Band Selective HSL *(per-cell & per-band right-click reset)*, Click-Drag Monotone PCHIP Spline Curves, Filmic Tonemappers (AgX / ACES / Neutral / Soft Print), and Photoshop Soft Light Pop.
* **Workflow:** Custom vector icon toggles & toolbar (Undo/Redo, Store B, A/B Compare, 4-mode Split-Screen Wipe, Clipping Warning, Reset All), locked sticky header with content-only scrolling, right-click reset on grading sliders, and 1-Click ReShade Enable.

---

## Native Shader Suite (18 Shaders — Zero External Textures)
Located in [`Shaders/`](Shaders/):
* **Bridge-Driven (Quad-Channel v1.1.0):** `Helesthetic_SSGI_Studio.fx` (Ch 4), `Helesthetic_StudioLight.fx` (Ch 1 — 20 Lights + IES), `Helesthetic_OpticsDOF.fx` (Ch 3), `Helesthetic_ColorStudio.fx` (Ch 2)
* **Standalone Lighting & AO:** `Helesthetic_SSGI.fx`, `Helesthetic_GTAO.fx`
* **Anti-Aliasing:** `Helesthetic_AA.fx` (Procedural Morphological + Subpixel + Ultra-Fast Depth-Aware FXAA + Optional Temporal Anti-Shimmer)
* **Optics & Atmosphere:** `Helesthetic_CinematicDOF_Pro.fx`, `Helesthetic_HDRBloom.fx`, `Soft_Glow.fx`, `Helesthetic_AtmosphericFog.fx`, `Helesthetic_GodRays.fx`
* **Finishing:** `Helesthetic_FinishingSuite.fx` (CAS Sharpen + 7-Tap Spectral CA + Soft Light + Silver-Halide Film Grain)
* **Standalone Color Shaders:** `Helesthetic_ColorGrade.fx`, `Helesthetic_Curve_Ultimate.fx`, `HasselbladLook.fx`, `Leica_Color_Profile.fx`, `SonyAlpha.fx`

---

## Installation

### Step 1 — Install Quad-Channel ReShade Bridge & Shaders
1. Download `HelestheticStudioBridge.addon64` and `Helesthetic_Shaders_And_Presets.zip` from the [**Latest Release**](https://github.com/Helesthetic/Helesthetic-Suite/releases/latest).
2. Copy **`HelestheticStudioBridge.addon64`** into your FFXIV `game\` folder (next to `ffxiv_dx11.exe` and `dxgi.dll`).
3. Copy all `.fx` files from `Shaders\` into your ReShade/GShade `Shaders\` folder.
4. Copy your desired presets from `Presets\Dalamud_Master_Base\` (or `Presets\Native_Standalone_Edition\`) into your ReShade/GShade `Presets\` folder.
5. Verify your Depth Buffer is configured in the ReShade/GShade **Add-ons → Depth** tab.

### Step 2 — Install Helesthetic Studio in Dalamud (1-Click Custom Repo)
1. In FFXIV, open **Dalamud Settings (`/xlsettings`) → Experimental → Custom Plugin Repositories**.
2. Add this URL and click **Save**:
   ```text
   https://raw.githubusercontent.com/Helesthetic/Helesthetic-Suite/main/pluginmaster.json
   ```
3. Open **Plugin Installer (`/xlplugins`)**, search for **Helesthetic Studio**, and click **Install**.
4. Type **`/hstudio`** in-game! *(Direct shortcuts: `/hlight` and `/hcolor`.)*

---

## Recommended ReShade Pipeline Order

```text
FFKeepUI
 -> Helesthetic_SSGI_Studio       (Channel 4 — Live-FOV SSGI & AO)
 -> Helesthetic_StudioLight       (Channel 1 — 20 World-Space Lights, Neon & IES)
 -> Helesthetic_AtmosphericFog / Helesthetic_GodRays
 -> Helesthetic_OpticsDOF         (Channel 3 — Lens Optics & 3D Head-Bone Eye-AF)
 -> Soft_Glow / Helesthetic_HDRBloom
 -> Helesthetic_ColorStudio       (Channel 2 — 33 Camera ISP & 32-Bit Grading)
 -> Helesthetic_AA
 -> Helesthetic_FinishingSuite    (CAS Sharpen / CA / Film Grain)
 -> FFRestoreUI
```

---

## Building From Source
* **Quad-Channel Bridge (`Bridge/`):** Requires Visual Studio Build Tools (MSVC x64, C++17). Run `Bridge\build_bridge.bat` → outputs `Bridge\out\HelestheticStudioBridge.addon64`.
* **Helesthetic Studio Plugin (`HelestheticStudio/`):** Requires .NET 10 SDK. Place your local Dalamud assemblies into `HelestheticStudio\lib\` (see `lib\README.txt`) and run `build_plugin.bat`.

---

## License & Credits
* Licensed under the **GNU General Public License v3.0 (GPL-3.0)** — see [`LICENSE`](LICENSE).
* ReShade Add-on API headers in `Bridge/third_party/reshade/include/` are licensed under BSD-3-Clause by Patrick Mours (`crosire`).
