This version fixes three problems of 3.2. The first one can overwrite Local PEQ profiles, so updating is recommended.

**Fixed**
- Restoring a backup with the Local PEQ profiles could store a profile in the wrong slot of the DAC and leave another one unchanged. If a Local PEQ profile was wrong after a backup was restored, restore the backup again with this version.
- A rule that raised the optical volume while the volumes were linked did not put them back when it ended.
- A rule could start for a moment when a backup was restored.

**Other**
- "Restore original" says which DAC the copy is from.
- The structure of the source code was improved. This does not change how the app works.

To update, use "Check for updates" in App settings. Your EQs, rules and settings stay.
