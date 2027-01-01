# CB1 Agent

CB1 Agent turns a **PXN-CB1** sim-racing button box into a control surface for Windows. It runs quietly in the system tray and lets the box:

- **Switch audio outputs** and mute the speakers or microphone.
- **Navigate virtual desktops** with the joystick, with a different **LED color for each desktop**.
- **Cycle through windows** on the current desktop.
- **Pin programs to buttons:** hold a button to pin the active window, then tap it to jump back to that window from anywhere. If the program was closed, tapping the button launches it again.
- **Move windows between desktops**, or pin a window to all desktops.
- **Lock the session** or show the desktop.
- **Get out of the way while you play:** when a game is running, the agent pauses itself and the LED turns red.

Version 0.13. Tested on Windows 10 22H2 (build 19045).

<p align="center"><img src="tools/mapper/cb1.svg" width="420" alt="PXN-CB1 layout with HID button numbers"></p>

## Requirements

- Windows 10 version 2004 through 22H2 (builds 19041–19045). Virtual desktop control relies on undocumented shell interfaces that differ on Windows 11; see [Limitations](#limitations).
- A PXN-CB1 (USB `VID_36E6 PID_8001`). No driver or vendor software is needed.

## Installation

1. Download `CB1Agent-vX.Y-win-x64.zip` from the [latest release](https://github.com/isaoparra/cb1-agent/releases/latest) and unzip it.
2. In the unzipped folder, right-click `install.ps1` and choose **Run with PowerShell**. Or, from PowerShell:

   ```powershell
   powershell -ExecutionPolicy Bypass -File install.ps1
   ```

The release is self-contained, so you do not need to install .NET. The script does the following, with no administrator rights needed:

1. Copies the agent to `%LOCALAPPDATA%\CB1Agent\app`.
2. Registers the agent to start when you sign in (`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`).
3. Starts the agent. A tray icon appears and the CB1 LED takes the color of the current desktop.

The executable is not code-signed, so Windows SmartScreen may warn about it the first time. Choose **More info → Run anyway**.

To update, unzip a newer release and run `install.ps1` again. If an installed `config.json` already exists, the script keeps it.

To uninstall:

```powershell
powershell -ExecutionPolicy Bypass -File install.ps1 -Uninstall
```

The uninstaller leaves your slots and log in `%APPDATA%\CB1Agent`.

### From source

With the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) installed, run this from the repository root:

```powershell
powershell -ExecutionPolicy Bypass -File tools\install-agent.ps1
```

It builds the agent and then installs it the same way.

## Usage

The full default layout is in [docs/control-mapping.md](docs/control-mapping.md). In short:

| Control | Action |
|---|---|
| ABS knob | Rotate to switch audio output; press to mute |
| TC knob press | Mute the microphone |
| Joystick ↑ ↓ | Previous / next window |
| Joystick ← → | Previous / next desktop |
| Joystick diagonals | Desktops 1–4 (↖ ↗ ↙ ↘) |
| Buttons 1–6 | Program slots |
| TALK + joystick | Move the active window to another desktop |
| ENGINE START | Show the active window on all desktops |
| Lever 1 | Lock the session ↑ / show the desktop ↓ |
| Lever 2 | Enable ↑ / disable ↓ the agent |
| Lever 4 | Microphone on ↑ / off ↓ |

A short on-screen notification confirms each action.

### Program slots

1. Focus the window you want, for example your browser.
2. **Hold** a slot button (HANDLE, CRUISE, FLASH, AUDIO, WIPERS or MAP) for about 0.6 s, then release it. The LED blinks white to confirm.
3. From now on, a **tap** on that button brings the window back, switching desktops if needed.
4. **Tap it again** while that window is in front to put it away. If the tap brought you there and you have not switched to another program since, you go back to the window and desktop you came from. Otherwise the window is minimized. Other windows and dialogs of the same program do not count as switching away. Set `slotTapHides` to `false` to turn this off.

Slots survive restarts, because they are saved in `%APPDATA%\CB1Agent\slots.json`. If the original window is gone, the agent picks another window of the same program. If the program is not running at all, the agent launches it.

### Moving windows between desktops

Hold **TALK** and push the joystick:

- ↖ ↗ ↙ ↘ send the active window to desktop 1, 2, 3 or 4.
- ← → send it to the neighbouring desktop.

You stay where you are and only the window moves. TALK is a latching button, so a quick tap works too: after a tap, the next joystick move within 3 seconds moves the window.

**ENGINE START** toggles "show this window on all desktops", which is handy for chat or music apps.

### Games

The agent pauses itself while a game is running. While paused, the LED turns red and button presses are ignored. The agent treats a program as a game in any of these cases:

- It runs from a known launcher folder (Steam, Epic, GOG, Xbox, Riot, EA or Ubisoft).
- Its executable is listed in `gameExes`.
- Any application is in exclusive full-screen (Direct3D) mode.

To use the box during a game anyway, flip **lever 2 up**. The agent then ignores that game until it closes. To stop a program from counting as a game, add part of its path to `gameExcludes`.

### Tray menu

Right-click the tray icon to:

- See the current state.
- Enable or disable the agent.
- Choose which audio outputs the ABS knob cycles through (**Audio outputs in rotation**). Untick the outputs you never use. New devices join the rotation automatically. The choice is saved by device in `%APPDATA%\CB1Agent\audio.json`, so two outputs with the same name can be told apart.
- Choose which speakers to keep awake (**Keep speakers awake**). Ticked outputs get a 5-second inaudible 20 Hz tone every few minutes, so speakers that switch themselves off after a silence stay on. It works even if the output is not the default one, and while the agent is disabled or paused. When you switch to one of them with the ABS knob, its name shows a ⏰. The choice is saved in `%APPDATA%\CB1Agent\keepalive.json`.
- Choose how the microphone is muted (**Microphone mute method**). **System mute** sets the Windows mute flag, so apps see the microphone as muted; some (Google Meet) then show a "muted by system" alert. **Volume to 0%** saves the microphone level and sets it to 0% instead, so those alerts do not appear; unmuting restores the saved level. Switching methods keeps the microphone muted or unmuted and never leaves it at 0% unless it is muted with the volume method. The choice and the saved levels are kept in `%APPDATA%\CB1Agent\mic.json`.
- Reload or open `config.json`.
- Open the data folder, which holds the slots and the log.
- Exit.

## Configuration

The agent reads `config.json` from its install folder, `%LOCALAPPDATA%\CB1Agent\app\config.json`. Edit it, then choose **Reload configuration** from the tray menu. The file accepts comments.

| Key | Meaning |
|---|---|
| `holdMs` | How long a slot button must be held to pin (default 600 ms). |
| `bindings` | Control → action map, described below. |
| `desktopColors` | LED color per desktop as `#RRGGBB`. Desktops beyond the list are white. |
| `gameColor`, `disabledColor`, `pinBlinkColor` | LED colors for those states. `#000000` turns the LED off. |
| `slotTapHides` | A tap on a slot whose window is in front hides it, or takes you back to where you were (see [Program slots](#program-slots)). |
| `slotLaunchIfMissing` | Launch a slot's program if none of its windows is open. |
| `createMissingDesktops` | Create desktops on demand for `desktop.goto:N` and `window.moveTo:N`. |
| `showOsd` | Show on-screen notifications. |
| `audioExclude` | Outputs always skipped when cycling, matched by part of the device name. It adds to the tray menu's **Audio outputs in rotation**, which is usually easier. |
| `keepAliveMinutes` | Minutes between the tones that keep speakers awake (default 5; 0 = off). Choose the speakers in the [tray menu](#tray-menu). |
| `keepAliveLevelDb` | Level of that tone (default -30 dB). Raise it, e.g. to -20, if the speaker still switches off. |
| `keepAliveIdleMinutes` | Stop the tones after this long without keyboard or mouse input, so they cannot keep the PC from sleeping (default 60; 0 = never stop). |
| `gameFolders`, `gameExes`, `gameExcludes` | Game detection rules, described in [Games](#games). |

### Controls

| Control | Meaning |
|---|---|
| `btn1` … `btn26` | Buttons. The yellow numbers in the drawing above (and [docs/protocol.md](docs/protocol.md)) show which physical control each number is. |
| `hat1` … `hat8` | Joystick directions: 1 is up, then clockwise. `hat2` is up-right and `hat8` is up-left. |

### Actions

| Action | Effect |
|---|---|
| `audio.output.next` / `audio.output.prev` | Make the next/previous output the default device for all roles. |
| `audio.mute.toggle` | Mute or unmute the default output. |
| `mic.mute.toggle`, `mic.on`, `mic.off` | Control the default microphones (console and communications roles), with the mute method chosen in the tray menu. The notification shows the method and the real microphone volume, e.g. "Microphone on (volume method: 80%)". |
| `window.next` / `window.prev` | Cycle through windows on the current desktop. |
| `desktop.next` / `desktop.prev` | Switch desktop; wraps around at the ends. |
| `desktop.goto:N` | Go to desktop N, counting from 1. |
| `slot:N` | Program slot N: hold to pin, tap to go, tap again to go back or hide. |
| `modifier.move` | While active, joystick desktop actions move the active window instead. |
| `window.moveTo:N`, `window.moveNext`, `window.movePrev` | Move the active window to another desktop. |
| `window.pinAll.toggle` | Show the active window on all desktops, or only on this one. |
| `session.lock` | Lock the workstation (Win+L). |
| `desktop.showToggle` | Show or hide the desktop (Win+D). |
| `agent.enable` / `agent.disable` | Turn the agent on or off. `agent.enable` works even while paused for a game. |
| `camera.next`, `camera.prev`, `camera.on`, `camera.off` | Reserved for the planned camera feature. They currently only show a notice. |

## Troubleshooting

- **Log:** `%APPDATA%\CB1Agent\agent.log`. It records detection of the device, slot pins, detected games and any failed action.
- **Self-test:** run `CB1Agent.exe --selftest` from the install folder. The agent writes `selftest.txt` next to the executable. The self-test is read-only: it checks the configuration, audio devices, virtual desktop interfaces and game detection without touching the device.
- **The LED does not change:** unplug and replug the CB1. The agent reopens the device when it sees it again.
- **Two outputs share a name** (for example, two monitors of the same model): the tray menu shows the end of each device id next to the name, so you can untick one of them.

## Limitations

- **Windows 11 is not supported yet.** The virtual desktop COM interface GUIDs change between Windows releases. Audio, slots and game detection should work on Windows 11, but desktop switching and moving windows will fail.
- **Cameras are not implemented.** Windows 10 has no API for virtual cameras, so this needs either OBS Virtual Camera with obs-websocket, or a small elevated service that enables and disables camera devices.
- **Levers 2–4 only send pulses.** The agent cannot read their position at startup. Lever 1 springs back to the centre, so it has no position to read.
- The agent runs in the user session as a tray application, not as a Windows service. Services cannot see the desktop, windows or the per-user audio defaults.

## Development

```text
.github/workflows/    Release automation
src/CB1Agent/         The agent (C# / .NET 8, WinForms for the tray and the message loop)
  Agent.cs            Input handling, action dispatch, LED state, tray menu
  Cb1Device.cs        Raw Input reader and LED writer for the CB1
  Audio.cs            Core Audio + IPolicyConfig (default output, mute)
  AudioRotation.cs    Outputs left out of the rotation from the tray menu (audio.json)
  KeepAlive.cs        Inaudible tone that keeps speakers from switching off
  KeepAliveOutputs.cs Outputs chosen for that tone (keepalive.json)
  OutputMenu.cs       Tray submenu with the audio outputs as check boxes
  MicMute.cs          Microphone mute by flag or by volume 0% (mic.json)
  VirtualDesktops.cs  Windows 10 virtual desktop COM interop
  WindowUtil.cs       Window enumeration and activation
  Slots.cs            Program slots (slots.json)
  GameDetector.cs     Game detection
  Osd.cs              On-screen notifications
  Config.cs, Log.cs, Native.cs, Program.cs
tools/
  install-agent.ps1   Install (from a release zip or by building), auto-start, uninstall
  cb1-monitor.ps1     Live dump of everything the CB1 sends
  cb1-led-test.ps1    Write a color to the CB1 LED
  mapper/             Web UI to map buttons to their position on the drawing
    cb1.svg           Technical drawing of the CB1 with HID button numbers
  cb1-map.json        Button positions produced by the mapper
docs/
  protocol.md         Reverse-engineered USB protocol
  control-mapping.md  Default layout
```

To build, run `dotnet build -c Release` in `src/CB1Agent`.

### Releases

Pushing a version tag builds and publishes a release automatically through GitHub Actions (`.github/workflows/release.yml`). The workflow checks the code style, builds a single self-contained `CB1Agent.exe`, and attaches a zip with the agent, `config.json`, `install.ps1`, the README and the license.

```bash
# After updating <Version> in src/CB1Agent/CB1Agent.csproj:
git tag -a v0.13 -m "CB1 Agent 0.13"
git push origin v0.13
```

Code follows the [Google C# style guide](https://google.github.io/styleguide/csharp-style.html), and the rules are encoded in `.editorconfig`. To check formatting, run `dotnet format --verify-no-changes`.

### Tools

To explore the device, use the tools in `tools/`:

- **`cb1-monitor.ps1`** prints every button, hat, key and raw report the CB1 sends. Usage: `powershell -ExecutionPolicy Bypass -File tools\cb1-monitor.ps1 -Seconds 120`.
- **`mapper/server.ps1`** opens a web page where you press a control and then click where it is on the drawing of the box (`tools/mapper/cb1.svg`).
- **`cb1-led-test.ps1 -Rgb FF8000`** sets the LED color directly.

These tools can run alongside the agent. Note that the agent resets the LED to the desktop color whenever the desktop or state changes, which overwrites any color set by the LED test.

## Acknowledgements

The Windows 10 virtual desktop interfaces and `IPolicyConfig` are undocumented. Their GUIDs and method layouts come from the community's public reverse-engineering work, for example [MScholtes/VirtualDesktop](https://github.com/MScholtes/VirtualDesktop). The CB1 protocol notes are original work; see [docs/protocol.md](docs/protocol.md).

## License

[MIT](LICENSE).

This project is not affiliated with or endorsed by PXN. "PXN" and "CB1" are used only to identify the hardware this software works with. The drawing in `tools/mapper/cb1.svg` is an original illustration.
