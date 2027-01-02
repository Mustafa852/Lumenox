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

- A `MachineRequest` holds ids from `TweakCatalog`, history entry ids, or one of the two fixed words `repair` and `reset-network`; never a registry path, value or command. Anything else is refused. Several ids may share one request, so a package asks for permission once.
- The history is `%ProgramData%\Lumenox\machine-tweaks.json`. `ProtectedFolder` makes the folder writable for administrators only. A folder that already exists without that protection is renamed and not read.
- A history entry with a value that is not in the catalog stops the helper.
- A restore point is optional. If it was asked for and cannot be made, nothing is changed.

Known limit: Lumenox installs per user, so a program already running as that user could replace `Lumenox.exe` itself before the permission prompt appears. The prompt shows the publisher only once releases are signed.

## My PC

`WindowsComputerInspector` reads facts through WMI and the registry without elevation. `OnlineChecker` asks the sources at the same time, each with its own time limit, and keeps the answers in `online-check.json` for 24 hours. `ComputerReport` is pure: facts and answers in, one card per part out.

- Anything that could not be read or asked is null. A null never becomes "up to date"; the card says it could not be checked.
- "Nothing offered by Windows Update" is not shown as "up to date" either, because a maker may have a newer version.
- NVIDIA's lookup is not documented and AMD's versions (chipset and Radeon) are read from web pages. Either may change; the card then says so and links to the maker's page.
- Motherboard makers block automatic BIOS queries. Lumenox does not work around that and links to the support page of the board. It never writes a BIOS.
- No driver or program is downloaded or installed. Links open the maker's page, and one taken from an answer must be on `www.nvidia.com`.

## First start

`WelcomeViewModel` covers the pages until it is finished or skipped; `AppSettings.WelcomeDone` remembers that. A settings file without the value is older than the welcome and counts as done. `FirstLook` is pure and ranks what `BottleneckScan`, `ComputerReport` and the health score already know: data at risk first, then broken parts, then what slows the computer down. Checks without an answer are counted and shown. The start-up update countdown does not interrupt the welcome.

## Gaming and repair

`BottleneckScan` is pure, like `ComputerReport`: facts and displays in, findings out. What Windows did not say is "not readable", never "fine".

`TweakPackages` are only lists of catalog ids. `TweakEngine.ApplyAsync` sends the settings of the whole computer first: if the permission or the restore point is refused, nothing has changed yet. The ids of the entries made together are kept in the user's history file, so the package can be undone in one step.

`ProgramService` lists programs outside the Windows folder. One with a window gets the same message its X button sends and is never ended by force; one without a window can only be ended, and the question says so. The path of the program is compared again before that, because Windows reuses process numbers.

`MouseMeter` must listen in front. Windows 11 throttles raw mouse input of background windows to 125 reports a second, which would be reported as a slow mouse. Each device is counted separately.

Start-up time is the gap between the first process of the kernel and `services.exe`. The exact boot log of Windows needs an administrator. Two measurements of the same start are not compared.

## Crashes and the tray

`CrashReader` only reads: the Application and System logs, the report folders of Unreal games, and the libraries of Steam and Epic. From an Unreal report it takes the error text and the program, not the user or computer name that are also in it. `CrashReport` is pure and decides which crashes belong to games and what probably caused them. What Windows and the driver saw at the same moment counts more than the name of a file.

If the Windows Error Reporting service is switched off, nothing new is written down. The page says so instead of "no crashes", and can switch the service on again. That is the only service Lumenox touches, and a test makes sure it can only be switched on.

`CrashWatcher` is called by Windows when a crash is logged and looks at the Unreal folders once a minute. `tests/CrashCheck` crashes a program for real; it refuses to run outside CI because that can open a window on the desktop.

`FocusWatcher` is told by Windows when another window comes to the front and passes on the file name of the program that was left. `SwitchLog` keeps the last time per program in memory and marks a crash that follows within 30 seconds; only marked crashes are saved. A program that has already ended, one that hangs and a window of a crash reporter do not count, because then the crash took the window away and not the user.

