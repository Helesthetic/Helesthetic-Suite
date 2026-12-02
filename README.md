# Helesthetic Suite — FFXIV Virtual Photography & Color Science Ecosystem

[![License: GPL v3](https://img.shields.io/badge/License-GPLv3-blue.svg)](https://www.gnu.org/licenses/gpl-3.0)
[![Dalamud API 15](https://img.shields.io/badge/Dalamud-API%2015-brightgreen.svg)](#installation)
[![ReShade / GShade](https://img.shields.io/badge/ReShade%20%2F%20GShade-100%25%20Native-orange.svg)](#native-shader-suite-17-shaders)

**Helesthetic Suite** is a **100% free, original, zero-dependency** lighting, camera science, physically-based lens DoF, color grading, and post-processing ecosystem built for **Final Fantasy XIV** (GPose & Gameplay).

It pairs a **Unified Tri-Channel ReShade Add-on Bridge (`v1.4.0`)** with **two independent Dalamud plugins** and a complete **17-shader native ReShade suite** (zero external textures, zero paid shader dependencies).

---

## Architecture Overview

```mermaid
flowchart LR
    P1["HelestheticStudio<br/>(/hstudio — GPose Lighting)"] <-->|"Channel 1: StudioIPC_v4"| B["HelestheticStudioBridge.addon64<br/>(v1.4.0 Tri-Channel Bridge)"]
    P2["HelestheticColor<br/>(/hcolor — Grading & Lens DoF)"] <-->|"Channel 2: ColorIPC_v1"| B
    P2 <-->|"Channel 3: OpticsIPC_v1"| B
    B --> S1["Helesthetic_StudioLight.fx"]
    B --> S3["Helesthetic_OpticsDOF.fx"]
    B --> S2["Helesthetic_ColorStudio.fx"]
    S1 --> S3 --> S2 --> AA["Helesthetic_AA.fx"] --> FIN["Helesthetic_FinishingSuite.fx"]
```

Both plugins operate **100% independently** through a single `.addon64` bridge file — install only what you need, or run both together with zero conflicts and zero-cost passthrough when inactive.

---

## Core Modules

### 1. Helesthetic Color Studio v1.1 (`/hcolor`, `/hgrade`)
A Lightroom / DaVinci Resolve-style **32-bit floating-point Color Grading, Universal Camera ISP & Physically-Based Lens Optics DoF Studio** for both **Gameplay and GPose**:
* **33 Curated Camera Profiles & 33 Matching Signature-Lens Starter Looks** across **7 iconic brands**:
  * **Hasselblad (3):** X2D HNCS Studio Portrait, Landscape & Arch, Golden Hour Editorial *(Medium Format 53.7mm)*
  * **Leica (7):** M11 Standard, Noctilux Classic Analog, SL3 Contemporary, Q3 Vivid, Eternal Soft, Brass Vintage, M11 Monochrom B&W *(Full Frame 36mm)*
  * **Sony (6):** PP11 S-Cinetone, PP4 Classic Alpha, FX3 S-Log3 Cinema, Creative Look FL, VENICE 2 CineAlta *(1.85x Anamorphic)*, FX6 Commercial Clean
  * **Fujifilm (6):** Provia, Velvia, Classic Chrome, Classic Negative, Eterna Cinema, Acros B&W *(APS-C 23.5mm)*
  * **Canon (3):** EOS R5 Warm Portrait, EOS Standard, Cinema EOS C-Log3
  * **Nikon (4):** Z9 EXPEED Neutral, Z8 Rich Tone Portrait, Z9 Vivid Landscape, Deep Tone Monochrome
  * **Kodak / Film (4):** Portra 400, Gold 200, CineStill 800T *(12-tap crimson-orange Optical Halation + 1.5x Anamorphic)*, Vision3 2383 Cinema Print
* **Physically-Based Lens Optics & 3D Target Eye-AF (`Helesthetic_OpticsDOF.fx`):**
  * Real **3D Target Face/Eye-AF** projecting your GPose target's 3D head position directly into screen UV (works even under Rule-of-Thirds & camera roll!).
  * **Live GPose Zoom / FOV Sync**, Sensor Width selector (Medium Format / Full Frame / APS-C), f-stop Aperture, polygonal/rounded bokeh blades, Anamorphic squeeze, Cat-Eye vignetting, Longitudinal CA (LoCA), and CoC / Focus Peaking debug views.
  * Starts OFF & GPose-Only by default (0% FPS hit in Gameplay). Changing Camera ISP keeps your current DoF untouched unless you pick a Starter Look or enable Auto-Sync.
* **Data-Driven Universal Camera ISP Engine:** 3×3 linear sensor matrix, Helmholtz-Kohlrausch 16-bit color density, 6-band sensor calibration, C1-smooth highlight knee roll-off, B&W channel mixer, 8-tap circular micro-contrast, linear $\cos^4$ vignette, and 12-tap dual-ring optical halation.
* **Pro Grading Controls:** Bradford LMS White Balance, Exposure EV, Pivot Contrast, Highlights/Shadows/Whites/Blacks, Half-Res Bilateral Edge-Aware Clarity, **Interactive 2D Lift/Gamma/Gain Color Wheels**, Skin-Safe Oklab Vibrance/Saturation, 6-Band Selective HSL *(per-cell & per-band right-click reset)*, **Click-Drag Monotone PCHIP Spline Curves** (default 2 endpoints, up to 12 points/channel), Filmic Tonemappers (AgX / ACES / Neutral / Soft Print), and Photoshop Soft Light Pop.
* **Modern Studio UI & Workflow Tools:** Custom resolution-independent vector icon toggles (RGB Grading & Camera DoF), compact vector utility toolbar (Undo/Redo, Store B, A/B Compare, 4-mode Split-Screen Wipe, Clipping Warning, isolated Reset All), 6 custom vector icon tabs, sticky locked header with content-only scrolling, **Right-Click Reset to neutral on every slider/cell**, JSON Preset Manager, and **1-Click ReShade Enable**.

### 2. Helesthetic Studio Light (`/hstudio`, `/helesthetic`)
A **GPose-only World-Space 8-Light Studio Lighting & Contact-Hardening Shadow Renderer**:
* 8 independent world-space studio lights (Softbox, Spotlight, Point, Directional) with Kelvin temperature, gel tint, and gobo projections.
* Progressive contact-hardening screen-space shadows, material roughness/specular & Skin Subsurface Scattering (SSS), Darkroom backdrop dimming, 3D ImGuizmo viewport controls, and zero-cost passthrough outside GPose.

### 3. Native Shader Suite (17 Shaders — Zero External Textures)
Located in [`Shaders/`](Shaders/):
* **Bridge-Driven (Tri-Channel v1.4.0):** `Helesthetic_StudioLight.fx` (Ch 1), `Helesthetic_ColorStudio.fx` (Ch 2), `Helesthetic_OpticsDOF.fx` (Ch 3)
* **Lighting & AO:** `Helesthetic_SSGI.fx` (Horizon-Based GI + Multi-Bounce AO), `Helesthetic_GTAO.fx` (Half-Res Ground-Truth AO)
* **Anti-Aliasing:** `Helesthetic_AA.fx` (All-in-One Procedural Morphological + Selective Subpixel + Ultra-Fast Depth-Aware FXAA + Optional Depth-Guided Temporal Anti-Shimmer)
* **Optics & Atmosphere:** `Helesthetic_CinematicDOF_Pro.fx` (Standalone DoF), `Helesthetic_HDRBloom.fx`, `Soft_Glow.fx`, `Helesthetic_AtmosphericFog.fx`, `Helesthetic_GodRays.fx`
* **Finishing:** `Helesthetic_FinishingSuite.fx` (CAS Sharpen + 7-Tap Spectral CA + Photoshop Soft Light + Silver-Halide Film Grain)
* **Standalone Non-Dalamud Color Shaders:** `Helesthetic_ColorGrade.fx`, `Helesthetic_Curve_Ultimate.fx`, `HasselbladLook.fx`, `Leica_Color_Profile.fx`, `SonyAlpha.fx`

### 4. Presets Included
* **`Presets/Dalamud_Master_Base/` (2 Master Base Presets):** One neutral GPose preset (`SSGI + OpticsDOF + ColorStudio + Hybrid AA`) and one high-FPS Gameplay preset (`GTAO + OpticsDOF + ColorStudio + Ultra-Fast FXAA`) — control all 33+ camera looks, lens optics, and custom grading instantaneously from `/hcolor` without ever reloading ReShade!
* **`Presets/Native_Standalone_Edition/` (32 Standalone Presets):** 16 SSGI GPose presets + 16 Pure GTAO Gameplay presets for users running ReShade/GShade without Dalamud.

---

## Installation

### Step 1 — Install Unified ReShade Bridge & Shaders
1. Download `HelestheticStudioBridge.addon64` and `Helesthetic_Shaders_And_Presets.zip` from the [**Latest Release**](https://github.com/Helesthetic/Helesthetic-Suite/releases/latest).
2. Copy **`HelestheticStudioBridge.addon64`** into your FFXIV `game\` folder (the same folder as `ffxiv_dx11.exe` and `dxgi.dll`).
3. Copy all `.fx` files from `Shaders\` into your ReShade/GShade `Shaders\` folder.
4. Copy your desired presets from `Presets\` into your ReShade/GShade `Presets\` folder.
5. Make sure your Depth Buffer is configured in the ReShade/GShade **Add-ons → Depth** tab.

### Step 2 — Install Dalamud Plugins (1-Click Custom Repo)
1. In FFXIV, open **Dalamud Settings (`/xlsettings`) → Experimental → Custom Plugin Repositories**.
2. Add this URL and click **Save**:
   ```text
   https://raw.githubusercontent.com/Helesthetic/Helesthetic-Suite/main/pluginmaster.json
   ```
3. Open **Plugin Installer (`/xlplugins`)**, search for **Helesthetic**, and install **Helesthetic Color Studio** and/or **Helesthetic Studio Light**.
4. Use `/hcolor` (Gameplay & GPose) and `/hstudio` (GPose) in-game!

---

## Recommended ReShade Pipeline Order

```text
FFKeepUI
 -> Helesthetic_SSGI  (or Helesthetic_GTAO for Gameplay)
 -> Helesthetic_StudioLight       (/hstudio)
 -> Helesthetic_AtmosphericFog / Helesthetic_GodRays
 -> Helesthetic_OpticsDOF         (/hcolor — or Helesthetic_CinematicDOF_Pro standalone)
 -> Soft_Glow / Helesthetic_HDRBloom
 -> Helesthetic_ColorStudio       (/hcolor)
 -> Helesthetic_AA
 -> Helesthetic_FinishingSuite    (CAS Sharpen / CA / Film Grain)
 -> FFRestoreUI
```

---

## Building From Source

* **Unified Bridge (`Bridge/`):** Requires Visual Studio Build Tools (MSVC x64, C++17). Run `Bridge\build_bridge.bat` → outputs `Bridge\out\HelestheticStudioBridge.addon64`.
* **Dalamud Plugins (`HelestheticStudio/` & `HelestheticColor/`):** Requires .NET 10 SDK. Place your local Dalamud assemblies into each plugin's `lib\` folder (see `lib\README.txt`) and run `build_plugin.bat`.

---

## License & Credits

* Licensed under the **GNU General Public License v3.0 (GPL-3.0)** — see [`LICENSE`](LICENSE).
* ReShade Add-on API headers in `Bridge/third_party/reshade/include/` are licensed under BSD-3-Clause by Patrick Mours (`crosire`).
