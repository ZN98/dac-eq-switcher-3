# DAC Control rebuild

## Scope

The application core was rewritten from the 3.1 source and a 3.2 test program. The WinForms and WebView2 host, USB transport, Equalizer APO integration, EQ text and audio parsers and response calculations are reused, with small changes.

The changes of the finished 3.2 were then added:

- The last change wins. A rule sets a value once, when it starts. What is changed after that stays, also when the rule ends (`RuleEngine`).
- One EQ profile is in use everywhere. Home and the EQ pages show the same one, and `EqPlayback.Select` is the only place that changes it.
- `App.EqSetBy` names the rule that set the profile, for the label on Home.
- The window can be closed while it opens (`Window`).
- The interface, the notes and the tests of 3.2.

## Where changes belong

| Area | Responsibility and entry points |
| --- | --- |
| `src/Common` | What every part uses: JSON, the log, safe file writing, timers, the name and folders of the app. |
| `src/Eq` | Parses, renders and stores EQ profiles. `PeqProfile` is a Local PEQ profile. |
| `src/Dac` | `DacConnection` owns transport and message ordering. `DacControl` reconciles requested values and incoming reports. `Dx1` and `Dx5` define hardware differences. `PeqBank` decodes profile words, and `LocalPeqDevice` sends and verifies changes. |
| `src/Audio` | Windows audio devices and formats, and the spectrum. |
| `src/Apo` | Applies EQ profiles with Equalizer APO. Its setup and repair in Windows remain here. |
| `src/Rules` | `RuleEngine` determines which rule owns a value and when to restore it. `RuleLoops` runs the same engine in memory for the editor. `ChangeOrder` controls ordering dependencies. |
| `src/Actions` | What a hotkey or an item of the tray icon menu does. |
| `src/Hotkeys` | `HotkeyRunner` registers hotkeys, handles repeats and restores held actions on release. |
| `src/Settings` | What the app stores. `Snapshot` defines the saved values of one. |
| `src/Playback` | `EqPlayback` owns which EQ is in use. `LocalProfiles` and `EapoProfiles` manage edits. `AudioSession` owns the Windows format and the microphone. `LiveSnapshot` compares a snapshot with what is in use. |
| `src/Automation` | `SettingControl` applies settings from the interface, hotkeys, tray icon menu and rules. `RuleSession` owns the rules and decides when to evaluate them. `SnapshotLibrary`, `HotkeyList` and `QuickMenu` own the snapshots, the hotkeys and the tray icon menu. |
| `src/Services` | `SettingsTransfer` (backup, restore, reset), `Notifications`, updates, Equalizer APO monitoring, start with Windows, import from version 2. |
| `src/Presentation` | One `...Ui` class for each subject: DAC, EQ, automation and app settings. Each has the commands of the page and its share of the state. `UiBridge` manages message timing and the lifetime of the page. |
| `src/App` | `App` makes the parts, connects them, and decides in which order they follow the DAC. Nothing else belongs there. The window and the tray icon. |
| `ui` | One file for each page. Editors are files of their own (`ruleEditor.js`, `hotkeyEditor.js`, `tray.js`) and share their frame from `dom.js`. `conditions.js` and `actions.js` describe what rules wait for and do, `ruleChecks.js` what can be wrong with one. |
| `test` | Simulated USB, keyboard, Windows audio, user environment and APO folders. C# tests cover domain logic and interactions. Playwright drives the embedded page sources through the C# bridge. |

Four rules keep it this way:

- **A part only uses the parts above it in this table.** `test/parts.py` checks this at the start of the interface tests.
- **One owner for each stored setting.** `Settings` can be read by anyone. It is only changed through its `Store...` methods, and each of them is called by one class, named above it. Other classes ask that class.
- **One description for each setting.** Its name, kind and choices are in the DAC's model (`Dx1.cs`, `Dx5.cs`, as a `SettingInfo`). How it is read and set, and when that does something, is a `Setting` in `SettingControl`, which only lists the ones that are not an ordinary value of the DAC. Rules, hotkeys, the tray icon menu, notifications and the page all use these. To add a setting, describe it there, and add its key to the menus in `ui/actions.js`.
- **A class only gets what it uses.** Only `Tray` is given the whole `App`, because it starts and ends it. When a profile or snapshot is renamed or deleted, its library says so with an event, and `App` connects that to everyone who refers to it by name.

