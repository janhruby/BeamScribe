<p align="center">
  <img src="src/BeamScribe.App/Assets/BeamScribe.png" alt="BeamScribe Icon" width="96" height="96" />
</p>

<h1 align="center">BeamScribe</h1>

<p align="center">
  Windows desktop laser cutting and engraving controller for GRBL 1.1 machines.<br />
  Built with C# 14, WPF (Windows 11 Fluent Dark), SkiaSharp, Clipper2, and .NET 10.
</p>

---

## Features

### Vector Import & Validation
- **SVG & DXF Importers**: Supports shapes, nested transforms, Bézier curves, bulges, splines, blocks (`INSERT`), and automatic color/layer mapping.
- **Pre-Commit Import Validation Dialog**: Stages imports before mutating your project and reports structured `Error`, `Warning`, and `Info` diagnostics with actionable fix steps.
- **Common Export Pitfall Detection**:
  - **DXF**: Unitless `$INSUNITS` (25.4× inch/mm mismatch risk), skipped live `TEXT`/`MTEXT`, `HATCH`, `IMAGE`/underlays, dimensions/annotations, missing `INSERT` blocks, spline fallbacks, and flattened 3D Z-coordinates.
  - **SVG**: Percentage dimensions from Affinity Designer **Set ViewBox**, unitless/`px` 72 vs 96 DPI scale drift, live `<text>`, ignored `<image>`/`<clipPath>`/`<mask>`/`<filter>`, CSS `<style>` + `class` rules, broken `<use>` references, and malformed `<path>` data.
  - **Geometry Checks**: Empty geometry, oversized designs exceeding machine bed bounds, sub-1 mm micro-geometry, duplicate/overlapping segments (double-burn detection), near-closed contour gaps (`0.01`–`1.5 mm`), open paths on `Fill` layers, and excessive vertex density.

### 2D Canvas & Parametric Drawing
- **Tools**: Select/Transform, Line, Rectangle, Rounded Rectangle, Circle/Ellipse, Vector Text, and Pan.
- **Precision Transform Bar**: Numeric `X`, `Y`, `W`, `H`, rotation (`Rot°`), and corner radius (`R`) editing around any 9-point anchor with optional aspect-ratio lock and grid snapping.
- **Arrange & Edit**: Multi-level Undo/Redo, Copy/Paste/Duplicate, Group/Ungroup, Align (Left, Center X, Right, Top, Center Y, Bottom), Center on Bed, Flip H/V, Arrow-key Nudge, and Grid Array duplication.

### Layers & Material Presets
- Color-coded operation layers supporting **Line** (cut/score) and **Fill** (hatch engrave) modes.
- Per-layer settings: speed (`mm/min`), power (`%`), pass count, hatch interval, hatch angle, overscan, kerf offset, output enable (`Out`), and visibility (`Vis`).
- **Material Presets Library**: Seeded with defaults (plywood, cardboard, leather, acrylic) plus JSON import/export.

### Toolpath & G-Code Engine
- **Clipper2 Geometry Processing**: Inward/outward kerf offset and bidirectional hatch fill with island/hole handling and overscan lead-in/out.
- **Path Optimization**: Inner holes cut before outer contours, ordered by nearest-neighbor travel minimization.
- **GRBL G-Code Emission**: Supports `M4` dynamic laser mode and `M3` constant mode, `AbsoluteCoords` / `CurrentPosition` origin modes, interactive **Toolpath & G-Code Preview** with move scrubbing, and `.gcode` / `.nc` export.

### GRBL 1.1 Machine Control
- USB-serial communication via `System.IO.Ports` using GRBL's 127-byte character-counting streaming protocol.
- Real-time status polling (`MPos`, `WPos`, `Feed`, `Spindle/Laser`, buffer usage).
- **Controls**: Frame Bounds, Start, Pause (`!`), Resume (`~`), Emergency Stop (`0x18` + `M5`), continuous/step Jogging, Homing (`$H`), Unlock (`$X`), Set/Go-to Origin, low-power Fire Focus, and interactive GRBL Console with command history.
- **Built-in Simulator**: Select `[Virtual GRBL Simulator]` in the COM port dropdown to test jobs and framing without physical hardware connected.

---

## Tech Stack & Requirements

