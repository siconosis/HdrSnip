# HdrSnip

A small Windows 11 screenshot tool for HDR monitors. It reads the raw HDR desktop image and converts it
using each monitor's own SDR brightness level, so normal content keeps its true colors.

## Build and run

No installs needed: the script uses the C# compiler and WPF that ship with Windows.

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

```powershell
.\HdrSnip.exe
```

It runs in the system tray.

## Features

- Region, window, full-screen and repeat-last capture, with a 3/5/10 second delay
- Markup on the frozen screen: pen, highlighter, line, arrow, box, text, numbered steps, pixelate, black out
- Select, move, resize and recolor marks; undo and redo
- Magnifier and adjustable selection
- Pin a snip on top of other windows
- Settings: hotkeys, save folder and file name, PNG or JPG, dark or light theme

## Keys

| Keys | Action |
|---|---|
| Ctrl+Alt+S | Snip a region |
| Ctrl+Alt+R | Repeat the last region |
| Enter | Copy and finish |
| Ctrl+S / Ctrl+P | Save / pin |
| V P H L A B T N X K | Select, pen, highlighter, line, arrow, box, text, step, pixelate, black out |
| Scroll wheel | Change size |
| Shift | Straight lines |

## Testing

`HdrSnip.exe --selftest <folder> [color|ui|live]` writes a report to the folder. `color` and `live` briefly show windows on every monitor.

Normal (SDR) colors were verified on two HDR monitors. HDR video and games have not been tested on screen.
