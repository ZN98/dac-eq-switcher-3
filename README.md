<p align="center">
  <img src="assets/banner.svg" alt="DAC Control" width="720">
</p>

<p align="center">
  Windows control for the TOPPING DX1 II, with EQ profiles, rules, hotkeys and snapshots.
</p>

<p align="center">
  <a href="../../releases/latest"><b>Download</b></a> ·
  <a href="#features">Features</a> ·
  <a href="#getting-started">Getting started</a> ·
  <a href="#building">Building</a>
</p>

![Home](assets/home.png)

DAC Control puts every setting of the DAC in one window and switches the EQ automatically: one profile for headphones, another for speakers, or one for a specific program. It runs from the notification area, needs no installation and works without an account.

## Features

### DAC control
- Volume, output, input, sample rate, bit depth, headphone gain, PCM filter, balance and DAC mute.
- Screen, auto standby, knob and remote control settings.
- Local scenes C1, C2 and C3: recall and save.
- Microphone mute and volume.
- Changes made with the knob or the remote control show immediately.

![DAC settings](assets/dac-settings.png)

### EQ
Two EQ modes are available, one at a time.

| | Equalizer APO | Local PEQ |
|---|---|---|
| Processed by | Windows | The DAC |
| Profiles | Unlimited | 3, stored in the DAC |
| Filters | Unlimited | 10 per channel |
| Filter types | Peak, low and high shelf, low-pass, high-pass, band-pass, notch, all-pass | Peak, low and high shelf, low-pass, high-pass |
| Inputs | USB | USB and optical |
| Sample rate | Any | Up to 192kHz |

Equalizer APO profiles are only applied to the DAC. Both have separate left and right channels, a preamp, import and export, and a graph of the frequency response. Equalizer APO profiles add automatic preamp, tabs, mute and solo.

**Import formats:** Equalizer APO and AutoEq presets, Peace configurations, graphic EQ curves and impulse responses. Local PEQ imports presets that consist of filters and a preamp.

![EAPO profiles](assets/eapo-profiles.png)
![Local PEQ profiles](assets/local-peq.png)

### Rules
Rules change settings automatically when their conditions are met.

- **Conditions:** output, input, local scene, open or full-screen program, time, day, PC idle or locked, sample rate, and any other DAC setting.
- **Actions:** EQ profile, output, volume, gain, filter, microphone, sample rate and most other DAC settings.
- The last change wins. A rule applies its settings when it starts, and anything changed afterwards stays.
- When a rule ends, the previous settings are restored.

![Rules](assets/rules.png)

### Snapshots
A snapshot saves the complete setup under a name: all DAC settings, the EQ mode and profile, the sample rate and the bit depth. Recall it from Home, with a hotkey or from the tray icon menu.

### Hotkeys and tray icon menu
- Hotkeys work in every program. One hotkey can perform several actions, step through a list, or apply a setting only while it is held.
- The tray icon menu is customizable and can contain any of the same actions.

![Hotkeys](assets/hotkeys.png)

### Metering
Home shows a real-time spectrum of the sound that Windows sends to the DAC. Level meters with clipping indication require DAC firmware 16.19 or later.

### Backup
Settings, snapshots, rules, hotkeys, EAPO profiles and Local PEQ profiles can be backed up to a single file and restored on any PC. The Local PEQ profiles can also be restored to how they were before the first change.

## Getting started

1. Download `DacEqSwitcher.exe` from the [latest release](../../releases/latest).
2. For Equalizer APO profiles, install [Equalizer APO](https://sourceforge.net/projects/equalizerapo/) and select the DAC in its Device Selector. Local PEQ does not need it.
3. Open the program. The setup of [version 2](https://github.com/ZN98/dac-eq-switcher) is imported on first start.

The program is not signed, so Windows may show a warning the first time it is opened.

### Requirements
- Windows 10 or 11, 64-bit
- TOPPING DX1 II, connected by USB

The TOPPING DX5 II is also supported, without Local PEQ, but this version has not been tested on one.

### Privacy
The program connects to the internet only to check for updates: its own on GitHub, and DAC firmware on the TOPPING website. Automatic checks can be disabled in App settings. Firmware is never installed by the program.

## Building

```
dotnet build DacEqSwitcher.csproj -c Release
```

| Folder | Contents |
|---|---|
| `src/Dac` | USB communication with the DAC |
| `src/Eq` | EQ profiles, import and frequency response |
| `src/Apo` | Equalizer APO setup |
| `src/Rules`, `src/Hotkeys` | Rules and hotkeys |
| `src/Playback` | EQ in use, profiles, snapshots and Windows audio format |
| `src/Automation` | Applies settings for the interface, rules and hotkeys |
| `src/Presentation` | Connection between the app and its interface |
| `src/App` | Application start, window, tray icon, backup and updates |
| `ui` | Interface, shown with the WebView2 runtime of Windows |
| `test` | Tests with a simulated DAC |

[REBUILD.md](REBUILD.md) describes the structure in detail. Every push is built and tested on Windows by [GitHub Actions](.github/workflows/build.yml). The program file and the settings folder keep the former name of the app, DAC EQ Switcher.

## License

[GPL-3.0-or-later](LICENSE). Third-party components are listed in [NOTICE](NOTICE).

DAC Control is an independent project. It is not affiliated with or endorsed by TOPPING or the Equalizer APO project, and contains no TOPPING software. Use at your own risk.
