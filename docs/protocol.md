# PXN-CB1 USB protocol notes

These notes were reverse-engineered with `tools/cb1-monitor.ps1` and `tools/mapper/`.
Nothing here comes from vendor documentation.

## Device

USB composite device `VID_36E6 PID_8001`:

| Interface | Usage | Notes |
|---|---|---|
| `MI_00` | HID keyboard (boot, 8 bytes) | Button 9 also sends **Esc** and button 10 also sends **Enter**, in addition to their gamepad buttons. |
| `MI_01 COL01` | Gamepad (Usage Page 1 / Usage 4), 64-byte IN and OUT reports | Report `0x01` carries the input state. Report `0x24` is a vendor lighting report, both IN and OUT. |
| `MI_01 COL02` | Consumer control (media keys), 6 usages | Not used by the agent. |

### Input report `0x01`

- 26 buttons on usage page `0x09`, usages 1–26.
- A hat switch on usage `0x39` of the Generic Desktop page. Values 1–8 run clockwise from up, and 0 means centred.

The agent parses the report with `HidP_GetUsages` and `HidP_GetUsageValue`, so it never relies on raw byte offsets.

## Button map

`tools/mapper/cb1.svg` is a drawing of the box with these numbers. Marker positions are stored in `tools/cb1-map.json`.

| Button | Physical control |
|---|---|
| 1 | HANDLE (red, row 1 left). It is also the on-device lighting "shift" key. |
| 2 | CRUISE (red, row 1 right) |
| 3 | FLASH (orange, row 2 left) |
| 4 | AUDIO (orange, row 2 right) |
| 5 | WIPERS (orange, row 3 left) |
| 6 | MAP (orange, row 3 right) |
| 7 | LIGHT (blue, row 4 left, latching) |
| 8 | TALK (blue, row 4 right, latching) |
| 9 | ESC (small). It also sends the Esc key. |
| 10 | ENTER (small). It also sends the Enter key. |
| 11 | ENGINE START |
| 12 | Lever with safety cover |
| 13 / 14 | Metal toggle lever 1, up / down. Momentary: it springs back to the centre. |
| 15 / 16 | Metal toggle lever 2, up / down |
| 17 / 18 | Metal toggle lever 3, up / down |
| 19 / 20 | Metal toggle lever 4, up / down |
| 21 / 22 | ABS knob, left / right (one pulse per detent) |
| 25 | ABS knob, press |
| 23 / 24 | TC knob, left / right |
| 26 | TC knob, press |
| HAT 1–8 | 8-way joystick: 1 up, 2 up-right, 3 right, 4 down-right, 5 down, 6 down-left, 7 left, 8 up-left |

Toggle levers 2–4 stay where you put them, but they only send a short button pulse when they move. They do not report a held state. Lever 1 is momentary: it springs back to the centre after each push, so it works like two buttons. The drawing marks it with green arrows.

**On-device lighting:** HANDLE + ABS knob changes the color, and HANDLE + TC knob changes the brightness. The agent ignores knob events while HANDLE is held, so these combinations keep working.

## Lighting report `0x24`

Byte indices below count the report ID as byte 0.

| Byte | Meaning |
|---|---|
| 0 | `0x24`, the report ID |
| 1 | `0x20` (length or command; meaning unknown) |
| 2–4 | Current color as R, G, B |
| 5 | Brightness 0–8 (same as byte 40) |
| 6 | `1` while button 9 (ESC) is held |
| 12–36 | Fixed 7-color palette |
| 38 | Palette index 0–6: red, yellow, green, cyan, blue, magenta, white |
| 40 | Brightness 0–8 |
| 41 | `0x08` (possibly the maximum brightness) |
| 42 | `0x0A` (possibly effect or speed; it never changed in captures) |

The device sends this report when it is opened and whenever the lighting changes.

### Setting the color

To change the LED color, open the `MI_01 COL01` interface path and write a 64-byte OUTPUT report `0x24` with `WriteFile`. Reuse the last state report and replace only bytes 2–4 with the new RGB value.

- The device answers with an IN report `0x24` that reflects the new RGB. The palette index in byte 38 stays unchanged.
- `tools/cb1-led-test.ps1` performs exactly this write.
- The agent keeps the last IN report as its template, so the brightness the user chose on the device is preserved.

Still open: whether the device reproduces arbitrary RGB values exactly or snaps them to the palette, and whether writing bytes 5 and 40 changes the brightness.
