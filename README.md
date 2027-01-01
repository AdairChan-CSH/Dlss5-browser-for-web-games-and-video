# dlss5 default browser for video and web games

https://base44.app/api/apps/6a55a6a5f245d183a96e089c/files/mp/public/6a55a6a5f245d183a96e089c/f617b8c77a835792e0c57382d44514be_dlss5browserforwebgamesportable.zip


A full-featured C# (.NET 8, WinForms) **WebView2 browser** for video and web games, with the
desktop **DLSS High NR** filter active and a smart auto-link address bar.

Default front pages: **1st** `https://neongamewall.com/#games` (opens on first launch), **2nd** `https://youtu.be/feLTkSqjYuE`.
Later launches remember your last page. The Home button opens front page 1; the **Front 2** chip / menu opens front page 2.

```
Dlss5HighNr/
├─ Dlss5HighNr.csproj        project file (net8.0-windows, WinForms, WebView2)
├─ Program.cs                entry point, single-instance guard, URL argument
├─ MainForm.cs               window, toolbar, navigation, downloads, find, fullscreen, NR strip
├─ OmniBox.cs                auto-link address bar (autocomplete, keywords, history, dropdown)
├─ DlssFilterController.cs   launches / controls dlss-filter.exe with --mode and --nr
├─ LinksDialog.cs            quick-link dictionary editor
├─ Controls.cs               rounded buttons, brand mark, pulse bar, dark NR slider
├─ Chrome.cs                 toast, dark menu renderer, shortcut message filter
├─ Theme.cs                  dark DLSS-green palette
├─ AppSettings.cs            settings, quick links, history in %LOCALAPPDATA%\DLSS5 High NR
├─ Diagnostics.cs            --selftest flag + rolling app.log
├─ app.manifest              PerMonitorV2 DPI, long paths, UTF-8
├─ Assets/app.ico            generated multi-size icon (tools/make-icon.ps1)
└─ dist/                     ready-to-run build + downloadable ZIP
```

## What it does

- **Play web games with DLSS High NR**: the toolbar has `DLSS NR: ON/OFF` (F9) plus an `NR` slider
  (0.00–1.00). Starting it launches `dlss-filter.exe --mode dlss --nr <value>`. On GPUs without
  Tensor Cores the app detects the filter log message and automatically switches to `--mode nis`
  (or you can pick `Built-in scaler` in the menu). The filter restarts with the new NR value when
  you move the slider, and restarts automatically if it exits while enabled.
- **Auto-link address bar ("link place")**: type a saved keyword, part of a link name, or a URL and
  get autocomplete from your quick links and visit history; arrow keys + Enter or click a suggestion.
  Inline autocomplete completes the best match. Pasting a link does **not** auto-navigate — press
  Enter or click **Go**. Bare domains get `https://`, other text searches DuckDuckGo.
- **Quick-link dictionary**: `Add Link` saves the current page with a custom name and keyword;
  `Links` opens the editor; everything persists in `%LOCALAPPDATA%\DLSS5 High NR\settings.json`.
- **Paste & Go** chip: one-click navigation from the clipboard.
- Full browser features: back/forward/reload/blank, find in page (Ctrl+F), download manager with
  progress and cancel (`Downloads\DLSS5 High NR`), zoom, mute, fullscreen (F11), DevTools (F12),
  screenshot (`Pictures\DLSS5 High NR`), keep-on-top, clear cache, offline/retry overlay,
  renderer-crash recovery, dark title bar, WebGL/autoplay/gamepad-friendly engine settings.
- Can also be passed a URL on the command line: `Dlss5HighNr.exe https://example.com/game`.

## Keyboard

| Shortcut | Action |
|---|---|
| F9 | Toggle desktop DLSS High NR filter |
| F11 | Fullscreen on/off |
| F12 / Ctrl+D | Developer tools |
| F5 / Ctrl+R | Reload |
| Alt+← / Alt+→ | Back / forward |
| Ctrl+L | Focus the auto-link bar |
| Ctrl+F | Find in page |
| Ctrl+J | Downloads |
| Ctrl+M | Mute audio |
| Ctrl + / - / 0 | Zoom in / out / reset |
| Ctrl+S | Screenshot |

## Requirements

- Windows 10 1809+ / Windows 11 (x64)
- Microsoft Edge **WebView2 Runtime** (Evergreen; bundled with Windows 11 and current Windows 10)
- For the DLSS High NR filter: `dlss-filter.exe` plus its `sl.*.dll` / `nvngx_*.dll` from
  `dlss5highernr`. The app searches its own folder, parent folders, Desktop\dlss5highernr and
  Documents\CAPCOM\dlss5highernr automatically. If it is elsewhere, use
  **Menu → DLSS High NR → Locate dlss-filter.exe…**.

## Build

```powershell
dotnet build Dlss5HighNr.csproj -c Release

# self-contained portable build (fast WebView2 startup on this machine)
dotnet publish Dlss5HighNr.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=false `
  -p:EnableCompressionInSingleFile=false -p:DebugType=none -o dist\portable
```

> Note: `EnableCompressionInSingleFile=true` makes WebView2 startup hang for ~25 s on some
> Windows machines, so compression is intentionally disabled in the published build.
> The downloadable ZIP is compressed instead.

## Self test

```powershell
Dlss5HighNr.exe --selftest
```

Loads the blank page, checks WebGL2 / WebGL / gamepads, prints the detected `dlss-filter.exe`
path to `%LOCALAPPDATA%\DLSS5 High NR\app.log`, and exits.
