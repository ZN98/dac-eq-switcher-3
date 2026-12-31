This version fixes four problems of 3.2. The first one can overwrite Local PEQ profiles, so updating is recommended.

**Fixed**
- Restoring a backup with the Local PEQ profiles could store a profile in the wrong slot of the DAC and leave another one unchanged. If a Local PEQ profile was wrong after a backup was restored, restore the backup again with this version.
- Some DX1 II DACs were not found, although they were connected by USB. This probably affects firmware V16.24.23.24.
- A rule that raised the optical volume while the volumes were linked did not put them back when it ended.
- A rule could start for a moment when a backup was restored.

**Connection**
- The app says why there is no connection: the DAC is not connected, not supported, not answering, or in use by another program.
- It also says when the firmware is not supported. The DX1 II requires V16.01.23.01 or later.
- It keeps looking for the DAC by itself, also if Windows does not report it. The log lists what was found.
- After the PC wakes from sleep, all settings are read from the DAC again. A setting that the DAC did not report is requested again.

**Improved**
- The volume to control follows the output. With only optical on, the knob controls the optical volume, also when a rule or hotkey selects the output.
- Turning off fixed 0dB brings back the outputs from before it, also after the app was restarted.
- "Restore original" says which DAC the copy is from.

To update, use "Check for updates" in App settings. Your EQs, rules and settings stay.
