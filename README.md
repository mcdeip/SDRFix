# SDRFix

**Correct gamma for SDR content in Windows HDR mode, at every SDR brightness level.**

When HDR is on, Windows makes SDR apps, the desktop, videos and games look washed out: blacks
turn gray and shadows lose depth. SDRFix is a small tray app that fixes this. It gives Windows
a matching gamma-correction profile for every position of the *SDR content brightness* slider
and switches between them for you. It also takes [screenshots](#screenshots) that come out
right with HDR on.

<p align="center"><img src="docs/images/slider.png" width="360" alt="The SDRFix slider: SDR content brightness at 30 (200 nits), gamma 2.2 selected, HDR content profile off"></p>

**[Download SDRFix.exe](https://github.com/mcdeip/SDRFix/releases/latest/download/SDRFix.exe)**.
It's a single portable file with no installer and needs no admin rights.

---

## Why SDR looks wrong in HDR mode

In HDR mode Windows has to translate every SDR pixel into an absolute brightness. It does that
with the **piecewise sRGB curve**: a short straight line near black, then a 2.4 power curve,
scaled so that white lands on your *SDR content brightness* setting.

Almost all SDR content is made and checked on displays that follow a **pure power curve**:
about gamma 2.2 for PC, web and game content, and gamma 2.4 (BT.1886) for films and TV graded
in a dark room. The two curves agree in the bright half of the range, but they split apart in
the shadows. The straight segment of the sRGB curve makes near-black much brighter than the
content was graded for:

<p align="center"><img src="docs/images/gamma-chart.png" width="820" alt="Line chart of luminance in nits against 8-bit SDR code value 0 to 48 at 200-nit SDR white. Windows' sRGB decode sits well above gamma 2.2 and 2.4 in the shadows: at code 13 it is 0.80 nits versus 0.29 for gamma 2.2."></p>

| SDR code value | Windows (sRGB) | Gamma 2.2 | Gamma 2.4 | Windows vs 2.2 |
|---:|---:|---:|---:|---:|
| 5 (2%) | 0.30 nits | 0.035 nits | 0.016 nits | 8.7× brighter |
| 13 (5%) | 0.80 nits | 0.29 nits | 0.16 nits | 2.8× brighter |
| 26 (10%) | 2.07 nits | 1.32 nits | 0.83 nits | 1.6× brighter |
| 51 (20%) | 6.6 nits | 5.8 nits | 4.2 nits | 1.1× brighter |
| 128 (50%) | 43 nits | 44 nits | 38 nits | about the same |
| 255 (100%) | 200 nits | 200 nits | 200 nits | the same |

*Values at 200-nit SDR white (slider at 30). The ratios are the same at every brightness level.*

On an OLED or a mini-LED display with deep blacks, this raised floor is easy to see. Dark
scenes look foggy, letterboxing looks gray, and dark UI themes lose contrast.

## How SDRFix fixes it

Windows supports a special kind of color profile for HDR mode: an ICC profile with a Microsoft
**MHC2** tag. This tag holds a lookup table that Windows' display pipeline applies to the whole
screen. SDRFix uses it to turn Windows' sRGB decode back into a pure power curve:

- **One profile per slider step.** The right correction depends on where SDR white sits. A
  curve built for 200 nits is the wrong shape at 300 nits. Setup creates a profile for every
  step from 0 to 100 (80 to 480 nits), for both gamma 2.2 and gamma 2.4.
- **Switched automatically.** Whenever the brightness changes, from the slider, a shortcut or
  the tray menu, SDRFix sets Windows' SDR brightness *and* makes the matching profile the
  display's default. They never get out of step.
- **Only the range below SDR white changes.** The correction is strongest near black, fades out
  smoothly towards SDR white, and leaves everything brighter than SDR white unchanged. Windows
  applies it to everything on screen, so the shadows of HDR games and films get it too. One
  shortcut switches to a plain [HDR content profile](#hdr-content-profile) for those.
- **The proven curve.** The lookup tables match the "Pure Power" profiles from
  [ColorControl](https://github.com/Maassoft/ColorControl) value for value. All 1024 entries
  were checked against ColorControl's profiles for the same display. The profiles are also
  tagged with your display's own color primaries, read from its EDID.
- **Nothing runs per frame.** Windows applies the profile in its display pipeline, so it works
  in every app, browser, video player and game (windowed or full-screen). Nothing is injected,
  and there's no performance cost. SDRFix itself only wakes up when you change something.

## Compared with other fixes

There are two common system-wide fixes. One is a **single gamma profile** installed once: a
generic download such as
[win11hdr-srgb-to-gamma2.2-icm](https://github.com/dylanraga/win11hdr-srgb-to-gamma2.2-icm),
or one made for your display with ColorControl. The other is a **DWM hook** such as
[dwm_lut](https://github.com/ledoge/dwm_lut), which injects into `dwm.exe` and runs a 3D LUT
over the desktop.

| | SDRFix | Single gamma profile | DWM hook with a 3D LUT |
|---|---|---|---|
| **How it's applied** | Windows' own MHC2 color profiles | Windows' own MHC2 color profiles | Code injected into `dwm.exe`, hooking its rendering |
| **Matches your SDR brightness** | Every slider step from 0 to 100, switched automatically | Right at one level. The generic set covers 100, 200, 300 and 400 nits, so you pick the closest and swap it when you move the slider. | Right at the level the LUT was built for. Build and load a new LUT when you change it. |
| **HDR games and video** | Shadows below SDR white are corrected too. One shortcut switches to a plain HDR profile and back. | Shadows below SDR white are corrected too. Switch profiles by hand in Color Management. | The LUT runs on the final output, so HDR content goes through it too. Disable it by hand. |
| **Gamma** | 2.2 or 2.4, switch any time | Whatever the profile was made for (the generic set is 2.2) | Whatever the LUT was made for |
| **Performance** | No cost. Windows applies the profile in its display pipeline. | No cost (same mechanism) | Turns off DirectFlip and MPO on that monitor so every window goes through DWM. Exclusive full-screen games aren't covered. |
| **Windows updates** | Uses documented Windows features | Uses documented Windows features | The hook depends on DWM internals. The original tool stopped working with Windows 11 22H2 and now lives on in a fork. |
| **Color calibration** | Optional. With a colorimeter, it [corrects](#calibration) white, grayscale and the primary colors. | No. It corrects gamma only. | Yes. A measured 3D LUT can also correct single colors anywhere in between. |

SDRFix uses the same mechanism as a single gamma profile. Nothing is patched or injected, and
there's no performance cost. What it fixes is that mechanism's weakness: a single profile is
only right at one brightness level, and switching profiles by hand is a chore. It also makes the
profiles for your display, using its primaries and peak brightness, rather than generic ones. It can
build a [measured calibration](#calibration) into them too. A 3D LUT can still correct more, since it
can treat every mix of colors separately.

---

## Features

### Brightness slider

Left-click the tray icon to open the slider. It works like Windows' own *SDR content brightness*
slider, but it shows the resulting SDR white level in nits and snaps to steps of 5, one per
profile. Brightness follows the slider live while you drag, and the matching profile is applied
as soon as you let go.

- **Mouse wheel** or **arrow keys**: one step. **Page Up / Page Down**: five steps. **Home / End**:
  0 or 100.
- **Enter** applies and closes. **Esc** closes.
- The status line confirms which profile is active. If something else changed the brightness, for
  example Windows Settings set an in-between value like 33, the status line says so. Click it to
  snap back to a matching step.

### Gamma 2.2 or 2.4

Choose the curve in the slider, press **G** while the slider is open, or use **Gamma** in the
tray menu. Use **2.2** for most PC content and a lit room, and **2.4** for films in a dark room.
Both sets are created by setup, so switching is instant. With [several displays](#several-displays),
each one keeps its own choice.

If you never switch, hide the toggle with *Gamma → Show toggle in slider* in the tray menu:

<p align="center"><img src="docs/images/slider-no-gamma.png" width="360" alt="The slider without the gamma row"></p>

### HDR content profile

The gamma profiles change everything below SDR white, HDR content included, so an HDR game's
shadows would come out darker than they were graded. At 200-nit SDR white with gamma 2.2, a
0.80-nit shadow is shown at about 0.29 nits. Mid-tones move by 1–2%, and nothing at or above
200 nits changes. For HDR games and HDR video you don't want that. Turn on **HDR content** in
the slider (or press **Space** in the slider, or use the shortcut) to switch to a plain HDR
profile with no gamma curve. It only declares your display's brightness range, from 0 to the
peak you entered in setup. The brightness slider still works while it's on. Turn it off again
to go back to the gamma profile for the current step.

<p align="center"><img src="docs/images/slider-hdr.png" width="360" alt="The slider with the HDR content profile on"></p>

Windows reports this peak to HDR games and apps as the display's maximum brightness, just like a
profile from the Windows HDR Calibration app.

### Setup

Setup runs on first launch for your main display, and you can run it again any time from
**Set up gamma profiles…** in the tray menu. With several displays, each one has its own
**Set up gamma profiles…** in its tray submenu. Pick the gamma to start with and enter your
display's peak HDR brightness.
Setup then creates all 43 profiles in a second or two: 21 steps × 2 gammas, plus the HDR
profile. Running it again (say, with a different peak) overwrites them in place, and SDRFix
re-applies the active one. It also deletes profiles it made earlier that none of your connected
displays uses any more. Profiles you made yourself are never touched.

<p align="center"><img src="docs/images/setup.png" width="462" alt="SDRFix setup: gamma 2.2 or 2.4, peak brightness 1300 nits, white temperature 6500 K, white balance 100, 100, 100, no calibration yet, display AW3926QW with color primaries from EDID"></p>

For the peak, use your display's real HDR peak, for example from a review, your display's
specifications, or the Windows HDR Calibration app.

### White temperature

White is 6500 K (D65) by default, which nearly all content is made for. Set **White temperature** in
setup to any other from 4000 to 10000 K: lower is warmer, higher is cooler. Grays and colors move with
it, white stays as bright as the slider says, and HDR content gets it too. It's set for each display on
its own.

- **Without a calibration,** SDRFix takes it that the display itself shows 6500 K, so the result is as
  accurate as the display.
- **With one,** you can change the temperature any time without measuring again. Calibrate again at the
  new temperature if you want it exact.

Very warm or cool whites need more of one color than of the others, so the brightest HDR highlights can
come out closer to the display's own white.

### White balance

If one display looks warmer or cooler than the one next to it, set its **White balance** in setup.
The three numbers are how much of the red, green and blue light to keep, in percent. 100, 100, 100
changes nothing.

- **White looks too warm:** lower red, and green a little less, for example 96, 97, 100.
- **White looks too cool:** lower blue, and green slightly, for example 100, 99, 96.
- **With a colorimeter:** [calibrate](#calibration) both displays instead, and use this for a last
  touch by eye. Different kinds of panels can look slightly different even when a meter says they match.

Keep at least one color at 100, or the picture only gets darker. The correction comes after the
gamma curve, so the tint is the same from black to white, and it's part of the HDR content profile
too.

A white balance belongs to one display, even when you have two of the same model: that display gets
its own 43 profiles, and the ones its model shares stay for as long as another display uses them.
Setup opens on the display it's setting up, so you can tell them apart. Set it back to 100, 100, 100
to return to the shared ones.

### Calibration

With a colorimeter, such as an i1Display Pro, SDRFix can measure a display and correct its white to
6500 K, or to the [white temperature](#white-temperature) you set, its grays to the brightness and tint
they should have, and its red, green and blue. This is optional.

<p align="center"><img src="docs/images/calibrate.png" width="462" alt="SDRFix calibration: choose the measuring tool, spotread.exe from ArgyllCMS, and optionally a screen type file for the panel, then Start"></p>

1. Download [ArgyllCMS](https://www.argyllcms.com/downloadwin.html) and unpack it anywhere. It's free,
   it's a separate project, and SDRFix uses its `spotread.exe` to read the meter.
2. If you can, get a **screen type file** for your display. Colorimeters are tuned for certain kinds of
   panels, and without one the white of an OLED can be visibly off. The
   [Colorimeter Corrections Database](https://colorimetercorrections.displaycal.net/) has many. Use a
   `.ccss` file with an i1Display Pro or one of its relatives.
3. Have the display on for half an hour, dim the room, and pick the picture mode you use.
4. In setup, enter the peak brightness, choose **Calibrate…**, and pick the two files. Then press
   **Start**, put the meter flat on the square and press **Space**.
5. After about 4 minutes you see the error before and after. Choose **Use it**, then **Create
   profiles**. That's what saves the calibration, so SDRFix asks first if you're about to close setup
   without it.

**One calibration covers every brightness step, and HDR.** In HDR mode Windows tells a display exactly
how many nits to show, whatever the slider is set to. So SDRFix measures how the display handles each
amount of light, from 0.5 to 460 nits or 95% of the peak, and builds the correction into all 43
profiles. Grays brighter than the display can manage are left to the display, and so are colors purer
than its panel can show. The color correction is only kept if measuring again shows that it helps.

**It can fix EOTF tracking too.** Some HDR monitors, often only in certain picture modes, don't show the
brightness Windows asks for: grays come out too bright or too dark, mostly in the shadows. Since grays are
measured and corrected by brightness as well as tint, a calibration fixes that for SDR and HDR content
alike, within the range above. On one QD-OLED monitor in its *HDR Peak 400* mode, a 1-nit gray came out
48% too bright before and within 1% after. What it can't fix is dimming: OLEDs lower their brightness
when a large part of the screen is bright, and no color profile can prevent that.

The readings of the last calibration are saved as `SDRFix calibration <display>.txt` in your temporary
files folder (`%TEMP%`), in case a result looks wrong.

While it measures, the display is set to 480 nits with a temporary profile, and SDRFix's shortcuts are
off. Everything is put back at the end, or when you press **Esc**. Like a white balance, a calibration
belongs to one display and gives it its own profiles. Running setup again keeps it, until you choose
**Remove**. OLEDs shift as they age, so repeat it once or twice a year. Repeat it too if you change the
display's picture mode.

### Several displays

When more than one display has HDR on, the slider has a section for each, with the main display
first. Each display has its own brightness, gamma and HDR content profile, and its own profiles
from setup with its own peak. A display with HDR off gets no slider and is left alone. SDRFix
notices when displays are connected or unplugged, or when HDR is turned on or off.

<p align="center"><img src="docs/images/slider-two.png" width="360" alt="The slider with two displays: DELL AW3225QF at 30 (200 nits, gamma 2.2) and LG TV SSCR2 at 15 (140 nits, gamma 2.4), with Link displays on"></p>

- **Link displays** moves the sliders together, and it's on by default. Each display keeps its own
  level: dragging one from 30 to 40 moves another from 15 to 25. A display that reaches 0 or 100
  stops there. Press **L** in the slider, or use **Link displays** in the tray menu, to turn it
  off and set each display on its own.
- **Brightness shortcuts** move every display while they're linked. Unlinked, they change only
  the display with the active window, and the indicator shows up on that display.
- **The HDR content shortcut** always switches the display with the active window, since that's
  where the HDR game or video is.
- In the slider, the mouse wheel and the keys (**G** and **Space** too) act on the display
  under the pointer.

### Keyboard shortcuts

Change SDR brightness from inside a full-screen game without alt-tabbing. These shortcuts work
in any app:

| Action | Default |
|---|---|
| Brightness down | `Alt` + `Shift` + `F1` |
| Brightness up | `Alt` + `Shift` + `F2` |
| HDR content profile on/off | `Alt` + `Shift` + `F3` |
| [Screenshot](#screenshots) of the active window | `Ctrl` + `Shift` + `2` |
| Screenshot of the whole desktop | `Ctrl` + `Shift` + `3` |
| Screenshot of a region | `Ctrl` + `Shift` + `4` |

With several HDR displays, see [Several displays](#several-displays) for which one they change.
To change them, open **Keyboard shortcuts…** in the tray menu, click a shortcut and press the new
keys. **Backspace** clears a shortcut. Keys that type something (letters, digits, arrows) need at
least one modifier, but function keys and media keys can be used alone. **Step per press** sets
how far each press moves the slider: 5 (one profile step, the default), 10, 15, 20 or 25.

<p align="center"><img src="docs/images/shortcuts.png" width="482" alt="Keyboard shortcuts window with the brightness and screenshot shortcuts, the step-per-press picker and the screenshot folder"></p>

If another app already owns a shortcut, Windows won't give it to SDRFix. The tray menu then shows
*Keyboard shortcuts… (1 unavailable)* and the window tells you which one, so you can pick
another. SDRFix tries again each time you open the tray menu.

Global shortcuts also take priority over apps' own. For example, while SDRFix holds
`Ctrl` + `Shift` + `2`–`4`, Excel's matching number-format shortcuts don't reach Excel.

### On-screen indicator

Shortcut presses show a small indicator at the bottom of the display, like Windows' volume
flyout. It never takes focus and lets clicks pass through, so your game keeps running
undisturbed. Quick repeated presses are combined, so the profile is applied once when you stop.

<p align="center"><img src="docs/images/indicator.png" width="272" alt="Indicator showing SDR brightness 55, 300 nits"></p>

### Screenshots

With HDR on, Windows composes the desktop in 16-bit floating point. In that format 1.0 means
80 nits, and SDR content is scaled up to your SDR white, for example to 2.5 at slider 30. A
screenshot tool has to squeeze this into an ordinary 8-bit image:
- A tool that treats 1.0 as white cuts off everything above 80 nits, so the shot blows out.
- An 8-bit image has no room above SDR white, so HDR highlights clip to flat white, even in
  tools that get SDR content right.

SDRFix reads the 16-bit desktop directly, using DXGI desktop duplication. It divides by SDR white
and re-encodes with the same sRGB curve Windows decoded it with:

- **SDR content comes back pixel-exact.** You get the values the app drew. This was checked
  with a strip of test colors from black to white.
- **HDR content is tone-mapped, not clipped.** If the captured area contains anything brighter
  than SDR white, the highlights roll off smoothly (BT.2390 tone mapping) instead of turning flat
  white. The indicator then says *HDR tone-mapped*.
- **Nothing changes on screen.** SDRFix doesn't switch brightness or profiles to take a shot.
  The gamma profiles aren't part of the capture either: screenshots hold what apps drew, so they
  look right on anyone else's screen.

| Shortcut | Captures |
|---|---|
| `Ctrl` + `Shift` + `2` | The active window (or the display under the pointer, if that's the desktop or taskbar) |
| `Ctrl` + `Shift` + `3` | Every display, as one image |
| `Ctrl` + `Shift` + `4` | A region: drag on the frozen screen. **Esc** or right-click cancels. |

The image goes to the clipboard as both a bitmap and a PNG, ready to paste. It's also saved as
a PNG file, named like `Screenshot 2026-11-04 142233.png`, in `Documents\SDRFix Screenshots`.
To save somewhere else, open **Keyboard shortcuts…** and choose **Change…** next to *Save to*.
**Open screenshot folder** in the tray menu takes you there. The mouse pointer isn't included. These shortcuts work with HDR off too, as ordinary screenshots. Rotated (portrait)
displays aren't supported yet.

<p align="center"><img src="docs/images/region-picker.png" width="640" alt="Region picker: the frozen screen dimmed, with the selected area around the SDRFix slider at full brightness and a 474 × 316 size label"></p>

### Tray menu

Right-click the tray icon:

| Item | What it does |
|---|---|
| **Open slider** | Same as left-clicking the icon |
| **SDR brightness** | Every step with its nits value, for example *30 · 200 nits*. Steps without a profile are marked. |
| **Gamma** | *Show toggle in slider*, plus 2.2 and 2.4 |
| **HDR content profile** | On/off, with its shortcut |
| **Set up gamma profiles…** | Runs setup again |
| ***Display name*** | Shown instead of the four items above when more than one display supports HDR: a submenu per display with its own brightness, gamma, HDR content profile and setup. Displays with HDR off are marked. |
| **Link displays** | Shown with more than one HDR display. Moves the sliders and brightness shortcuts together. |
| **Keyboard shortcuts…** | Changes the shortcuts, the step per press and the screenshot folder |
| **Open screenshot folder** | Opens the folder screenshots are saved to |
| **Display settings…** | Opens Windows' display settings (turn HDR on there) |
| **Start with Windows** | Starts SDRFix when you sign in |
| **Exit** | Quits. The current brightness and profile stay as they are. |

The tray tooltip shows the current state, for example *SDR brightness 30 (200 nits) · gamma 2.2*,
or each display's level when there are several.
SDRFix follows Windows' light or dark theme.

### Works with your own profiles too

If you'd rather make profiles yourself (with ColorControl, for example), SDRFix will use those
for displays where setup hasn't been run. Name each profile after its slider step, like `40.icm`,
or give it a description that starts with the number, like *40 (Pure Power 2.2)*. A profile named
`HDR.icc`, or described as *HDR*, becomes the HDR content profile.

---

## SDR brightness and nits

Windows' *SDR content brightness* slider maps to SDR white as **nits = 80 + 4 × slider**:

| Slider | SDR white | Slider | SDR white | Slider | SDR white |
|---:|---:|---:|---:|---:|---:|
| 0 | 80 nits | 35 | 220 nits | 70 | 360 nits |
| 5 | 100 nits | 40 | 240 nits | 75 | 380 nits |
| 10 | 120 nits | 45 | 260 nits | 80 | 400 nits |
| 15 | 140 nits | 50 | 280 nits | 85 | 420 nits |
| 20 | 160 nits | 55 | 300 nits | 90 | 440 nits |
| 25 | 180 nits | 60 | 320 nits | 95 | 460 nits |
| 30 | 200 nits | 65 | 340 nits | 100 | 480 nits |

## Requirements

- Windows 11 with an HDR display and HDR turned on (*Settings → System → Display → Use HDR*).
  It's developed and tested on Windows 11. Windows 10 is untested.
- .NET Framework 4.x, which is already part of Windows 10 and 11.

The exe isn't code-signed, so SmartScreen may warn the first time you run it. Choose
*More info → Run anyway*, or build it yourself from source (see below).

For the same reason an antivirus, Microsoft Defender included, may flag a new release for a while.
These are guesses from automated checks that distrust small unsigned programs which register
global shortcuts, copy to the clipboard and can start with Windows. SDRFix does all three because
they're its features, and it never connects to the internet. Every release lists the SHA-256 of
its exe so you can check your download, and all of the source is in this repository.

## Files and settings

- **Profiles:** `C:\Windows\System32\spool\drivers\color\SdrBrightness-<display model>-<gamma>-<step>.icm`,
  plus `SdrBrightness-<display model>-HDR.icm`. Profiles are named per display model, so two
  displays of the same model share a set. A display with its own
  [white temperature](#white-temperature), [white balance](#white-balance) or [calibration](#calibration)
  has its own, with `x` and an 8-character ID after the model.
- **Screenshots:** `Documents\SDRFix Screenshots`, unless you choose another folder
- **Settings:** `HKEY_CURRENT_USER\Software\SdrBrightness`
- **Start with Windows:** the `SdrBrightness` value under
  `HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run`

### Uninstalling

1. Untick **Start with Windows** and choose **Exit**.
2. Delete `SDRFix.exe`.
3. Optional: to remove the profiles, open *Color Management* (`colorcpl`), and on the *Devices*
   tab select your display and remove the `SdrBrightness-…` profiles. Then delete the files from
   the folder above and the settings key.

## Building from source

No SDK needed. Windows already ships the C# compiler that SDRFix is built with.

```bat
build.cmd
```

This produces `SDRFix.exe` next to the script. `tools\GammaChart.cs` draws the chart in this
README.

## Troubleshooting

- **A shortcut doesn't work.** Another app may own it. The NVIDIA App overlay, for example, uses
  `Alt` + `F1`, `Alt` + `F2` and others. If another screenshot tool such as ShareX is set to
  `Ctrl` + `Shift` + `2`–`4`, remove those bindings there. Or choose different shortcuts in
  **Keyboard shortcuts…**.
- **"HDR is off".** SDRFix only works in HDR mode. Turn HDR on in **Display settings…**.
- **"Windows is set to 33".** Windows Settings (or another app) set a value between steps. Click
  the status line to snap to the nearest step.
- **"No profile for 35".** There are no profiles for this display and gamma yet. Run
  **Set up gamma profiles…**.
- **Colors look off after changing the peak in setup.** Toggle the **HDR content profile** on and
  off once, so Windows reloads the profile.

## Credits

- The correction curve follows [ColorControl](https://github.com/Maassoft/ColorControl) by
  Maassoft and its "Pure Power" SDR transfer function.
- Meter readings come from [ArgyllCMS](https://www.argyllcms.com/) by Graeme Gill, which you download
  separately.
- MHC2 research by [dantmnf](https://github.com/dantmnf/MHC2), which made HDR-mode calibration
  profiles on Windows practical.

## License

[MIT](LICENSE)
