# OBS Clips Companion

Lightweight standalone Windows system-tray companion for instant replay clipping with **OBS Studio** as the backbone.

## Features
* **First-Time Setup Wizard & Settings (`Settings…` in tray menu):**
  * Auto-detects **NVIDIA (GTX 10 / RTX 20 / 30 / 40 / 50)** and **AMD (Polaris / RDNA 1–4)** GPUs with a software `x264` fallback.
  * Presets: **Light**, **Balanced**, **High** + **30 / 60 fps**.
  * Custom **buffer length** (defaults to `2 min`, supports `1–30 min`).
  * **Monitor picker** showing real physical resolutions & refresh rates, auto-packed into a non-overlapping canvas (side-by-side or 2-row grid) with live **codec limit warnings** and **estimated GPU/RAM usage**.
  * Output folder picker (defaults to `Videos\Clips`).
  * Uses **DXGI Desktop Duplication** (`method: 1`) so clips stay smooth even when OBS is minimized to tray.
  * Keeps `service.json` empty so accidental streaming is impossible.
* **Instant Clipping:**
  * Global hotkey **`Ctrl + Alt + S`** (or **double-click** the tray icon) saves the buffer and pops a notification with the filename.
  * **Open Last Clip** remembers the last clip across restarts (`last_clip.txt`, falling back to the newest `.mp4` in the clips folder) and opens it directly in your default player (`mpv`, etc.).
* **Clean Profile Switching:**
  * Remembers your previous OBS profile & scene collection from `global.ini` in `companion_settings.json`.
  * **`Stop Clipping → <Profile>`** cleanly stops the Replay Buffer, closes the `Clips` OBS instance, reopens OBS with your previous profile/scene collection, and exits the companion.
  * **`Quit Companion + Stop OBS`** shuts OBS down cleanly via `taskkill /IM obs64.exe` (no `/F`, no crash prompt).

## Files
* `ClipsCompanion.exe` — Standalone single-file binary (`.NET Framework 4.x`, embedded `app.ico`)
* `ClipsCompanion.cs` — Tray app, OBS WebSocket v5 client, hotkey, persistence, profile switching
* `SetupWizard.cs` — GPU/monitor detection, auto-packing, impact estimator, Settings/Setup UI, OBS config writer
* `app.ico` — Multi-resolution transparent replay + record-dot icon
* `companion_settings.json` — Persisted settings & remembered previous OBS profile

## Requirements
* **Windows 10 (1903+) or Windows 11**, 64-bit *(uses built-in `.NET Framework 4.5+`)*
* **OBS Studio 31.0+** recommended *(uses built-in `obs-websocket v5`, `obs_nvenc_*_tex`, and `hybrid_mp4`; OBS 28+ minimum for built-in WebSocket v5)*
* **GPU:** NVIDIA GTX 10-series+ or AMD Radeon RX 400-series+ recommended *(falls back to software `x264` otherwise)*

## Quick Start (No Building Needed)
1. Download **`OBS-Clips-Companion-Setup.exe`** (recommended installer) or **`ClipsCompanion.exe`** (portable) from the [Releases](https://github.com/aoaoaoaoaoaoaoaoaoaoaoaoaoao/obs-clips-companion/releases) page.
2. Make sure **OBS Studio** is installed (Windows 10/11 already includes `.NET Framework 4.x`).
3. Run the installer — it places the app cleanly in `%LOCALAPPDATA%\Programs\OBS Clips Companion`, creates a Start Menu shortcut (plus optional Desktop & Startup shortcuts), registers a normal Windows uninstall entry, and launches the **First-Time Setup Wizard**.

## Build from Source
```powershell
.\build.ps1
```
*(Builds both `ClipsCompanion.exe` and `OBS-Clips-Companion-Setup.exe`.)*

## Notes
Built with AI assistance (Antigravity / Gemini) based on my requirements, testing, and layout preferences.

