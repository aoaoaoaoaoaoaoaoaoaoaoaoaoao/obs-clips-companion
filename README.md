# OBS Clips Companion

A lightweight Windows system-tray companion for instant replay clipping across one or multiple monitors, powered by **OBS Studio**.

## Features
* **First-Time Setup Wizard & Settings** — Detects your GPU (NVIDIA / AMD / Intel) and connected monitors (name, resolution, and refresh rate), then creates a dedicated `Clips` profile and scene collection in OBS.
* **Multi-Monitor Canvas** — Select any combination of monitors; they are packed automatically into a single canvas with codec-limit warnings and estimated GPU/RAM usage.
* **Quality Presets & Custom Buffer** — Choose `Light`, `Balanced`, or `High` presets, `30` or `60` fps, any buffer length from `1` to `30` minutes, tray recording dot color (`Green` / `Red`), and your clips folder.
* **Instant Clipping** — Press **`Ctrl + Alt + S`** (or double-click the tray icon) to save a replay and get a notification.
* **Built-In Clip Browser & Per-Monitor Playback** — Browse all recorded clips with preview thumbnails and watch either all monitors together or any single monitor in **mpv** or **VLC**. Includes a one-click **Copy mpv Hotkeys** button.
* **Profile Switching** — Return to your previous OBS profile anytime from the tray menu when you want to stream.

## Screenshots
| Settings & First-Time Setup | Clip Browser (Per-Monitor Playback) |
| :---: | :---: |
| ![Settings](screenshots/settings.png) | ![Clip Browser](screenshots/clip-browser.png) |

## Requirements
* **Windows 10 (1903+) or Windows 11** (64-bit)
* **OBS Studio 31.0+** recommended *(OBS 28+ minimum for built-in WebSocket v5)*
* **GPU:** NVIDIA GTX 10-series+, AMD Radeon RX 400-series+, or Intel QuickSync / Arc recommended *(falls back to software `x264` otherwise)*

*(Portable/custom OBS installs can also set `"ObsExePath"` in `%APPDATA%\OBSClipsCompanion\companion_settings.json`.)*

## Download
Grab **`OBS-Clips-Companion-Setup.exe`** (installer) or **`OBS-Clips-Companion.exe`** (portable) from [Releases](https://github.com/aoaoaoaoaoaoaoaoaoaoaoaoaoao/obs-clips-companion/releases).

The installer places the app in `%LOCALAPPDATA%\Programs\OBS Clips Companion`, lets you choose Start Menu, Desktop, and Startup shortcuts, and registers a standard Windows uninstaller.

To update, just run the latest installer again — your settings and clips are preserved.

## Build from Source
```powershell
.\build.ps1
```
Outputs `ClipsCompanion.exe` and `OBS-Clips-Companion-Setup.exe`.

---
*Built with AI assistance (Antigravity / Gemini).*
