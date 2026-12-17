# Desktop App

**All-in-one desktop organizer and PC maintenance & security tool for Windows 10/11.**

Desktop App turns a cluttered desktop into tidy **boxes** (icon trays that sit on the
wallpaper), and gathers PC upkeep and defensive security into a single tabbed window:
accelerator, cleaner, drivers, network, Authenticode signatures, read-only security audit,
vulnerability scan, and more.

It is an original application. It takes inspiration from desktop organizers and system
utilities (icon trays, cache cleaners, network monitors) but contains **no code, name, image,
or setting from any existing product**.

The interface is available in **6 languages** — English, French, Spanish, German, Italian,
and Portuguese.

> 🇫🇷 Version française : [README.fr.md](README.fr.md)

![Desktop App — Overview](docs/overview.png)

## ▶ Feature tour

A 69-second silent, captioned walkthrough of every tab — from the PC health score to the
defensive security checks.

https://github.com/user-attachments/assets/1c05dc1d-da1f-484a-ab3e-d43d9c976992

*Prefer to download it? Grab the MP4 from the [v3.6 release](https://github.com/Pedro942/desktop-app/releases/tag/v3.6).*

---

## Security ethos

Everything in the security tabs looks only at **this** machine (and, for the network audit,
devices on **your own** local network). It is a **defensive, read-only posture check, not an
attack tool**. Nothing changes a security setting on its own: fixes are applied only after you
approve the Windows UAC prompt. There is no attack, no denial of service, no spoofing
(ARP/LLMNR), and no password-guessing against any device.

---

## The main window (tabs)

Double-clicking the **Desktop App** shortcut opens the main window; the desktop boxes stay in
place at all times.

- **Overview** — a **PC health score** (0–100 aggregating security, updates, startup, and
  network exposure, with one-click actions), live CPU / memory / disk / network, quick access
  to every tool, and an **Export a report** button (a standalone HTML summary).
- **Accelerator** — reclaims memory held by programs, closes heavy apps (after confirmation),
  enables/disables startup programs, and measures the **real startup impact** (boot time
  recorded by Windows and the programs that slowed it most; reading the performance log needs
  admin rights).
- **Cleaner** — temporary files, browser and application caches, Recycle Bin. It **scans first**
  (nothing is deleted), then cleans after confirmation. Your documents are never touched, and
  files in use are preserved.
- **Storage** — three views: **large files** in a folder, **duplicates** (same content via
  SHA-256, one copy always kept), and **installed programs** (heaviest first, with the
  publisher's uninstaller, then **"Find leftovers"** to clean residual folders left behind
  after uninstalling). Deletions go to the Recycle Bin.
- **Drivers** — installed drivers, devices in error, and the updates offered by Windows Update
  (nothing is installed: the button opens Windows Update).
- **Hardware** — an inventory of all your hardware: **disk health (SMART)**, **battery wear**,
  and every device (mouse, keyboard, monitors, GPU, audio, controllers, network). A **Live
  screen colors** card syncs compatible lights to the picture on the chosen monitor. For DPI,
  macros, and profiles, the "Software" button opens the vendor's app.
- **Network** — which apps use the Internet in real time, a throughput graph, an alert the
  first time a program connects, and blocking via the Windows firewall (with admin consent).
- **Local network** — an inventory of your network: reachable devices (IP, MAC address, vendor,
  NetBIOS/DNS name, random-MAC phone detection), the services each one leaves open (an exposed
  Telnet / SMB / remote desktop is flagged), and Wi-Fi security. Each device expands into a
  **deep scan** (200+ common ports) that identifies the service by its banner (HTTP server, TLS
  certificate name, SSH/FTP banner). It uses ARP discovery and ordinary TCP connections; it
  looks only at **your** network and never attacks, breaks, or spoofs anything. A 7-day
  **history** shows traffic per day and the most active apps. A **Network exposure** summary
  groups risky services (Telnet, FTP, remote desktop, file sharing, databases) and interfaces
  often shipped with **default credentials** (router, camera, printer) — flagged, never tested.
  A **network security score** (0–100, like the PC health score) sums up the exposure.
- **Proxy & VPN** — route **this PC's whole connection through a proxy**. Paste your **WebShare**
  API key to fetch your proxies, pick the server, and toggle it on/off. The proxy is set as the
  **Windows system proxy** (per-user, no admin rights, reversible), with a **local relay** that
  adds the proxy's authentication; browsers and most apps then go through it. Your key and
  credentials are **encrypted on this PC** (DPAPI) and never leave your machine; the proxy is
  restored at sign-in and cleanly removed when you quit the app. The page also **detects
  installed VPNs** (Hotspot Shield, NordVPN, Proton…) and can **launch** them. (Forcing 100% of
  packets, even from apps that ignore the system proxy, would need a VPN/TUN driver, outside
  this module.)
- **Security** — verifies the digital signature of everything that runs, starts at boot, or uses
  the network; antivirus and firewall status. VirusTotal link by hash.
- **Audit** — a **read-only** snapshot of the PC's security configuration (antivirus, firewall,
  UAC, remote desktop, SMBv1, Guest account, updates, disk encryption, **hosts file**, and
  **DNS servers**), the list of listening ports, and installed **browser extensions**
  (over-privileged ones are flagged). Each item links to the relevant Windows setting.
