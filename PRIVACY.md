# Privacy Policy

Lumenox reads hardware, display, process, network adapter and startup information locally on your Windows computer to show it to you. It does not collect personal data, analytics or telemetry, and it does not send hardware readings anywhere.

## Network use

- **Updates.** When it starts and every four hours, Lumenox asks the public GitHub Releases API for the newest version. In the default *Install automatically* mode it then downloads the installer (or portable archive) and its checksum from GitHub over HTTPS, verifies the SHA-256 and installs it. In *Tell me* mode nothing is downloaded until you ask. *Don't check* turns these requests off; the change is under Settings → Updates.
- **Latency test.** Only when you press the button on the Network page, Lumenox pings `1.1.1.1`, `8.8.8.8` and `github.com`.
- **Links.** Buttons that open a website use your browser.

GitHub and the pinged services can see ordinary connection metadata, such as your IP address. Lumenox sends that metadata nowhere else and uses no other network service.

## Data on your computer

Settings, the history of changed Windows values with their old values, and a small error log are stored under `%AppData%\Lumenox`. The history of settings that apply to the whole computer is stored under `%ProgramData%\Lumenox`, which every user of the computer can read and only administrators can change. Uninstalling Lumenox leaves both folders in place so changes can still be undone after installing it again. Downloaded updates are kept under `%LocalAppData%\Lumenox` until they are installed. A hardware report is written only where you choose to save it.

Source code and releases: [github.com/Mustafa852/Lumenox](https://github.com/Mustafa852/Lumenox).
