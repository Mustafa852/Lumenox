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

1. Capture the current value and save it to `windows-tweak-backup.json` before the first write. The first backup wins.
2. Ask for confirmation in the window.
3. Apply one narrowly scoped change.
4. Offer restoration from the saved value and report failures without claiming success.

A damaged backup file is renamed, never overwritten. The app runs unelevated; elevation is an explicit button.

## Updating

`UpdateManager` compares the latest GitHub release tag with the assembly version, downloads the matching asset, verifies it against `SHA256SUMS.txt` and either starts the installer silently (`/VERYSILENT /RELAUNCH`) or swaps the files of a portable folder. The attempted version is remembered so a failing update cannot loop.
