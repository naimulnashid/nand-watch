# <img src="src/NandWatch.App/Assets/app-icon.svg" alt="NAND Watch app icon: a blue flash chip with a fill level, on a black tile" width="40" height="40" align="absmiddle"> NAND Watch

[![CI](https://github.com/naimulnashid/nand-watch/actions/workflows/ci.yml/badge.svg)](https://github.com/naimulnashid/nand-watch/actions/workflows/ci.yml)
[![Latest release](https://img.shields.io/github/v/release/naimulnashid/nand-watch)](https://github.com/naimulnashid/nand-watch/releases/latest)
[![MIT license](https://img.shields.io/github/license/naimulnashid/nand-watch)](LICENSE)
[![Website](https://img.shields.io/badge/website-live-2F80ED)](https://nand-watch-site.vercel.app/)

A Windows app that keeps a permanent history of each NVMe drive's own health
counters (bytes written, wear, spare blocks, temperature, errors) and turns it
into a life estimate, a projected end date and alerts. Local only: no network
calls, no account.

> **Status:** in active development, built for my own setup. Updates can change the history database and the life estimate, so back up the data folder before updating. It needs at least one NVMe drive; SATA and USB drives are not supported yet.

## Screenshots

Every figure below is invented: two "Example" drives from `nandwatch
demo-data`, nobody's real drives. `scripts\Capture-Readme.ps1` makes them again
when the app changes. Each shows in the theme your GitHub is set to. The
[project site](https://nand-watch-site.vercel.app/) draws every page live, on an invented history too.

<details open>
<summary><b>All drives</b>: each one's life used, pace, temperature and writes per day; free space as rings</summary>

<picture>
  <source media="(prefers-color-scheme: light)" srcset="docs/screenshots/overview-light.webp">
  <img src="docs/screenshots/overview.webp" alt="The Overview with all drives chosen in the sidebar, on invented data: two drives, each with cards for life used by writes, the drive's own wear estimate, pace with the years its rating is met, and temperature, over a line of data written per day; then free space with one ring per volume.">
</picture>

</details>

<details>
<summary><b>One drive</b>, chosen in the sidebar: life against the rating with the pace drawn ahead, written per day, temperature, free space, and a calendar of writes</summary>

<picture>
  <source media="(prefers-color-scheme: light)" srcset="docs/screenshots/drive-light.webp">
  <img src="docs/screenshots/drive.webp" alt="The Overview with one invented drive chosen: cards for life used, the drive's own estimate, pace and temperature, a Life chart of data written against its 150 TBW rating with dashed 30- and 90-day paces reaching it in 2030 and 2031, a line of data written per day, an hourly temperature line under its warning temperature, a free-space line, and an Activity heat map of writes per day in 26-week blocks.">
</picture>

</details>

<details>
<summary><b>Apps</b>: what each app wrote to and read from each drive, with the optional app tracer</summary>

<picture>
  <source media="(prefers-color-scheme: light)" srcset="docs/screenshots/apps-light.webp">
  <img src="docs/screenshots/apps.webp" alt="The Apps page on invented data: a search box with drive and range menus, a ranking of the ten apps that wrote most, a stacked chart of each day by app, and a table of nineteen apps with bytes written, bytes read and days active.">
</picture>

</details>

<details>
<summary><b>An app's page</b>: what it wrote and read by day, and the programs counted as it</summary>

<picture>
  <source media="(prefers-color-scheme: light)" srcset="docs/screenshots/app-light.webp">
  <img src="docs/screenshots/app.webp" alt="One app's page on invented data: cards for bytes written and read, in all and per active day, a line of bytes written per day, a heat map of its days, and the table of programs counted as it.">
</picture>

</details>

<details>
<summary><b>Events</b>: Windows' storage warnings and errors by disk, and unsafe shutdowns by day</summary>

<picture>
  <source media="(prefers-color-scheme: light)" srcset="docs/screenshots/events-light.webp">
  <img src="docs/screenshots/events.webp" alt="The Events page on invented data: storage warnings grouped under one drive and under two disks that are not among the drives it reads, and a table of unsafe shutdowns by day with Windows' record beside each drive's own counter.">
</picture>

</details>

<details>
<summary><b>Sync Status</b>: the last and next runs, the backup, alerts and the run log</summary>

<picture>
  <source media="(prefers-color-scheme: light)" srcset="docs/screenshots/sync-light.webp">
  <img src="docs/screenshots/sync.webp" alt="The top of Sync Status on invented data: the last good run on schedule, the next run, the last backup and the number of readings, an Alerts panel with two warnings that a drive ran hot, and the first rows of the run log.">
</picture>

</details>

## Features

- **An hourly history of every NVMe drive**, collected by a scheduled task
  that runs as you, without administrator rights and without a window. Each
  reading takes well under a second and keeps the drive's counters as it
  reported them, with the raw health page.
- **Two life figures, side by side**: data written against the drive's
  rated endurance (TBW), and the drive's own wear estimate. Never blended.
- **A projected end date** as a range, from the last 30 and 90 days of use,
  once there are two weeks of history.
- **Choose a drive in the sidebar** and every page follows it. Its Overview is its
  charts: data written against its rating with the
  pace drawn ahead to where it reaches it; written or read per day, where a day the
  PC was off is a true zero and a day nothing was recorded says "Not
  recorded"; temperature against the drive's warning; free space; and a
  calendar heat map of each day's writes. Each chart has its own range.
- **Your own name and rating** for any drive, set on its page: for a model the
  app has no endurance rating for, or a drive you want to call something else.
- **Free space** of every volume, as a ring that turns amber below 10% free.
- **What each app writes and reads**, per drive and per day, if you install the
  optional [app tracer](#apps): the ten that did most, each day by app, then all
  of them as a table or a grid of cards. Every app has a page of its own, where
  you can rename, recolour, hide or merge it.
- **Notifications** when a drive's health changes for the worse (a critical
  warning, spare running out, media errors, overheating, wear passing 80, 90
  and 100%), when it writes or reads far more in a day than it usually does, or
  when collection fails, from the hourly task itself: nothing needs to stay
  running. Each problem is announced once, and every alert is kept. With the app
  tracer, a heavy day's notification names the apps behind it.
- **Events**: storage warnings and errors from Windows' System log, grouped
  by disk, and unsafe shutdowns by day, Windows' record beside each drive's
  own count. Copied every hour, so they outlive the log.
- **Works behind Intel RST / VMD** for every drive whose health log Windows'
  storage driver will pass on, and records temperature, free space and the
  error log for those it will not. For those, an optional reader fetches the
  health log once a day (see [Intel RST](#intel-rst)).
- **A daily backup** of the history as one self-contained file, in a folder a
  cloud client can sync, so the history outlives a Windows reset.
- **Dark or light in one click, or Windows' theme**, zoom with Ctrl+Plus and Ctrl+Minus, an
  optional tray icon, pages that refresh when a reading lands.
- **A command line** (`nandwatch`) for the history and for diagnostics:
  `probe` reports how each drive can be read on this PC; `read` decodes one
  drive's health log.

## Installation and getting started

Requirements: Windows 10 version 2004 (build 19041) or later, or Windows 11,
on x64, with at least one NVMe drive. SATA and USB drives are listed as not
supported yet.

**From a release** (nothing else to install): download
`NandWatch-<version>-win-x64.zip` from
[Releases](https://github.com/naimulnashid/nand-watch/releases), extract it,
and in PowerShell, inside the extracted `NAND Watch` folder:

```powershell
powershell -ExecutionPolicy Bypass -File .\Install.ps1
```

**From source**, with the [.NET 10 SDK](https://dotnet.microsoft.com/download)
(10.0.100 or later), in PowerShell from a clone:

```powershell
powershell -ExecutionPolicy Bypass -File scripts\Install.ps1
```

Either way it installs the app and the collector into
`%LOCALAPPDATA%\Programs\NAND Watch` and the command line into its `cli`
subfolder, adds **NAND Watch** to the Start menu and to Settings > Apps >
Installed apps, sets the data folder, registers the hourly task and runs a
first collection. No administrator approval is needed, except for the two
optional parts: [Intel RST](#intel-rst) and [Apps](#apps).

**Keep the data folder off the Windows drive**, ideally in a folder a cloud
client backs up: that is what makes the history survive a reset. The default
is `D:\PersistentData\nand-watch`; choose another with `-DataDir`. If that
drive does not exist, or is the Windows drive, nothing is set and the app
asks for a folder when it first opens.

The working database is in the data folder's `live` folder. If a cloud client
syncs the data folder, move that database out of its sight and leave the
backup to be synced (exit the app first, tray icon included):

```powershell
& "$env:LOCALAPPDATA\Programs\NAND Watch\cli\nandwatch.exe" move-live D:\NandWatchLive
```

If the working database is ever missing, the next collection restores it from
the backup.

**Uninstall** from Installed apps, or with `Install.ps1 -Uninstall`. The
history in the data folder is never deleted; `-RemoveData` also removes
`%LOCALAPPDATA%\NAND Watch` (the pointer to the data folder, the settings
and the logs).

**After a Windows reset**, install again with `-DataDir` pointing at the same
folder. The drives keep their own lifetime totals, and the history continues
where it stopped.

## Configuration

No configuration file to edit. `settings.json` in the data folder names the
working database's folder once `move-live` has been used. The installer (or the app's first-run screen)
writes `%LOCALAPPDATA%\NAND Watch\location.json`, which names the data
folder; the app's settings are in `app-settings.json` beside it. Two
environment variables override the folders, for trying things on an invented
history; set both, or the real folders are used:

| Variable | Moves |
|---|---|
| `NANDWATCH_DATA_DIR` | The data folder (database and backup) |
| `NANDWATCH_LOCAL_DIR` | The local folder (`location.json`, settings, logs) |

No API keys, accounts or network settings: NAND Watch makes no network
requests.

## Usage

Open **NAND Watch** from the Start menu. It reads the drives when it opens;
**Sync now** reads them again, in full, and writes the backup. The sidebar chooses
one drive or all of them (Alt+1 to Alt+9), and a figure leads to its chart. The settings menu (the gear) has
the theme, zoom, notifications, the optional tray and start at login, and
the data and log folders. The tray icon, when it is on, is a small process of
its own; the window is another, which ends when it closes and gives its
memory back.

The installed command line is `%LOCALAPPDATA%\Programs\NAND Watch\cli\nandwatch.exe`.

```powershell
$nw = "$env:LOCALAPPDATA\Programs\NAND Watch\cli\nandwatch.exe"
& $nw stats              # each drive: latest reading, life used, pace, written per day, free space, recent runs
& $nw stats --days 30    # a longer daily line
& $nw collect            # collect now, as the hourly task does
& $nw where              # where the data, backup and logs are
& $nw move-live D:\NandWatchLive   # keep the working database there; --default puts it back
& $nw read               # decode every drive's health log now
& $nw probe              # how each drive can be read on this PC
& $nw apps --days 7      # what each app wrote and read, from the app tracer
& $nw alerts             # the alerts raised, newest first
& $nw notify-test        # show one sample notification
& $nw rst-show           # decode the Intel RST reader's latest report
```

In the daily line, `?` is a day with no reading, `off` a day the drive was
off, and `*` a day whose total includes writes from earlier, unrecorded hours.

**Try it on invented data**, without touching the real history:

```powershell
& $nw demo-data $env:TEMP\nandwatch-demo
$env:NANDWATCH_DATA_DIR = "$env:TEMP\nandwatch-demo\data"
$env:NANDWATCH_LOCAL_DIR = "$env:TEMP\nandwatch-demo\local"
& $nw stats
```

### Intel RST

Behind Intel RST (VMD), Windows passes some drives' health log on to a
standard account and refuses others. For those, an optional reader asks RST
directly, once a day. It runs with administrator rights, so it is installed
only when asked for, and it sends each drive one command: Get Log Page for the
health log.

Check what it reads first. In a release, the reader is
`rst\NandWatchRstReader.exe`; from a clone, build it as yourself (building
elevated would leave files in the clone that only an administrator can
change):

```powershell
dotnet publish src\NandWatch.RstReader -c Release -o C:\Temp\rst
```

Then, from an **elevated** terminal, run it once, and read what it wrote from
any terminal:

```powershell
& C:\Temp\rst\NandWatchRstReader.exe --out C:\Temp\rst\out
& $nw rst-show C:\Temp\rst\out\rst-health.json   # compare with HWiNFO or CrystalDiskInfo
```

Delete `C:\Temp\rst` afterwards: the raw report holds the drives' identifiers.
Then install it by running the installer again with `-RstReader` (one
administrator approval). It goes under `%ProgramFiles%\NAND Watch`, runs as
SYSTEM daily at 12:30, and **Sync now** runs it too. Uninstalling removes it,
with one more approval.

### Apps

A drive counts its bytes, not whose they were. Windows does know, through its
disk trace, which only an administrator may listen to. The optional app tracer
does that: run the installer again with `-AppTracer` (one administrator
approval). It goes under `%ProgramFiles%\NAND Watch App Tracer`, runs as SYSTEM
for as long as the PC is on, and keeps one small file of totals a day, which
the hourly collection takes in. Uninstalling removes it.

- Its history starts the day it is installed.
- **"Windows"** is what no app could be named for: the file system's own
  records, the registry, shadow copies, the page file. Most of what Windows
  writes on an app's behalf is given to that app.
- Programs that belong together are one app: Git's shell tools, the .NET
  compilers, a PC maker's helpers. An app's page lists its programs one by one.
- An app's icon is its program's own. Choose another picture with the pencil on
  the app's page; it is kept in a `logos` folder in the data folder.

### Why the figures can differ from other tools

HWiNFO and similar tools label binary units "TBytes" (2^40 bytes). NAND Watch
uses decimal terabytes (10^12 bytes), the unit drive endurance ratings are
stated in, so the same drive reads about 10% higher here.

## Tech stack and architecture

C# on .NET 10, WinUI 3 (Windows App SDK) for the app, SQLite through
Microsoft.Data.Sqlite.

```mermaid
flowchart LR
  T[Task: hourly and at sign-in] --> C[NandWatchCollector.exe]
  C -->|IOCTL_STORAGE_QUERY_PROPERTY, read-only| D[(NVMe drives)]
  R[Optional RST reader, SYSTEM, daily] -->|Get Log Page only| D
  R --> F[(Report file)]
  F --> C
  W[Windows' disk trace] --> P[Optional app tracer, SYSTEM, always on]
  P --> G[(One file a day)]
  G --> C
  C --> DB[(History: SQLite)]
  DB -->|once a day| B[(Backup: one file, data folder)]
  DB --> A[NandWatch.exe, the app]
  CLI[nandwatch] --> DB
```

- `NandWatch.Core` (plain .NET, no Windows APIs): the NVMe parsers, the
  history's schema, every calculation and every chart's range. Tested on any
  OS.
- `NandWatch.Windows`: the only code that calls Windows (`DeviceIoControl`
  on `\\.\PhysicalDriveN`, WMI, the event log, notifications) and the
  collector.
- `NandWatch.exe`, the app (WinUI 3, built entirely in code);
  `NandWatchCollector.exe`, what the task runs; `nandwatch`, the command
  line; `NandWatchRstReader.exe` and `NandWatchAppTracer.exe`, the two optional
  parts that run elevated. Each references no other code.

Drives are read through Windows' own storage driver: no extra driver is
installed.

## Security and privacy

- **Read-only.** The code can send a drive only Identify and Get Log Page
  requests, which change nothing. It never uses the pass-through interfaces
  that can send arbitrary commands, and a test fails the build if one appears.
- **No administrator rights**: the task runs as you, unelevated. The two
  exceptions are optional and installed only when you ask. The Intel RST
  reader sends a drive one command, Get Log Page, and is checked by a test that
  fails the build if it could send anything else. The app tracer listens to
  Windows' disk trace and sends a drive nothing.
- **Registry**: per user only. Notifications need an identity
  (`HKCU\Software\Classes\AppUserModelId\NaimulNashid.NandWatch`) and a
  `nandwatch:` link that opens the app when one is clicked; the link carries
  no command. Start at sign-in, when turned on, is a value under the Run key.
  Uninstalling removes all three.
- **Nothing leaves the PC.** No network access of any kind. The history is a
  local SQLite database; it is not encrypted, so it is as private as the
  folder it is in (and the cloud service syncing that folder, if any).
- **What is stored**: each drive's model, firmware and Windows' identifier
  for it, its health counters, temperatures and the free space of its
  volumes, and counts of Windows' storage events (never their message text).
  No file names, no file contents. With the app tracer, also which programs ran
  (their paths, and services by name) and how many bytes each wrote and read a
  day: that does say what you use the PC for. Without it, nothing here does.
- **Serial numbers** are masked in what the command line prints. The probe's
  raw `.bin` pages and the RST reader's report hold them in full: do not
  share those publicly.

To report a vulnerability, see [SECURITY.md](SECURITY.md).

## Development

From the repo root, in any shell. The whole solution, the app included, also
compiles on Linux and macOS as a check; the app and the collector only run on
Windows:

```bash
dotnet build NandWatch.slnx -c Release
dotnet test --project tests/NandWatch.Core.Tests/NandWatch.Core.Tests.csproj
```

Warnings are errors. Tests use invented pages and throwaway databases in the
temp folder. `nandwatch demo-data` makes an invented history to work against.

On Windows, in PowerShell from the repo root:

```powershell
powershell -ExecutionPolicy Bypass -File scripts\Package-Release.ps1   # the release zip, in artifacts\
powershell -ExecutionPolicy Bypass -File scripts\Capture-Readme.ps1   # the README's screenshots, from invented data
```

**The project site** is built with Astro, by `npm ci` and `npm run build` in
`site\`; see [site/README.md](site/README.md).

## Contributing, license and support

Contributions are welcome: see [CONTRIBUTING.md](CONTRIBUTING.md). Licensed
under the [MIT License](LICENSE). Third-party notices are in
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). Report problems in the
[issue tracker](https://github.com/naimulnashid/nand-watch/issues).