- **Vulnerabilities** — a **vulnerability scan of this PC**: missing Windows security patches,
  **end-of-life** software (Flash, QuickTime, old Java…), and **settings to harden** (SMBv1,
  LLMNR, NBT-NS, NTLMv1, remote desktop, Guest account, AutoRun). Each weakness offers a
  **one-click fix**, applied only after your consent (Windows UAC). A **"Fix everything"** button
  applies all the safe fixes at once, in a single UAC prompt. Read-only until you choose to fix.
- **Defenses** — **safe, non-offensive tests** of your protections; nothing attacks the network
  or another device. It **tests the antivirus** with the standard **EICAR** test file (harmless)
  and checks that it is neutralized; **actively confirms** which of this PC's services are open
  to the network (firewall + listening ports, verified by a real connection); explains **"what
  an attacker would try"** for each weakness, with the countermeasure; and offers a **deep audit
  of your own devices** (full port scan, service versions, TLS certificates, weak configs —
  Telnet, cleartext admin, exposed database, camera…), behind an **authorization checkbox**. It
  also checks whether a **password is compromised** in known breaches (Have I Been Pwned)
  without the password leaving the PC: only the first 5 characters of its SHA-1 hash are sent
  (**k-anonymity**). This is **active, read-only reconnaissance**: never an attack, denial of
  service, spoofing, or password-guessing against a device.
- **Monitoring** — background watch (even with the window closed). It alerts — log + notification
  balloon — when a **new unknown device** joins the network, when the **antivirus or firewall
  stops**, when a **new port opens** to the network, when **new persistence** appears (startup
  program, scheduled task, service, or a **new administrator account**), or when a **weekly deep
  network audit** finds a **new weakness** on a device (diff against a baseline). You can
  optionally enable a weekly automatic **cleanup** and **security report** (off by default). It
  only reads; it never changes a security setting.
- **Desktop** — the desktop-box actions and settings (see below).

## Live screen colors

In **Hardware**, turn on the "Live screen colors" switch. The **Main screen** button switches
between monitors. Five swatches show the colors left to right; the numbers in parentheses show
the LEDs or zones driven. The notification icon also opens **Screen lighting**. The setting is
kept across restarts.

Syncing uses Windows 11 Dynamic Lighting. If the card shows "Waiting for priority", open
**Windows Dynamic Lighting**, enable lighting, then put **Desktop App · Lighting** first under
**Background light control**. Computation is done locally on an 80 × 45 pixel sample of the
chosen monitor; images are never saved or sent. Protected content may appear black.

## The desktop boxes

- **Category boxes** — on first launch, the desktop is sorted automatically (Apps, Folders,
  Documents, Images, Audio & video, Scripts, Archives, System, Misc). A new file dropped on the
  desktop lands in the right box automatically.
- **Nothing is moved** — files stay in the Desktop folder. Desktop App simply hides Windows'
  original icon layer and restores it when you quit.
- **Free boxes** — drag any file or folder in (it's a reference; the file doesn't move). A free
  box can have an **auto-sort rule** (extensions or name keywords).
- **Folder portals** — a box that shows a folder's live contents. Dropping a file in it actually
  moves the file into that folder (undoable with Ctrl+Z in Explorer).
- **Recent files**, **task list**, **note**, and **clock** "widget" boxes.
- **Icon or list view**, type-to-filter, multi-select, keyboard shortcuts.
- **Quick search** (`Alt+Space`): boxes, Start menu, Documents, Downloads, a calculator
  (`12*7`), and a web search as the last result.
- **Saved layouts**, box **locking**, double-click the wallpaper to hide/show all boxes, and the
  real Windows context menu on every item. Boxes stay glued to the desktop — never in front of
  your windows, still visible with `Win+D`.

## Command line

