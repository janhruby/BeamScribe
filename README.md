<p align="center">
  <img src="src/BeamScribe.App/Assets/BeamScribe.png" alt="BeamScribe Icon" width="84" height="84" />
</p>

<h1 align="center">BeamScribe</h1>

<p align="center">
  Windows desktop laser cutting and engraving software for GRBL 1.1 machines.
</p>

<p align="center">
  <a href="https://github.com/janhruby/BeamScribe/releases/latest"><img src="https://img.shields.io/github/v/release/janhruby/BeamScribe?label=Release" alt="Latest Release" /></a>
  <a href="LICENSE"><img src="https://img.shields.io/github/license/janhruby/BeamScribe" alt="MIT License" /></a>
  <img src="https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-0078D6" alt="Windows 10/11 x64" />
  <a href="https://github.com/janhruby/BeamScribe/actions/workflows/ci.yml"><img src="https://github.com/janhruby/BeamScribe/actions/workflows/ci.yml/badge.svg" alt="CI Build" /></a>
  <a href="https://github.com/janhruby/BeamScribe/releases"><img src="https://img.shields.io/github/downloads/janhruby/BeamScribe/total?label=Downloads" alt="Total Downloads" /></a>
</p>
<p align="center">
  <img src="docs/screenshot.png" alt="BeamScribe workspace showing vector editing, layers, offset geometry, and GRBL machine controls" width="900" />
</p>

## Features

- **Design & Vector Editing** — Draw lines, rectangles, rounded rectangles, circles/ellipses, and vector text on a zoomable millimeter canvas. Edit position, size, rotation, and corner radius with 9-point anchoring and aspect-ratio lock. Includes **inflate/deflate closed-geometry offset**, grid arrays, align, flip, group/ungroup, and multi-level undo/redo.
- **SVG & DXF Import** — Import vector files with automatic color-to-layer mapping. A pre-import validation dialog catches common issues—like scale mismatches, open paths, unoutlined text, and duplicate lines—before changing your project.
- **Layers & Material Presets** — Organize jobs into color-coded **Line** (cut/score), **Dashed**, and **Fill** (hatch engrave) layers with per-layer speed, power, passes, kerf offset, and overscan. Save and reuse settings in the built-in Material Presets Library.
- **Toolpath Preview & G-Code** — Cuts inner holes before outer contours, optimizes travel order, previews toolpaths with interactive move scrubbing, and exports `.gcode` / `.nc`.
- **GRBL 1.1 Machine Control** — Connect over USB serial with live position readouts, framing, jogging, homing, low-power focus fire, emergency stop, and a command console. Includes a built-in **Virtual GRBL Simulator** for testing jobs without hardware connected.

## Getting Started

### Download
Grab the latest Windows installer (`BeamScribe-win-Setup.exe`, ~26 MB) from [GitHub Releases](https://github.com/janhruby/BeamScribe/releases/latest). Installed builds support delta auto-updates via `Help → Check for Updates...` (the optional startup update check is the app's only network call and can be disabled under `Help → Check for Updates on Startup`).

- **System Requirements:** Windows 10 (build 19041+) or Windows 11 (`x64`). The installer automatically downloads and installs the **.NET 10 Desktop Runtime (x64)** if missing.
- **Try Without a Laser:** No hardware plugged in? Select **`[Virtual GRBL Simulator]`** in the Port dropdown to import SVG/DXF files, inspect the pre-import validation dialog, scrub toolpaths, and run a simulated job safely.
- **SmartScreen & Binary Verification:** Installers are not yet Authenticode-signed, so Windows Defender SmartScreen may show an *"Unknown publisher"* warning (click **More info → Run anyway**). Every release includes `SHA256SUMS.txt` and GitHub Build Provenance Attestations so you can verify downloads directly against CI:
  ```powershell
  gh attestation verify BeamScribe-win-Setup.exe --repo janhruby/BeamScribe
  ```

### Run from Source
Requires Windows 10 (19041+) / Windows 11 (`x64`) and the [.NET 10 SDK](https://dotnet.microsoft.com/download):

```powershell
dotnet run --project src/BeamScribe.App/BeamScribe.App.csproj -c Release
```

For contributor build, format, and test commands, see [AGENTS.md](AGENTS.md).

## Current Scope & Hardware Compatibility

- **Works with:** Standard **GRBL 1.1** USB-serial laser cutters and engravers (e.g., Vevor, Sculpfun, Ortur, Atomstack, TwoTrees, Longer, Creality Falcon, and DIY GRBL diode lasers — including CH340 USB-serial boards).
- **Built for:** **Vector cutting, dashed scoring, and vector hatch engraving** (`SVG`, `DXF`, built-in shapes, and vector text), 100% offline with zero accounts or telemetry.
- **Not currently supported:** Raster/photo engraving (PNG/JPG grayscale or dithering — LaserGRBL pairs well alongside BeamScribe on Windows for photo engraving), macOS/Linux/ARM64, Ruida/Trocen/Marlin/Smoothieware/Galvo controllers, Wi-Fi/SD upload, camera alignment, rotary axis, Z-axis/autofocus, or M7/M8 air-assist G-code.

## Keyboard Shortcuts

| Shortcut | Action | Shortcut | Action |
| :--- | :--- | :--- | :--- |
| `V` | Select / Transform | `Ctrl+N` / `Ctrl+O` / `Ctrl+S` | New / Open / Save |
| `L` | Line | `Ctrl+I` | Import SVG / DXF |
| `R` / `U` | Rectangle / Rounded Rect | `Ctrl+Z` / `Ctrl+Y` | Undo / Redo |
| `E` | Circle / Ellipse | `Ctrl+C` / `Ctrl+V` / `Ctrl+D` | Copy / Paste / Duplicate |
| `T` | Vector Text | `Ctrl+G` / `Ctrl+Shift+G` | Group / Ungroup |
| `H` | Pan | `F` | Zoom to Bed Fit |
| `Del` | Delete Selected | `Arrow Keys` | Nudge Selected |

## Safety Notice

Never leave an operating laser cutter unattended. Always wear wavelength-appropriate safety eyewear, ensure proper ventilation, frame your job before firing at cutting power, and verify your emergency stop and limit switches before running.

## License

Licensed under the [MIT License](LICENSE).
