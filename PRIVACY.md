# Privacy Policy

Lumenox reads hardware, display, process, network adapter and startup information locally on your Windows computer to show it to you. It does not collect personal data. Anonymous statistics are off until you allow them.

## Network use

- **Updates.** When it starts and every four hours, Lumenox asks the public GitHub Releases API for the newest version. In the default *Install automatically* mode it then downloads the installer (or portable archive) and its checksum from GitHub over HTTPS, verifies the SHA-256 and installs it. In *Tell me* mode nothing is downloaded until you ask. *Don't check* turns these requests off; the change is under Settings → Updates.
- **Newer versions on the My PC page.** Off until you press *Allow and check*. After that, once a day when you open the page, again after the next start if a source did not answer, and whenever you press *Check now*:
  - `nvidia.com` and `gfwsl.geforce.com`, only with an NVIDIA card: Lumenox downloads NVIDIA's public product list, finds your card in it on your computer, and asks for the newest driver with that product number and your Windows generation (10 or 11).
  - `amd.com`, only with a known AMD chipset or Radeon graphics: the public page of that chipset, for example B550, and of that card, for example RX 7800 XT. Graphics inside a processor is listed under the processor, so then the page of the processor is opened.
  - Windows Update: Windows itself asks Microsoft which drivers fit your hardware. Nothing is installed.
  - winget: Windows' package manager downloads Microsoft's public list and compares it with your programs on your computer.

  Turn it off again under Settings → Look for newer versions online.
- **Connection check.** Only when you press the button on the Network page, or while *Watch the delay* is on, Lumenox pings `1.1.1.1`, your own modem and the first stop of your provider. If nothing answers it opens a connection to `speed.cloudflare.com` to see whether the internet works at all.
- **Speed test.** Only when you press *Measure speed*. It downloads from and uploads random bytes to Cloudflare's public speed test, `speed.cloudflare.com`, for about 13 seconds.
- **DNS comparison.** Only when you press *Measure*. It asks the listed DNS servers (Cloudflare, Google, Quad9, OpenDNS, AdGuard and the one you use) for the addresses of seven well-known sites such as `wikipedia.org`. If you then switch to one of them, Windows sends its name questions there until you undo it.
- **Before/after measurement.** Only when you press *Measure before* or *Measure after* on the Gaming page, Lumenox pings `1.1.1.1` thirty times.
- **Repair.** Only when you start something on the Repair page. *Check everything* asks `speed.cloudflare.com` for an empty answer, to see whether the internet works and whether your clock is right. Windows' own DISM tool may download healthy system files from Windows Update, and *Correct the clock* lets Windows ask its time server.
- **Statistics.** Off until you allow them. The start page asks you once; not answering counts as a no, and *Help to improve Lumenox* in Settings changes your answer at any time. If you allow them, once a week Lumenox sends the version of Lumenox and of Windows, the language, whether it is a laptop, the name of the graphics card, the size class of the memory and the names of the Lumenox pages that were opened. *Show what would be sent* shows it word for word. No name, file, serial number or other number that recognises you or your computer is sent.
  - The server, `lumenox-statistics.pages.dev`, is a small program at Cloudflare whose code is in [server/statistics](server/statistics). It keeps no row per report and only raises counters per week, in a database inside the European Union, and it neither reads nor stores your IP address. Cloudflare handles the address for a moment to deliver the request, like every website.
  - The counted results are public: [lumenox-statistics.pages.dev/v1/summary](https://lumenox-statistics.pages.dev/v1/summary). Values shared by fewer than five reports are left out.
  - Because nothing is tied to you, a report that was sent cannot be found again or deleted. Switching statistics off stops them at once and deletes the page names kept on your computer.
  - Legal basis: your consent. Responsible: Mustafa852, the owner of this repository, reachable through [GitHub issues](https://github.com/Mustafa852/Lumenox/issues).
- **Links.** Buttons that open a website use your browser.
- **Tell us what you think.** Only when you press *Send*, Lumenox sends the text shown under *What will be sent*: what you wrote, and, if you leave them in, the versions of Lumenox and Windows, the processor and graphics card, the crash report and the contact you typed. Your user name is removed from folder names.
  - It goes through the same server to a private Discord channel of the developer, so Discord stores it too. On the server it is deleted after 90 days; in the channel it stays until the developer deletes it.
  - Against spam the server takes at most five messages a day from one connection. To count them it keeps a fingerprint of your IP address, mixed with a random number that changes every day, and deletes both with the first request of the next day. The address itself is not stored and not passed on to Discord.
  - To have a message deleted, send another one that says so, or write through [GitHub issues](https://github.com/Mustafa852/Lumenox/issues). Legal basis: your consent. Responsible: Mustafa852.
  - *Open on GitHub* instead opens GitHub's page for a new report in your browser and hands over the same text, as part of the address or through the clipboard. It becomes public only when you submit it there.

GitHub, the services above and the pinged addresses can see ordinary connection metadata, such as your IP address. Lumenox sends that metadata nowhere else and uses no other network service.

## Mouse measurement

While a measurement runs, for about eight seconds and only while Lumenox is the window in front, it counts how many reports the mouse sends per second. Where the pointer is and what is clicked is not read or stored.

## Crash notices

While "Tell me when a game crashes" is on, Windows tells Lumenox when another window comes to the front. Lumenox keeps the file name of the program you left and the time, in memory only. They are saved only if a crash follows within 30 seconds. While something fills the screen, Lumenox also reads the temperature of the graphics card every 10 seconds; the last ten minutes stay in memory and only the highest value in the minute before a crash is saved. Keys, window titles and what you do in a program are not read, and nothing is sent.

## Data on your computer

Settings, the history of changed Windows values with their old values, the answers of the last version check, the last before/after measurement, the network addresses from before a network reset, the screen settings changed for a game, the time and program name of crashes that came right after you left a game, the temperature of the graphics card before a crash, the steps you tried against graphics errors, and a small error log are stored under `%AppData%\Lumenox`. The history of settings that apply to the whole computer and the progress of the last repair are stored under `%ProgramData%\Lumenox`, which every user of the computer can read and only administrators can change. Uninstalling Lumenox leaves both folders in place so changes can still be undone after installing it again. Downloaded updates are kept under `%LocalAppData%\Lumenox` until they are installed. A hardware report or a crash report is written only where you choose to save it. A crash report names your games, the parts of your computer and the texts of the errors; the user name in folders is taken out.

Source code and releases: [github.com/Mustafa852/Lumenox](https://github.com/Mustafa852/Lumenox).