```
DesktopApp.exe                  open the main window; if already running, bring it to front
DesktopApp.exe --background     start without opening the window (used at Windows startup)
DesktopApp.exe --hub            open the main window of the running instance
DesktopApp.exe --quit           cleanly close the running instance
DesktopApp.exe --search         open quick search
DesktopApp.exe --toggle         hide / show the boxes
DesktopApp.exe --menu           open the general menu under the mouse
DesktopApp.exe --settings       open box Settings
DesktopApp.exe --restore-icons  restore Windows icons (recovery after a crash)
```

Read-only CLIs also exist for the report and off-screen renders (`--report`, `--hub-shot`), and
elevated maintenance CLIs that only act after a UAC prompt (`--harden`, `--harden-all`,
`--boot-perf`).

## Files

- `DesktopApp.exe` — the application (portable, no installer). "Desktop App" shortcuts on the
  desktop and in the Start menu.
- `%AppData%\Desktop App\config.json` — boxes, positions, settings (`log.txt` alongside). This
  folder is **per-user and local**; it is never part of the repository.
- To uninstall: quit Desktop App, uncheck *Run at startup* in Settings, then delete that folder,
  the desktop shortcut, and `%AppData%\Desktop App`.

## Build

No SDK to install: the build uses the C# compiler shipped with Windows (.NET Framework 4.x).

```powershell
.\build.ps1
```

The script first closes the running instance (`--quit`), regenerates the icon if needed, then
produces `DesktopApp.exe`. To code-sign the result with a locally created, self-signed
certificate (adds the cert to this machine's trust stores — a UAC prompt), run:

```powershell
.\tools\sign.ps1
```

The lighting code needs the Windows 11 WinRT metadata at compile time. See the "Build" section
of [README.fr.md](README.fr.md) for the optional Dynamic-Lighting identity package.

## Source layout

| File | Role |
| --- | --- |
| `src/App.cs` | startup, box management, tray, layouts, main window, link to the Windows desktop |
| `src/Hub.cs`, `src/Ui.cs` | tabbed main window and UI building blocks (cards, buttons, switches) |
| `src/Loc.cs` | localization dictionary (6 languages) |
| `src/Booster.cs` | Accelerator tab: program memory, closing, Windows startup, boot impact |
| `src/Hardware.cs` | Hardware tab: SMART disk health, battery wear, device inventory (WMI), live screen colors |
| `src/CleanerPage.cs`, `src/Clean*.cs` | Cleaner tab and its engine (scan and delete, guardrails) |
| `src/Drivers.cs` | Drivers tab (installed drivers, devices in error, Windows Update) |
| `src/Network.cs` | Network tab (live connections, alerts, firewall blocking) |
| `src/Lan.cs` | Local network tab (ARP discovery, exposed ports, Wi-Fi audit) |
| `src/Proxy.cs` | Proxy & VPN tab: WebShare proxy list, authenticated local relay, Windows system proxy, VPN detection/launch; DPAPI-encrypted secrets |
| `src/Security.cs` | Security tab (Authenticode signatures, antivirus and firewall) |
| `src/Audit.cs` | Audit tab (PC security posture and listening ports, read-only) |
| `src/Vuln.cs` | Vulnerabilities tab (missing patches, EOL software, hardening, one-click fixes) |
| `src/Defenses.cs` | Defenses tab: safe tests (EICAR, active exposure, attack/defense teaching), deep read-only network audit, pwned-password check |
| `src/Watch.cs` | Monitoring tab and background watch engine |
| `src/Storage.cs`, `src/StoragePage.cs` | Storage tab (large files, SHA-256 duplicates, installed programs) |
| `src/Report.cs` | HTML security report generation |
| `src/SysTools.cs` | system measurements (CPU, memory, disk, network), localized formats |
| `src/BoxWindow.cs` | a box window (icons or list, selection, filter, drag & drop, tasks, clock) |
| `src/SearchWindow.cs` | quick search |
| `src/Settings.cs` | Settings window |
| `src/Shell.cs` | icons, Explorer context menu, file operations, recent files |
| `src/Model.cs` | configuration, categories, colors, rules |
| `src/Native.cs` | Windows API calls |
| `src/Dialogs.cs` | input box, scrollbar styling |
| `tools/make-icon.ps1` | draws the application icon |

## Known limitations

- Boxes are crisp at 100% display scale; across two monitors set to different scales, the
  secondary screen can look slightly blurry.
- The multi-select menu is simplified (open, move, remove, Recycle Bin); the full Windows menu
  is offered only for a single item.
- Search in Documents and Downloads stops at two levels of subfolders.
- A second small process (`DesktopApp.exe --guard`, the "guardian") watches the app: if it is
  force-killed (Task Manager, an optimizer…), the guardian restores the Windows icons and
  relaunches it. If both processes are killed at once, the desktop stays empty: relaunch Desktop
  App from the Start menu, or run `DesktopApp.exe --restore-icons`.
