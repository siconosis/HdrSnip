<div align="center">

# 📸 HdrSnip

**Screenshots with true colors, even on HDR monitors.**

![Windows 11](https://img.shields.io/badge/Windows-11-0078D4?logo=windows11&logoColor=white)
![C# and WPF](https://img.shields.io/badge/C%23-WPF-512BD4)
![No installs needed](https://img.shields.io/badge/installs-none-2EA44F)
[![MIT license](https://img.shields.io/badge/license-MIT-yellow)](LICENSE)

<img src="docs/snip.png" alt="A sample snip being marked up with highlighter, box, arrow, text, numbered steps and redaction" width="820">

</div>

## 🤔 Why

On an HDR desktop, Windows shows normal content brighter than standard. A screenshot that does not undo
this comes out washed out. HdrSnip reads the raw HDR desktop image and converts it using **each monitor's
own SDR brightness level**.

## ⬇️ Download

**[Download HdrSnip 1.0](https://github.com/siconosis/HdrSnip/releases/latest)**: get the zip, extract it and open `HdrSnip.exe`. The app is not code-signed, so Windows may warn you. If you trust it, click **More info > Run anyway**.

## 🛠️ Build it yourself

No installs needed: the build uses the C# compiler and WPF that come with Windows.

```powershell
git clone https://github.com/siconosis/HdrSnip.git
```

```powershell
powershell -ExecutionPolicy Bypass -File HdrSnip\build.ps1
```

```powershell
.\HdrSnip\HdrSnip.exe
```

HdrSnip lives in the system tray. Right-click the icon for settings.

## ✅ First-run system check

The first launch looks at your PC and tells you what to expect. Open it again any time from the tray menu.

<div align="center"><img src="docs/system-check.png" alt="System check showing an HDR monitor, a standard monitor, the hotkey and a Print Screen tip" width="440"></div>

| Your screen | What happens |
|---|---|
| HDR on | Colors are corrected using that monitor's SDR brightness |
| HDR off | Snips work normally; correction starts if you turn HDR on |
| No HDR | Snips work normally; nothing to correct |

## 💡 Example: point out a number in a report

1. Press **Ctrl+Alt+S** and drag around the report.
2. Press **B** and draw a box around the number.
3. Press **A** for an arrow, then **T** to type a note.
4. Press **X** to pixelate a name, or **K** to black out an account number.
5. Press **Enter**. The result is on your clipboard, ready to paste into an email or chat.

Use **black out**, not pixelate, for anything sensitive.

## ✨ Features

| | |
|---|---|
| **Capture** | Region, window, full screen, repeat last region, 3/5/10 second delay |
| **Mark up** | Pen, highlighter, line, arrow, box, text, numbered steps, pixelate, black out |
| **Edit** | Select, move, resize and recolor marks; undo and redo |
| **Precision** | Magnifier with color code, resize handles, arrow-key nudging |
| **Keep handy** | Pin a snip on top of other windows |
| **Settings** | Hotkeys, save folder and file name, PNG or JPG, dark or light theme |

## ⌨️ Keys

| Keys | Action |
|---|---|
| `Ctrl+Alt+S` | Snip a region |
| `Ctrl+Alt+R` | Repeat the last region |
| `Enter` / `Esc` | Copy and finish / cancel |
| `Ctrl+S` / `Ctrl+P` | Save / pin |
| `V` `P` `H` `L` `A` | Select, pen, highlighter, line, arrow |
| `B` `T` `N` `X` `K` | Box, text, numbered step, pixelate, black out |
| Scroll wheel | Change size |
| `Shift` | Straight lines |

## 🧪 Testing

```powershell
.\HdrSnip\HdrSnip.exe --selftest .\report all
```

Parts: `color`, `ui`, `check`, `live`, `docs` (redraws the pictures above), or `all` for color and ui.
`color` and `live` briefly show windows on every monitor.

Normal (SDR) colors were verified on two HDR monitors. The HDR-off and non-HDR cases of the system check
were tested with simulated values. HDR video and games have not been tested on screen.

## 📄 License

[MIT](LICENSE)