`GraphicsCheck` answers why the graphics card keeps crashing. It is pure: 90 days of records and the facts of the computer in, one suspect, the evidence and an order of steps out. Errors within five minutes are one crash. A driver is suspected only if the log shows two quiet weeks before it was installed and the errors began within two weeks after. The page keeps what was tried in `graphics-steps.json` and counts what happened since. `TdrDelay` is not offered: Microsoft says it is for driver developers, and it hides the error instead of solving it.

`HeatLog` holds the temperature of the graphics card for ten minutes, measured every 10 seconds and only while something fills the screen, so that a sleeping card of a laptop is left asleep. Only the value before a crash is saved.

`GameScreen` changes two things that matter for Alt+Tab: the screen mode in `GameUserSettings.ini` of an Unreal game, and the switched-off full screen optimizations of a program. The old values are saved first, only those lines are changed, every other byte stays, and undoing puts back just those lines. A game that is open is left alone.

In the tray `QuietMode` gives memory back and asks Windows for the efficient cores and a low memory priority. The two-second timer stops, unless a fan is controlled by hand. The smoke test writes what this costs to `background.txt`.

## Advice

`TweakAdvice` is pure: a setting and the facts of this computer in, "recommended", "optional" or "not recommended" with a reason out. Without the fact it returns nothing. Packages tick what the advice suggests until the user changes a tick; a setting that deletes data is never ticked. A side effect is the text `Tweak.<id>.SideEffect`, and a test requires one for every setting with a raised risk.

## Updates

`UpdatePlan` is pure: it turns the answers of winget and Windows Update into a list and marks what should not be ticked from the start. Programs registered for the whole computer and drivers go to the elevated helper in one request; after that `UpdateRunner` updates the programs of the user without elevation.

`UpdateQueue` runs four winget processes side by side. Only the downloads overlap: winget holds a lock across its processes while an installer runs. One that was still blocked by another installer is tried again alone at the end. Drivers download together in the same time and are installed one by one after the programs.


- The request holds ids only. A program id has to match a strict pattern, so it can never be read as an option, and a driver id has to be a GUID. The helper writes the command itself.
- The helper starts `winget.exe` from the protected package folder, not the alias in the user's profile, which any program of the user could replace.
- winget's hash check, pins and policies stay on. `--force`, `--ignore-security-hash` and `--allow-reboot` are never used.
- Firmware is left out. Stopping lets the current installer finish.
- After the run the sources are asked again. A program that is still offered is shown as not updated, whatever its installer said.

`RepairRunner` is the elevated side of a repair. Programs and arguments are constants from System32. It writes its progress to `%ProgramData%\Lumenox\repair.json`, so the window can be closed and opened again meanwhile. SFC's result comes from the `[SR]` lines of `CBS.log`, because its screen output is translated and its exit code is not documented.

## Updating

`UpdateManager` compares the latest GitHub release tag with the assembly version, downloads the matching asset, verifies it against `SHA256SUMS.txt` and either starts the installer silently (`/VERYSILENT /RELAUNCH`) or swaps the files of a portable folder. The attempted version is remembered so a failing update cannot loop.

## The drawing

`StageState` holds what the computer behind the pages shows, and the view models set it from work that has happened: a block leaves the drive after its files are gone. `Stage` draws it without a 3D engine. It stops when the window is not in front, and nothing moves when animations are off in Windows unless the user chose them for Lumenox. The smoke test writes the cost to `motion.txt`.

`PageViewModel.ShowsAll` is the simple and expert view. A page that leaves something out counts it in `HiddenCount`, and the `HiddenNote` template names it there with a button. Settings that were changed are never left out.

`AppearanceHost` builds its palette from the colours of Windows when high contrast is on. `Spoken` reads results out to a screen reader. During the smoke run `AccessCheck` looks for controls without a name, without a keyboard mark or out of reach of Tab, and CI fails if it finds one.

## Network

`NetworkCheck.Judge` is pure: the same measurement at the modem and at a server outside in, the place of the trouble out. A station that ignores pings while everything beyond it arrives is not a problem. A DNS change is a history entry (`network-dns`) like a setting: the request holds the id of a network card and the name of a provider from `DnsServers`, never an address.

## Repair tools

`RepairTools` lists the ids; what a tool does is written in `RepairToolRunner`, with fixed services, folders and arguments. Services that ran before run again afterwards, also when the work in between failed. `SystemChecker` only reads. CI runs the print queue, Windows Update, clock and disk tools on a real Windows.
