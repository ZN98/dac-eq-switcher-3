<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/logo-dark.svg">
  <img src="assets/logo-light.svg" alt="DAC Control" width="460">
</picture>

<br>

**Windows control for the TOPPING DX1 II, with EQ profiles, rules, hotkeys and snapshots.**

[![Release](https://img.shields.io/github/v/release/ZN98/dac-eq-switcher-3?style=flat-square&label=release&color=cc4c28)](https://github.com/ZN98/dac-eq-switcher-3/releases/latest)
[![Build](https://img.shields.io/github/actions/workflow/status/ZN98/dac-eq-switcher-3/build.yml?branch=main&style=flat-square&label=build)](https://github.com/ZN98/dac-eq-switcher-3/actions/workflows/build.yml)
![Windows 10 and 11](https://img.shields.io/badge/Windows-10%20%7C%2011-555?style=flat-square)
[![License: GPL-3.0-or-later](https://img.shields.io/badge/license-GPL--3.0--or--later-555?style=flat-square)](LICENSE)

[**Download**](https://github.com/ZN98/dac-eq-switcher-3/releases/latest) &nbsp;•&nbsp; [Installation](#installation) &nbsp;•&nbsp; [Pages](#pages) &nbsp;•&nbsp; [Compatibility](#compatibility) &nbsp;•&nbsp; [Building](#building-from-source)

<br>

<img src="assets/home.png" alt="Home: volume, input, output, EQ, local scenes and snapshots above a real-time spectrum" width="900">

</div>

<br>

DAC Control puts every setting of the DAC in one window. It switches the EQ and other settings automatically, for example one EQ profile for headphones, another for speakers and a lower volume at night. It is a single file that runs from the notification area.

## Highlights

| Feature | Description |
|:--|:--|
| **[Full DAC control](#dac-settings)** | All DAC settings in one window. |
| **[Two EQ modes](#eq)** | Unlimited profiles with Equalizer APO, or three profiles stored in the DAC. |
| **[Rules](#rules)** | Settings that change with the output, a program, the time and more. |
| **[Hotkeys](#hotkeys)** | Settings changed with the keyboard, from any program. |
| **[Snapshots](#snapshots)** | The complete setup, saved and recalled under one name. |
| **[Metering](#home)** | Real-time spectrum and level meters with clipping indication. |

## Installation

1. Download `DacEqSwitcher.exe` from the [latest release](https://github.com/ZN98/dac-eq-switcher-3/releases/latest) and open it. There is no installer.
2. Select an EQ mode in App settings:
   - **Local PEQ** works without other software.
   - **Equalizer APO** requires [Equalizer APO](https://sourceforge.net/projects/equalizerapo/). Select the DAC in its Device Selector during installation.

> [!NOTE]
> The program is not signed, so Windows may show a warning the first time it is opened.

Updates are installed from App settings. The setup of [version 2](https://github.com/ZN98/dac-eq-switcher) is imported on first start.

## Pages

[Home](#home) &nbsp;•&nbsp; [Snapshots](#snapshots) &nbsp;•&nbsp; [DAC settings](#dac-settings) &nbsp;•&nbsp; [EAPO profiles](#eapo-profiles) &nbsp;•&nbsp; [Local PEQ profiles](#local-peq-profiles) &nbsp;•&nbsp; [Rules](#rules) &nbsp;•&nbsp; [Hotkeys](#hotkeys) &nbsp;•&nbsp; [App settings](#app-settings) &nbsp;•&nbsp; [Tray icon menu](#tray-icon-menu)

### Home

The controls for daily use, pictured at the top of this page.

| Control | Function |
|:--|:--|
| Volume | Dial for line out / headphones or optical. Both volumes can be linked. |
| Power, DAC mute | Standby and mute. |
| Input, output | USB or optical, and any combination of line out, headphones and optical. |
| Sample rate | Sample rate and bit depth of the DAC in Windows. |
| EQ, GAIN, microphone | EQ on or off, high headphone gain and microphone mute. |
| C1, C2, C3 | Recalls a local scene stored in the DAC. |
| Snapshots | Saves and recalls the complete setup. |
| Profile | Selects the EQ profile, and shows which rule has set it. |
| Graph | Frequency response of the active EQ over a real-time spectrum. |
| Level meters | Left and right level with clipping indication. Requires DAC firmware 16.19 or later. |

Changes made with the knob or the remote control show immediately.

### Snapshots

<img src="assets/snapshots.png" alt="The Snapshots menu on Home" width="420" align="right">

A snapshot saves the complete setup under a name: all DAC settings, the EQ mode and profile, the sample rate and the bit depth.

It can be recalled from Home, with a hotkey or from the tray icon menu.

A local scene is stored in the DAC and only contains the input, output and volume. A snapshot is stored by the app and contains everything.

<br clear="right">

### DAC settings

<p align="center"><img src="assets/dac-settings.png" alt="DAC settings" width="900"></p>

| Group | Settings |
|:--|:--|
| **Local scenes** | Save the input, output and volume to C1, C2 or C3. |
| **Input** | Input, optical input mode. |
| **Output** | Output, headphone gain, PCM filter, Local PEQ profile, Local PEQ output routing. |
| **Volume** | Line out / headphones volume, optical volume, linked volumes, volume to control, balance of each, line out / optical fixed 0dB. |
| **Screen and power** | Screen brightness, information shown, screen off after, auto standby. |
| **Remote** | Remote control, ◀ ▶ keys, mute key. |
| **Knob** | Single press, double press, options to cycle through. |
| **Microphone** | Microphone volume. |

An (i) beside each setting explains it, and states when it is available.

### EQ

The EQ is applied in Windows by Equalizer APO, or in the DAC by Local PEQ. Only one is active at a time.

| | Equalizer APO | Local PEQ |
|:--|:--|:--|
| **Processed by** | Windows | The DAC |
| **Profiles** | Unlimited | 3, stored in the DAC |
| **Filters** | Unlimited | 10 per channel |
| **Filter types** | Peak, low shelf, high shelf, low-pass, high-pass, band-pass, notch, all-pass | Peak, low shelf, high shelf, low-pass, high-pass |
| **Inputs** | USB | USB and optical |
| **Sample rate** | Any | Up to 192kHz |
| **Import** | Equalizer APO and AutoEq presets, Peace configurations, graphic EQ curves, impulse responses | Presets that consist of filters and a preamp |

### EAPO profiles

<p align="center"><img src="assets/eapo-profiles.png" alt="An EAPO profile with five filters" width="900"></p>

- **Filters:** frequency, gain, Q and type of each filter. Mute or solo one to hear what it does.
- **Channels:** filters for both channels, left or right, each with its own preamp. Left and right can be swapped.
- **Tabs:** divide the filters of a profile into groups, such as a correction and a preference.
- **Automatic preamp:** sets the preamp so that the profile does not clip.
- **Profiles:** create, rename, duplicate, import, export and delete. Deleted profiles go to the Recycle Bin.

Profiles are only applied to the DAC, not to other devices with Equalizer APO.

### Local PEQ profiles

<p align="center"><img src="assets/local-peq.png" alt="A Local PEQ profile with six filters on a graph" width="900"></p>

- **Graph:** drag the filters on the frequency response, or type exact values below it.
- **Channels:** both channels together, or left and right separately, with a preamp.
- **Stored in the DAC:** every change is written to the DAC and read back for verification. It also applies without the app or a PC.
- **Profiles:** rename, import, export and reset. "Restore original" brings back a profile as it was before the first change.

### Rules

A rule changes settings while its conditions are met.

<p align="center"><img src="assets/rules.png" alt="The list of rules, with one active" width="900"></p>

<p align="center"><img src="assets/rule-editor.png" alt="The rule editor: conditions on the left, actions on the right" width="900"></p>

| Conditions | Actions |
|:--|:--|
| Output, input, local scene | EQ profile |
| Program open or in front, full-screen program | Input, output, headphone gain, PCM filter |
| Time, day | Volume, balance, DAC mute, fixed 0dB |
| PC locked, PC not used or playing | Microphone volume and mute |
| Sample rate | Sample rate, notification |
| Any other DAC setting | Screen, power, remote control and knob |

- **The last change wins.** A rule applies its settings when it starts. Anything changed afterwards stays.
- **Previous settings are restored** when the rule ends. This can be disabled for each rule.
- **Order sets priority.** If two active rules set the same thing, the higher one applies.
- **Conflicts are prevented.** Two rules that would keep undoing each other cannot be saved.

### Hotkeys

Hotkeys work in every program. One hotkey can perform several actions.

<p align="center"><img src="assets/hotkeys.png" alt="The list of hotkeys" width="900"></p>

<p align="center"><img src="assets/hotkey-editor.png" alt="The hotkey editor: keys on the left, actions on the right" width="900"></p>

| Type of setting | What a hotkey can do |
|:--|:--|
| **On or off**, such as DAC mute | Toggle, enable, disable, on or off while held |
| **One of a list**, such as EAPO profile | Set to, next, previous, while held |
| **A level**, such as volume | Set to, increase, decrease, while held |
| **Snapshot** | Recall |

### App settings

<p align="center"><img src="assets/app-settings.png" alt="App settings" width="900"></p>

| Group | Functions |
|:--|:--|
| **General** | Start with Windows, automatic update checks, tray icon menu. |
| **EQ** | EQ mode, Equalizer APO status and Device Selector. Equalizer APO can be restored automatically if Windows removes it from the DAC. |
| **DAC** | Firmware version and notice of new firmware. Reset DAC. |
| **Backup and reset** | One file with the settings, snapshots, rules, hotkeys, EAPO profiles and Local PEQ profiles. |
| **Notifications** | Rules, hotkeys, Equalizer APO problems and updates. |
| **About** | Project page, log and licenses. |

### Tray icon menu

<p align="center"><img src="assets/tray-menu.png" alt="The editor of the tray icon menu" width="900"></p>

The menu of the tray icon is customizable. Each item performs one or more actions, the same as those of hotkeys, or opens a list to choose from. The app uses next to no processing power while its window is closed.

## Compatibility

| | Support |
|:--|:--|
| **Operating system** | Windows 10 or 11, 64-bit |
| **TOPPING DX1 II** | All functions. Requires firmware V16.01.23.01 or later, which can be installed with [TOPPING Home](https://home.toppingaudio.com). |
| **TOPPING DX5 II** | All functions except Local PEQ. Only tested with a simulated DAC. |
| **Connection** | USB |
| **Equalizer APO** | Only required for EAPO profiles |

## Privacy

There is no account and no data collection. The app only connects to the internet to check for updates: its own on GitHub, and DAC firmware on the TOPPING website. Automatic checks can be disabled in App settings. The app never installs firmware.

## Building from source

```
dotnet build DacEqSwitcher.csproj -c Release
```

Every push is built and tested on Windows by [GitHub Actions](https://github.com/ZN98/dac-eq-switcher-3/actions), with a simulated DAC.

<details>
<summary>Source code structure</summary>

<br>

| Folder | Contents |
|:--|:--|
| `src/Common` | Shared basics: files, log and timers |
| `src/Eq` | EQ profiles, import and frequency response |
| `src/Dac` | USB communication with the DAC |
| `src/Audio` | Windows audio devices and spectrum |
| `src/Apo` | Equalizer APO setup |
| `src/Rules`, `src/Actions`, `src/Hotkeys` | Rules, actions and hotkeys |
| `src/Settings` | Stored settings and snapshots |
| `src/Playback` | EQ in use, profiles and Windows audio format |
| `src/Automation` | Applies settings for the interface, rules and hotkeys |
| `src/Services` | Backup, updates, notifications and Equalizer APO monitoring |
| `src/Presentation` | Connection between the app and its interface |
| `src/App` | Application start, window and tray icon |
| `ui` | Interface, shown with the WebView2 runtime of Windows |
| `test` | Tests with a simulated DAC |

[REBUILD.md](REBUILD.md) describes the structure in detail. The program file and the settings folder keep the former name of the app, DAC EQ Switcher.

</details>

## License

[GPL-3.0-or-later](LICENSE). Third-party components are listed in [NOTICE](NOTICE).

DAC Control is an independent project. It is not affiliated with or endorsed by TOPPING or the Equalizer APO project, and contains no TOPPING software. Use at your own risk.
