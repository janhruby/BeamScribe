<p align="center">
  <img src="src/BeamScribe.App/Assets/BeamScribe.png" alt="BeamScribe Icon" width="84" height="84" />
</p>

<h1 align="center">BeamScribe</h1>

<p align="center">
  Windows desktop laser cutting and engraving software for GRBL 1.1 machines.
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
Grab the latest Windows installer (`BeamScribe-win-Setup.exe`) from [GitHub Releases](https://github.com/janhruby/BeamScribe/releases). Installed builds check for updates automatically via `Help → Check for Updates...`.

### Run from Source
Requires Windows 10 (19041+) / Windows 11 (`x64`) and the [.NET 10 SDK](https://dotnet.microsoft.com/download):

```powershell
dotnet run --project src/BeamScribe.App/BeamScribe.App.csproj -c Release
```

For contributor build, format, and test commands, see [AGENTS.md](AGENTS.md).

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
