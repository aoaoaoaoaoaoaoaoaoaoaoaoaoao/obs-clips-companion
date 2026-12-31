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

## Rebuild
```powershell
& "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /optimize+ `
  /win32icon:app.ico /out:ClipsCompanion.exe `
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Management.dll `
  /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll `
  SetupWizard.cs ClipsCompanion.cs
```