## Behaviour to protect

**Thread ownership.** Device reads and writes use one USB worker. The worker posts reports to the main context. A multi-setting recall batches changes on that context so ordinary rule evaluation cannot run midway through recall. USB, Windows audio and file writes can still fail independently. The batch provides ordering, without a cross-device rollback guarantee.

**Local PEQ.** The decoder waits for three complete slots. Each has two channels with ten editable bands. Unknown enabled filter types invalidate a read. The app keeps the original words of the first successful bank in `Local PEQ at first.json` and requires that file before editing. Its scope is the user data folder. Switching physical DACs does not create an independent archive for every device. Export the profiles on each unit before editing.

The encoder coalesces updates for the same band. An inactive profile edit can temporarily select another slot and then restore playback. After 1.5 seconds without further edits, the app requests a fresh bank. A conflicting response replaces optimistic values and signals an error to the window. A device that stops responding still needs a connection check. File imports validate both channels before writing.

**Snapshots.** A snapshot stores a named EAPO profile or a Local PEQ slot, the EQ mode and switch, the Windows format, microphone level if available, and supported DAC settings. It contains references to existing profiles. The profile filters and preamp remain in their own stores. Power and mute switches stay under live control. A muted hardware microphone defers level restoration until unmuted. A volume adjustment alone leaves the snapshot selected. Active rules can regain control when their conditions become false and then true again.

**Equalizer APO.** The active file starts with a `Device:` line with the DAC's playback devices, so that the EQ does not reach other devices. It is left out while Equalizer APO is not installed on the DAC itself.

**DX5 II.** It does not repeat changes. After a change it is asked again before what it says counts (`DacModel.TellsChanges`).

**Tests.** Do not wait for a fixed time only. `Loop.For` and `App.wait` go on until everything has been sent to the DAC, so a slow PC does not fail them.

**Routing.** The DX1 II has independent output memories. Fixed line or optical level can produce full output. Disabling fixed mode precedes routing to headphones. Enabling it follows the output selection. Treat this order as part of the device protocol. Preserve the fixed-level warnings.

**Settings.** The app uses `%APPDATA%\DAC EQ Switcher 3` and keeps the original assembly name. App backups contain settings, snapshots, hotkeys, rules, EAPO profiles and, if the DAC is connected, the Local PEQ profiles. Local scenes live on the device. `settings.json.bak` is the previous good state and is used when the file is damaged. A file that cannot be read is never written over: it is put aside first.

## Verification

| Check | Outcome |
| --- | --- |
| C# tests | 942 passed, 0 failed, under Mono with a simulated DX1 II and DX5 II |
| Interface tests | All passed in Chromium, with the compiled app and a simulated DX1 II |
| Native window, tray icon, Windows audio, Equalizer APO, hotkeys and USB | Not tested yet. These need Windows and the DAC |

The tests are those of 3.2 together with those of the rewrite (`RebuildTests`, `peq_editor`). The test program compares its interface files with `test/ui.sha256`. Update that file only after a deliberate change of the interface.

## Recommended next hardware checks

1. Make a backup and export the Local PEQ profiles. Confirm the detected device, sample rate, output, volume and three slots before writing.
2. Edit a spare profile in linked and split modes. Confirm both channels after reconnect. Use the export to restore the original and check the preamp and names.
3. Recall one EAPO snapshot and one Local PEQ snapshot with playback paused. Verify the format, profile, volume, mute and output before playing. Repeat after restarting the app.
4. Test a held hotkey, a rule taking and relinquishing control, and disconnecting and reconnecting the DAC. Confirm there are no unexpected output changes.
5. Test the DX5 II separately if it is a release target. Run `test/window.ps1` on Windows before distributing a release.
