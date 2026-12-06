# VR Monitor Swap

Turns chosen monitors off while your PC VR headset is on, and back on when you're done. Automatically, from the tray, with no polling.

![Settings window](docs/settings.png)

## Why

A graphics card can only drive a few screens at once. NVIDIA cards have 4 "display heads", and a high resolution, high refresh rate monitor that uses DSC (Display Stream Compression) takes **2 of them**. Many PC VR headsets (Pimax, Bigscreen Beyond, Varjo, ...) also use DSC and need 2. So with a 4K 240 Hz monitor plus two more screens, the headset finds no free heads and stays black.

The usual fix is to turn a monitor off in Windows settings every time you play VR and turn it back on afterwards. This app does that for you.

## How it works

- It waits for Windows to report your headset on USB (`WM_DEVICECHANGE` device events, so it uses no CPU while waiting).
- **Headset on:** it removes the chosen monitors from the desktop. That takes about half a second, and the graphics card frees their display heads. Your headset's own software only turns on the headset's screen when VR starts, so there's plenty of time.
- **Headset off:** after a short grace period (10 s by default, so a headset reboot doesn't make your monitors flicker), it puts your exact previous layout back.
- Monitors are recognized by the serial number in their EDID, so it doesn't matter which port they're plugged into. The headset is recognized by its USB VID/PID, on any port.
- It never saves the "monitor off" layout to Windows. If the PC crashes or restarts during VR, Windows boots with your normal layout, and the app also checks for this at startup.

## Install

1. Download `VRMonitorSwap.exe` from [Releases](../../releases). It's a single 40 KB file with nothing to install, and it runs on the .NET Framework that ships with Windows 10 and 11.
2. Put it somewhere permanent (for example `%LOCALAPPDATA%\VRMonitorSwap`) and run it.
3. In the window that opens:
   - **Your VR headset:** turn the headset on and pick it from the list, or click **Detect...** and then turn it on.
   - **Monitors to turn off:** tick the monitor(s) that need to make room. Usually that's the one with the highest resolution or refresh rate.
   - Click **Test (5 s)** to see it work, tick **Start with Windows**, then **Save**.

That's it. The tray icon turns green while monitors are off for VR. Right-click it for settings, pause, manual on/off and the log.

> Windows SmartScreen may warn about an unknown app because the exe isn't code-signed. Click "More info", then "Run anyway", or build it yourself (below).

## Build from source

No SDK needed. Windows comes with the C# compiler for .NET Framework:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

The exe lands in `dist\`.

## Troubleshooting

- **Screens didn't come back:** press `Win+P` and choose **Extend**, or right-click the tray icon and choose **Turn monitors back on now**.
- **Log:** right-click the tray icon, then **Open log** (`%APPDATA%\VRMonitorSwap\log.txt`).
- **From a terminal** (these change nothing):
  - `VRMonitorSwap.exe --list` shows monitors with their IDs, plus USB devices
  - `VRMonitorSwap.exe --validate` checks that Windows accepts turning off the saved monitors
- **Two identical monitors without serial numbers:** they're told apart by the port they use, so keep them on the same ports.
- **Settings file:** `%APPDATA%\VRMonitorSwap\config.ini`

## Uninstall

Untick **Start with Windows** (or delete the `VRMonitorSwap` value under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`), exit from the tray, then delete the exe and `%APPDATA%\VRMonitorSwap`.

## License

MIT
