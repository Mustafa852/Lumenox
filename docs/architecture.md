# Architecture notes

## Dependency direction

```text
App ──► Presentation ──► Core ◄── Infrastructure
 └──────────────────────────────►┘
```

- **App** (`net10.0-windows`, WPF) owns the window, pages, themes, custom gauges, tray icon and the composition root in `App.xaml.cs`.
- **Presentation** (`net10.0`) owns the view models. It has no WPF reference, so every page can be exercised in tests against fake hardware.
- **Core** (`net10.0`) owns models, interfaces and the logic worth testing: updates, tweak backups, startup entries, cleanup, health score, settings and the two language files.
- **Infrastructure** (`net10.0-windows`) implements the interfaces with Windows APIs, DDC/CI, DisplayConfig, WMI and LibreHardwareMonitor.

## Changing the system

1. Ask for confirmation in the window. If something else changed the value since Lumenox did, say so and ask even when confirmations are off.
2. `ChangeJournal` appends an entry with the current and the new value to `windows-tweak-backup.json` before the first write.
3. Apply one narrowly scoped change, then mark the entry complete. A refused write is rolled back. An entry that never became complete can still be undone.
4. Every entry has an undo on the History page. Undone entries stay visible; the newest 200 are kept.

Changes of one setting are undone newest first. Two settings may share a value: undoing the older one hands its original to the newer one instead of overwriting a value that is in use.

A damaged backup file is renamed, never overwritten. A file written by version 2 is imported and kept as `windows-tweak-backup.json.v2`. Start-up switches and display settings are not part of the history.

A refresh rate or HDR change goes back after 15 seconds unless it is confirmed. A new refresh rate is saved in Windows only after that.

## Settings of the whole computer

The window never runs elevated for these. For one request it starts `Lumenox.exe --machine-helper …` through the Windows permission prompt; that process leaves in `Program.Main` before any interface loads.

- A `MachineRequest` holds an id from `TweakCatalog` or a history entry id, never a registry path or value. Anything else is refused.
- The history is `%ProgramData%\Lumenox\machine-tweaks.json`. `ProtectedFolder` makes the folder writable for administrators only. A folder that already exists without that protection is renamed and not read.
- A history entry with a value that is not in the catalog stops the helper.
- A restore point is optional. If it was asked for and cannot be made, nothing is changed.

Known limit: Lumenox installs per user, so a program already running as that user could replace `Lumenox.exe` itself before the permission prompt appears. The prompt shows the publisher only once releases are signed.

## Updating

`UpdateManager` compares the latest GitHub release tag with the assembly version, downloads the matching asset, verifies it against `SHA256SUMS.txt` and either starts the installer silently (`/VERYSILENT /RELAUNCH`) or swaps the files of a portable folder. The attempted version is remembered so a failing update cannot loop.
