# DAC Control

Controls a TOPPING DX1 II from Windows, and switches [Equalizer APO](https://sourceforge.net/projects/equalizerapo/)'s EQ to suit what you are doing.

![Home](assets/home.png)

- **The whole DAC.** Volume, output, input, gain, filter, local scenes, screen, knob, remote and standby. Turning the knob or using the remote shows at once.
- **EAPO profiles with sliders.** Separate settings for left and right, tabs to keep things apart, automatic preamp, mute and solo. Imports Equalizer APO, Peace and AutoEq presets, graphic EQ curves and impulse responses, and sorts them into channels as Equalizer APO does.
- **Rules.** "When the output is Headphones, use this EAPO profile." Rules can wait for the output, input, gain, a program, a full-screen program, the time, the day, the PC not being used or playing, a locked PC, or under Advanced any other setting. They can set the EAPO profile or Local PEQ profile, the microphone and every setting of the DAC except local scenes.
- **Or Local PEQ.** EQ mode on App settings chooses between Equalizer APO and the Local PEQ profiles stored in the DAC, which can be edited, named, imported and exported.
- **Snapshots.** Save the complete setup under a name, and recall it from Home, with a hotkey or from the tray menu.
- **Tray icon menu.** Right-click the icon by the clock to change the EAPO profile, local scene, output and more. You make the menu yourself on App settings; an item can open a list or do several things at once.
- **Hotkeys.** One key can do several things: toggle mute, turn the volume up, go to the next EAPO profile, switch the output, or unmute the microphone only while it is held. They work everywhere in Windows.
- **Light.** It waits in the notification area and only does something when the DAC or Windows says that something changed. The window is taken out of memory when it is closed.

The DX5 II is supported too, but hasn't been tried on a real one with this version.

## Getting it

Download `DacEqSwitcher.exe` from the [releases](../../releases) and start it. There is nothing to install. You need Windows 10 or 11 and, for the EQ, Equalizer APO.

The program isn't signed, so Windows may ask before it runs it the first time.

EQs, rules and settings of [version 2](https://github.com/ZN98/dac-eq-switcher) are taken over on the first start. Version 2 stays as it is, but only one of them can run at a time.

The program goes online only to look for updates, once a day: its own on GitHub, and new firmware for the DAC at TOPPING. That can be switched off in App settings. Firmware is installed from TOPPING's page.

## How it is made

| Folder | |
|---|---|
| `src/Dac` | Talking to the DAC over USB |
| `src/Eq` | EQs as Equalizer APO text, importing, frequency response |
| `src/Apo` | Equalizer APO on this PC |
| `src/Rules` | Rules and what they wait for |
| `src/App` | Bringing it together, tray icon, window, updates |
| `ui` | The interface: a web page without any libraries, shown by the WebView2 that comes with Windows |
| `test` | Tests, with a simulated DAC |

To build it, use `dotnet build DacEqSwitcher.csproj -c Release` on Windows. Every push is built and tested by [GitHub](.github/workflows/build.yml).

The repository, the file and the settings folder still have the name the app had before, DAC EQ Switcher.

## License

GPL-3.0-or-later. [NOTICE](NOTICE) lists the parts that come from others.

This project is not affiliated with or endorsed by TOPPING or the Equalizer APO project. It only uses the DAC's USB control interface and contains nothing of TOPPING's software. Use it at your own risk.