- **OS**: Windows 10 (19041+) / Windows 11 (`x64`)
- **SDK**: [.NET 10 SDK](https://dotnet.microsoft.com/download) (`net10.0-windows10.0.19041`, C# 14)
- **Libraries**:
  - `SkiaSharp` & `SkiaSharp.Views.WPF` (`4.159.0`) — 2D canvas & path flattening
  - `Clipper2` (`2.0.0`) — polygon offsetting & boolean hatching
  - `IxMilia.Dxf` (`0.8.4`) — ASCII/binary DXF parsing
  - `System.IO.Ports` (`11.0.1`) — USB-serial GRBL transport
  - `CommunityToolkit.Mvvm` (`8.4.2`) — MVVM commands & observable state
  - `xUnit` (`2.9.3`) — core geometry, importer, toolpath, and GRBL protocol tests

---

## Build, Run & Test

```powershell
# Restore and build Release (x64)
dotnet build BeamScribe.slnx -c Release

# Run unit tests
dotnet test BeamScribe.slnx -c Release --no-build

# Run the desktop application
dotnet run --project src/BeamScribe.App/BeamScribe.App.csproj -c Release
```

### Windows Installer & Releases (Velopack)

BeamScribe uses [Velopack](https://velopack.io/) to build a framework-dependent Windows `Setup.exe` installer (which automatically checks for and installs the `.NET 10 Desktop Runtime (x64)` if missing) and delta update packages hosted on GitHub Releases (`Help -> Check for Updates...`).

```powershell
# Build tests, publish framework-dependent win-x64, and package into Releases/
.\scripts\pack-velopack.ps1 -Version 1.0.0
```

Outputs in `Releases/` include `BeamScribe-win-Setup.exe`, `BeamScribe-<version>-full.nupkg`, and `releases.win.json`. Pushing a version tag (e.g., `git tag v1.0.0 && git push origin v1.0.0`) automatically builds and publishes the GitHub Release via [`.github/workflows/release.yml`](.github/workflows/release.yml), along with a `SHA256SUMS.txt` checksum manifest and GitHub build provenance attestations.

#### Verifying Downloaded Releases

Download `BeamScribe-win-Setup.exe` and `SHA256SUMS.txt` from the GitHub Release, then verify file integrity and build provenance:

```powershell
# PowerShell: compare the installer's SHA-256 hash against SHA256SUMS.txt
(Get-FileHash .\BeamScribe-win-Setup.exe -Algorithm SHA256).Hash.ToLowerInvariant()
Select-String -Path .\SHA256SUMS.txt -Pattern 'BeamScribe-win-Setup.exe'
```

```bash
# Git Bash / Linux / macOS: verify checksums from SHA256SUMS.txt
sha256sum -c --ignore-missing SHA256SUMS.txt
```

```powershell
# GitHub CLI: verify Sigstore-backed build provenance attestation
gh attestation verify .\BeamScribe-win-Setup.exe -R janhruby/BeamScribe
```

---

## Vector Export Tips (Affinity Designer, Inkscape, Illustrator, CAD)

- **Affinity Designer (Recommended — SVG)**:
  1. Convert text to curves (`Layer -> Convert to Curves` / `Ctrl+Enter`) or check **Export text as curves**.
  2. In `Export -> SVG -> More`: set **Raster DPI = 96**, uncheck **Set ViewBox**, and set **Rasterize = Nothing**.
  3. SVG preserves smooth Bézier curves cleanly, whereas DXF export from Affinity often tessellates curves into dense polylines and omits `$INSUNITS`.
- **Affinity Designer (DXF)**:
  - Design 1:1 in millimeters, close open cut contours (`Node Tool -> Close Curve`), avoid `Expand Stroke` duplicates, and verify imported size in the Transform Bar.
- **Inkscape / Illustrator / Fusion 360**:
  - Convert text to paths/outlines, avoid `<style>` CSS classes (use **Presentation Attributes** or **Plain SVG**), remove embedded bitmaps, and export 2D sketches (running `OVERKILL` to remove overlapping lines).

---

## Keyboard Shortcuts

| Shortcut | Action | Shortcut | Action |
| :--- | :--- | :--- | :--- |
| `V` | Select / Transform Tool | `Ctrl+N` / `Ctrl+O` / `Ctrl+S` | New / Open / Save Project |
| `L` | Line Tool | `Ctrl+I` | Import SVG / DXF |
| `R` / `U` | Rectangle / Rounded Rect Tool | `Ctrl+Z` / `Ctrl+Y` | Undo / Redo |
| `E` | Circle / Ellipse Tool | `Ctrl+C` / `Ctrl+V` / `Ctrl+D` | Copy / Paste / Duplicate |
| `T` | Vector Text Tool | `Ctrl+G` / `Ctrl+Shift+G` | Group / Ungroup |
| `H` | Pan Tool | `F` | Zoom to Bed Fit |
| `Del` | Delete Selected | `Arrow Keys` | Nudge Selected |

---

## Configuration & Data Storage

- **App & Machine Data** (`%AppData%\BeamScribe\`):
  - `settings.json` — UI & grid preferences, selected machine profile
  - `machine_profiles.json` — work area, baud rate, max `S` (`$30`), homing, frame/fire power
  - `cutting_presets.json` — reusable material/layer presets
  - Corrupt JSON files are automatically backed up (`*.corrupt.<timestamp>.bak`) with a console warning before defaults are restored.
- **Project Files**: Saved as `.bsproj` containing layers, shapes, and job settings.

---

## Project Structure

```text
BeamScribe/
├── BeamScribe.slnx                 # .NET solution (x64)
├── Directory.Build.props           # Shared .NET 10, C# 14 & warning-as-error settings
├── src/
│   ├── BeamScribe.Core/            # Geometry, SVG/DXF import + validation, toolpath/G-code, GRBL
│   └── BeamScribe.App/             # WPF UI (Win11 Fluent Dark), Skia canvas, ViewModels, dialogs
└── tests/
    └── BeamScribe.Core.Tests/      # xUnit test suite
```

---

## Safety Notice

Never leave an operating laser cutter unattended. Always wear wavelength-appropriate laser safety eyewear, ensure proper ventilation/exhaust, verify machine work-area bounds and framing before firing at cutting power, and test `Emergency Stop` and limit switches on your hardware before running unattended paths.

## License

Licensed under the [MIT License](LICENSE).
