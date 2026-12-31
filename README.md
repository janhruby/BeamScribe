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
- **Layers & Material Presets** — Organize jobs into color-coded **Line** (cut/score), **Dashed**, and **Fill** (hatch engrave) layers with per-layer speed, power, passes, kerf offset, overscan, and **native GRBL air assist / coolant (`M7`, `M8`, `M9`)**. Save and reuse settings in the built-in Material Presets Library.
- **Toolpath Preview & G-Code** — Cuts inner holes before outer contours, optimizes travel order, emits minimal `M7`/`M8`/`M9` transitions (with automatic `M9` shutoff at job end), supports configurable **Job Start / Job End G-Code** per machine profile (including `G4 P<seconds>` dwell delays), previews toolpaths with interactive move scrubbing, and exports `.gcode` / `.nc`.
- **GRBL 1.1 Machine Control** — Connect over USB serial with live position and accessory (`A:FM`) readouts, framing, jogging, homing, low-power focus fire, manual **`M7 Mist` / `M8 Air` / `M9 Off`** controls, emergency stop (`0x18` + `M5` + `M9`), and a command console. Includes a built-in **Virtual GRBL Simulator** for testing jobs (including `M7`/`M8`/`M9` coolant state) without hardware connected.
- **Home Assistant & Job Lifecycle Webhooks** — Optionally trigger HTTP `POST` webhooks on `job_start`, `job_end`, `job_error`, and `job_estop` to automate external air-assist compressors, fume extractors, and workshop lighting.

## Getting Started

