# Privacy Policy

Lumenox reads hardware, display, process, network adapter and startup information locally on your Windows computer to show it to you. It does not collect personal data, analytics or telemetry, and it does not send hardware readings anywhere.

## Network use

- **Updates.** When it starts and every four hours, Lumenox asks the public GitHub Releases API for the newest version. In the default *Install automatically* mode it then downloads the installer (or portable archive) and its checksum from GitHub over HTTPS, verifies the SHA-256 and installs it. In *Tell me* mode nothing is downloaded until you ask. *Don't check* turns these requests off; the change is under Settings → Updates.
- **Newer versions on the My PC page.** Off until you press *Allow and check*. After that, once a day when you open the page, again after the next start if a source did not answer, and whenever you press *Check now*:
  - `nvidia.com` and `gfwsl.geforce.com`, only with an NVIDIA card: Lumenox downloads NVIDIA's public product list, finds your card in it on your computer, and asks for the newest driver with that product number and your Windows generation (10 or 11).
  - `amd.com`, only with a known AMD chipset: the public page of that chipset, for example B550.
  - Windows Update: Windows itself asks Microsoft which drivers fit your hardware. Nothing is installed.
  - winget: Windows' package manager downloads Microsoft's public list and compares it with your programs on your computer.

  Turn it off again under Settings → Look for newer versions online.
- **Latency test.** Only when you press the button on the Network page, Lumenox pings `1.1.1.1`, `8.8.8.8` and `github.com`.
- **Before/after measurement.** Only when you press *Measure before* or *Measure after* on the Gaming page, Lumenox pings `1.1.1.1` thirty times.
- **Repair.** Only when you start it on the Repair page. Windows' own DISM tool may download healthy system files from Windows Update.
- **Links.** Buttons that open a website use your browser.

GitHub, the services above and the pinged addresses can see ordinary connection metadata, such as your IP address. Lumenox sends that metadata nowhere else and uses no other network service.

## Mouse measurement

While a measurement runs, for about eight seconds and only while Lumenox is the window in front, it counts how many reports the mouse sends per second. Where the pointer is and what is clicked is not read or stored.

## Data on your computer

Settings, the history of changed Windows values with their old values, the answers of the last version check, the last before/after measurement, the network addresses from before a network reset, and a small error log are stored under `%AppData%\Lumenox`. The history of settings that apply to the whole computer and the progress of the last repair are stored under `%ProgramData%\Lumenox`, which every user of the computer can read and only administrators can change. Uninstalling Lumenox leaves both folders in place so changes can still be undone after installing it again. Downloaded updates are kept under `%LocalAppData%\Lumenox` until they are installed. A hardware report is written only where you choose to save it.

Source code and releases: [github.com/Mustafa852/Lumenox](https://github.com/Mustafa852/Lumenox).
