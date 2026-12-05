# Default control mapping

This is the mapping shipped in `src/CB1Agent/config.json`. Every entry can be changed in that file; see the README for the action reference.

| Control | Physical | Action |
|---|---|---|
| ABS knob ⟲ / ⟳ | btn21 / btn22 | Previous / next audio output |
| ABS knob press | btn25 | Mute / unmute the audio output |
| TC knob ⟲ / ⟳ | btn23 / btn24 | Previous / next camera *(not implemented yet)* |
| TC knob press | btn26 | Mute / unmute the microphone |
| Joystick ↑ / ↓ | hat1 / hat5 | Previous / next window on this desktop |
| Joystick ← / → | hat7 / hat3 | Previous / next virtual desktop |
| Joystick ↖ ↗ ↙ ↘ | hat8 / hat2 / hat6 / hat4 | Go to desktop 1 / 2 / 3 / 4 |
| HANDLE, CRUISE, FLASH, AUDIO, WIPERS, MAP | btn1–btn6 | Program slots 1–6: **hold** to pin the active window, **tap** to go to it, **tap again** to return to where you were (or hide it) |
| TALK | btn8 | Move modifier: hold it (or tap it and act within 3 s), then push the joystick ← → ↖ ↗ ↙ ↘ to **move the active window** to that desktop |
| ENGINE START | btn11 | Toggle "show the active window on all desktops" |
| Lever 1 ↑ | btn13 | Lock the session (Win+L) |
| Lever 1 ↓ | btn14 | Show / hide the desktop (Win+D) |
| Lever 2 ↑ / ↓ | btn15 / btn16 | Enable / disable the agent |
| Lever 3 ↑ / ↓ | btn17 / btn18 | Camera on / off *(not implemented yet)* |
| Lever 4 ↑ / ↓ | btn19 / btn20 | Microphone on / off |
| LIGHT, ESC, ENTER, covered lever | btn7, btn9, btn10, btn12 | Unassigned |

Notes:

- Lever 1 is momentary and springs back to the centre, so each push up or down is a single action.
- Levers 2–4 only send a pulse when they move, so the agent cannot know their position at startup. For example, if lever 4 is down but you unmuted the microphone with the TC knob, the microphone stays unmuted until the lever moves again.
- ESC and ENTER also type the Esc and Enter keys. The CB1 does this in hardware, so binding them would trigger both.
- HANDLE + ABS/TC knob is reserved for the CB1's own lighting controls.

## LED colors

| State | Color |
|---|---|
| Desktop 1 / 2 / 3 / 4 | Blue / green / magenta / orange |
| Further desktops | White |
| Game running (agent paused) | Red |
| Agent disabled | Off |
| Window pinned to a slot | Two white blinks |