### Download
Grab the latest Windows installer (`BeamScribe-win-Setup.exe`, ~26 MB) from [GitHub Releases](https://github.com/janhruby/BeamScribe/releases/latest). Installed builds support delta auto-updates via `Help → Check for Updates...` (the optional startup update check can be disabled under `Help → Check for Updates on Startup`; optional job lifecycle webhooks are disabled by default and only call the URL you configure).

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

For contributor architecture, coding standards, build, format, and test commands, see [AGENTS.md](AGENTS.md).

## Home Assistant & Air Assist / Extraction

BeamScribe supports both **network-controlled smart plugs via Home Assistant webhooks** and **native GRBL `M7`/`M8`/`M9` coolant commands**.

### 1. Job Lifecycle Webhooks (Home Assistant)

Configure webhooks per machine profile in **Settings → Machine Profiles → Job Lifecycle Webhooks (Home Assistant)**:

- **Enable job lifecycle webhooks (HTTP POST)** — Disabled by default.
- **Webhook URL** — Target `http://` or `https://` endpoint, e.g.:
  - Single automation URL: `http://homeassistant.local:8123/api/webhook/beamscribe_job`
  - Per-event URL template: `http://homeassistant.local:8123/api/webhook/beamscribe_{event}` (`{event}` is replaced with the event name below).
- **Webhook Timeout (s)** — `1`–`30` seconds (default `5` s).
- **Abort job if start webhook fails** — Recommended for air assist. When enabled, a failed or timed-out `job_start` webhook blocks homing and cutting.

Frame traces (**Frame Bounds**) do **not** trigger job webhooks.

| Event | When it fires | Typical action |
| :--- | :--- | :--- |
| `job_start` | Before homing (`$H`) and streaming G-code | Turn ON air assist and fume extraction |
| `job_end` | After all G-code completes and GRBL returns to `Idle` (when status polling is enabled) | Turn OFF air assist immediately; turn OFF extraction after a purge cooldown |
| `job_error` | When a job fails or is cancelled mid-run | Turn OFF air assist; keep extraction running for a purge delay |
| `job_estop` | When **STOP** (E-Stop) is pressed during a job | Turn OFF air assist; keep extraction running for an extended purge delay (never blocks GRBL `0x18` + `M5` + `M9`) |

Each `POST` sends a JSON body (`application/json`):

```json
{
  "event": "job_start",
  "timestampUtc": "2026-12-30T07:30:00+00:00",
  "machineName": "Vevor 400x400 GRBL",
  "portName": "COM3",
  "originMode": "AbsoluteCoords",
  "moveCount": 142,
  "estimatedDurationSeconds": 95.4,
  "usesNativeAirAssist": true,
  "reason": null
}
```

#### Spin-Up & Post-Run Purge Delays (Custom Job Start / End G-Code)

Use the per-profile **Job Start G-Code** and **Job End G-Code** fields in **Settings → Machine Profiles** to add GRBL dwell delays (`G4 P<seconds>`) when you want the machine to wait for air pressure or airflow to stabilize:

- **Job Start G-Code** (runs before `M3`/`M4` and `G90`/`G91`):
  ```gcode
  G21
  M5
  G4 P3
  ```
- **Job End G-Code** (runs directly after the last job move, before automatic `M9`, `G90`, `G1 S0`, and `M5`):
  ```gcode
  G4 P15
  M2
  ```

#### Example Home Assistant Automation

Using `mode: restart` ensures a new `job_start` automatically cancels any pending extractor shutoff timer from the previous job:

```yaml
alias: Laser Air Assist & Extraction
mode: restart
triggers:
  - trigger: webhook
    webhook_id: beamscribe_job
    allowed_methods: [POST]
    local_only: true
actions:
  - choose:
      - conditions:
          - condition: template
            value_template: "{{ trigger.json.event == 'job_start' }}"
        sequence:
          - action: switch.turn_on
            target:
              entity_id:
                - switch.laser_air_assist
                - switch.laser_extractor
      - conditions:
          - condition: template
            value_template: "{{ trigger.json.event == 'job_end' }}"
        sequence:
          - action: switch.turn_off
            target:
              entity_id: switch.laser_air_assist
          - delay:
              seconds: 60
          - action: switch.turn_off
            target:
              entity_id: switch.laser_extractor
      - conditions:
          - condition: template
            value_template: "{{ trigger.json.event in ['job_error', 'job_estop'] }}"
        sequence:
          - action: switch.turn_off
            target:
              entity_id: switch.laser_air_assist
          - delay:
              seconds: 120
          - action: switch.turn_off
            target:
              entity_id: switch.laser_extractor
```

### 2. Native GRBL `M7` / `M8` / `M9` Air Assist

If your GRBL controller breaks out coolant pins (for example to a relay or ESPHome binary sensor):

- **Per layer:** Set **Air Assist** in the Cuts / Layers panel (or in **Presets...**) to `Off`, `M8Flood` (`M8`), `M7Mist` (`M7`), or `M7AndM8` (both).
- **Safe GRBL transitions:** Because `M9` turns off both `M7` and `M8` in GRBL 1.1, BeamScribe turns the laser off before switching modes, emits `M9` when disabling any active channel, and automatically emits `M9` after **Job End G-Code** (before `G90`, `G1 S0`, and `M5`) at the end of a job.
- **Manual control:** Use **M7 Mist**, **M8 Air**, and **M9 Off** in the **Move / Jog** tab. Active outputs highlight automatically based on GRBL `A:` accessory status reports, and **STOP** sends `M9` immediately after `M5`.
- **Default behavior:** Layers default to `Off`, so no `M7`/`M8`/`M9` lines are emitted unless you enable them (leaving manual `M8`/`M9` in **Job Start / End G-Code** unaffected).

## Current Scope & Hardware Compatibility

- **Works with:** Standard **GRBL 1.1** USB-serial laser cutters and engravers (e.g., Vevor, Sculpfun, Ortur, Atomstack, TwoTrees, Longer, Creality Falcon, and DIY GRBL diode lasers — including CH340 USB-serial boards).
- **Built for:** **Vector cutting, dashed scoring, and vector hatch engraving** (`SVG`, `DXF`, built-in shapes, and vector text), offline-first with zero accounts or telemetry.
- **Not currently supported:** Raster/photo engraving (PNG/JPG grayscale or dithering — LaserGRBL pairs well alongside BeamScribe on Windows for photo engraving), macOS/Linux/ARM64, Ruida/Trocen/Marlin/Smoothieware/Galvo controllers, Wi-Fi/SD upload, camera alignment, rotary axis, or Z-axis/autofocus.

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
