# HallaStats Replay Uploader

A small Windows tray app for Brawlhalla players. It watches your `BrawlhallaReplays` folder and uploads each new
`.replay` file to [hallastats.app](https://hallastats.app), where it becomes a match breakdown on your profile (KO
timeline, Match Score, habits).

**[Download for Windows (HallaStats-Uploader.exe)](https://github.com/GLouco/hallastats-uploader/releases/latest/download/HallaStats-Uploader.exe)**
· Windows 10/11 (64-bit) · [all releases](https://github.com/GLouco/hallastats-uploader/releases)

> **Zero impact on FPS or gameplay.** It sits idle in your system tray while you play. It never injects into, reads
> memory from or touches Brawlhalla. It only wakes up for a split second after a match ends to upload the tiny `.replay`
> file the game just saved.
>
> **100% open source and verifiable: not a virus, not a cheat.** Every line of C# is right here, mainly
> [`src/Engine.cs`](src/Engine.cs) and [`src/Api.cs`](src/Api.cs). It has no access to your Discord or Steam login.
> Every release exe is compiled by [GitHub Actions](.github/workflows/release.yml) from this source, with a
> `SHA256SUMS.txt` and a signed build-provenance attestation you can check yourself.

## What it does

- Watches **one folder**: your Brawlhalla replay folder (`%USERPROFILE%\BrawlhallaReplays` by default; you can pick
  another in Settings).
- When the game finishes writing a new `.replay` file, it reads that file and uploads it to `https://hallastats.app`
  with your personal upload token.
- Shows a tray icon with its status, your Elo and how many matches it has uploaded.
- **From v1.0.0** it can also open HallaStats in its own window, show overlays on top of the game, and scout opponents:
  while Brawlhalla is in front it looks at small parts of the screen to read the player names on the loading screen and
  notice the result screen. The pictures stay in memory and are never saved or uploaded; the names are sent to
  `https://hallastats.app` to look up their stats. The text that was read is kept in `scout-log.txt` in the app's own folder on
  your PC, to find out why a name came out wrong. Settings turns auto-scouting and the result panels off.

## Security & privacy

- **It never touches the game.** It doesn't open, scan, hook, inject into or read the memory of `Brawlhalla.exe` (or any
  other process). It reads `.replay` files with ordinary file APIs, and the scouting in v1.0.0 only sees what is on your
  screen, like a screenshot tool does.
- **It never reads your Discord or Steam login.** The only credential it has is the HallaStats upload token you paste
  into it. That token can only upload replays to your HallaStats account; you can revoke it on the site at any time.
- **It only talks to hallastats.app** (and the storage upload link the site hands it for each file), and to GitHub to see
  whether a newer version is out. That check sends nothing about you, and Settings can turn it off.
- **Read the code yourself.** The parts that matter most:
  - [`src/Engine.cs`](src/Engine.cs): the folder watcher and the upload loop (which files are picked up, when, and what
    is sent).
  - [`src/Api.cs`](src/Api.cs): every network request the app makes (`/api/uploader/me`, `/preflight`, `/complete`,
    the file upload, the stats look-ups and the update check).
  - [`src/Config.cs`](src/Config.cs): what it saves on your PC (see below).
- Every release exe is built by [GitHub Actions](.github/workflows/release.yml) from this source, with a
  `SHA256SUMS.txt` and a signed build-provenance attestation. To check a download:

  ```powershell
  Get-FileHash .\HallaStats-Uploader.exe -Algorithm SHA256   # compare with SHA256SUMS.txt on the release
  gh attestation verify .\HallaStats-Uploader.exe --repo GLouco/hallastats-uploader
  ```

Files it keeps in `%APPDATA%\HallaStatsUploader`: `config.json` (your token, folder and toggles), `uploaded-hashes.json`
(fingerprints of files already uploaded, so nothing is sent twice) and `log.txt`. Delete that folder to reset it.

The program itself lives in `%LocalAppData%\HallaStats\HallaStatsUploader.exe` (see Setup step 2), and the only other
thing it writes is the optional `HallaStatsUploader` value under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`
for **Start with Windows**. To remove it completely: untick Start with Windows, Quit, then delete both folders.

## Setup (2 minutes)

1. **Get your token.** Go to [hallastats.app/uploader](https://hallastats.app/uploader), sign in with Discord and press
   **Generate token**. Copy it (it's only shown once).
2. **Download and run** [`HallaStats-Uploader.exe`](https://github.com/GLouco/hallastats-uploader/releases/latest/download/HallaStats-Uploader.exe).
   No installer: the first time it runs it copies itself to `%LocalAppData%\HallaStats\HallaStatsUploader.exe` and runs
   from there, so you can delete the download afterwards. Downloading a newer version and running it replaces the
   installed copy the same way.
   - *Windows SmartScreen:* while we're in open beta the exe isn't code-signed yet, so Windows may say "Windows
     protected your PC". Click **More info → Run anyway**. If you'd rather not, build it yourself from this source
     (below).
3. **Paste the token** into the Settings window that opens, check the replay folder says *Folder found* (or press
   **Find automatically** / **Browse…**), press **Test connection**, then **Save**.
   From v1.0.0 the app then says *Connected! Auto-uploader is active*, and its window always shows the live state: a green
   *Watching replays folder* with the folder, or what is wrong (paused, not connected, folder not found).
4. **Play Brawlhalla.** Each finished match uploads a few seconds after the game saves the replay, and shows up on your
   HallaStats profile once it's analysed.

It runs quietly in your tray and **starts with Windows** by default, so you never have to think about it again. Untick
**Start with Windows** in the tray menu to turn that off; it stays off.

### Tray menu

Status (Connected / Uploading / Idle, your Elo and current ranked session) · **Upload latest replay** · **Scan folder
now** · **Backfill older replays…** (shows progress and stops a running one) · **Open HallaStats** · **Open replay folder** · **Settings…** · **Pause uploads** ·
**Start with Windows** · **Upload notifications** · **Quit**.

## How it works

- On first run it notes every replay already in the folder and does **not** upload those. Use *Upload latest replay*,
  *Backfill older replays…* or the main window's **Upload existing replays…** button if you want them. That scans your
  replay folder (or one you pick), newest first, skips empty files and anything already on HallaStats, and shows a
  counter. New matches go ahead of it. If you stop it or quit, start it again: finished files are skipped.
- New files are picked up by a folder watcher (plus a scan at start-up). A file is only uploaded once it has stopped
  changing for 3 seconds and no other program still has it open for writing, so half-written replays are never sent.
- For each file: SHA-256 of its bytes → skipped if this PC already uploaded it → `POST /api/uploader/preflight` (the
  site says "already have it", or hands out a one-time storage upload link) → `PUT` the bytes → `POST
  /api/uploader/complete` (the site checks the hash, reads the replay and queues it for analysis).
- Errors back off from 5 seconds up to 5 minutes. A revoked token shows "Token rejected" in the menu.

## Build from source

You need Windows and the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
git clone https://github.com/GLouco/hallastats-uploader
cd hallastats-uploader
.\build.ps1          # -> dist\HallaStats-Uploader.exe (self-contained, same as the release)
.\build.ps1 -Small   # -> dist-small\HallaStats-Uploader.exe (~300 KB, needs the .NET 10 Desktop Runtime)
```

### Updates

The app looks at this repository's [latest release](https://github.com/GLouco/hallastats-uploader/releases/latest) 30
seconds after it starts and every 6 hours ([`src/Updater.cs`](src/Updater.cs)); "Check for updates" in the tray menu does
it right away. Nothing is downloaded until you press **Install & Restart**. The new exe goes to `%TEMP%` and has to match
both `SHA256SUMS.txt` and the digest GitHub shows for it. If it doesn't, it is deleted and never run. If it does, it
replaces the installed copy and starts again; your token, settings and upload history stay.

`.\build.ps1` writes `dist\HallaStats-Uploader.exe` and its `SHA256SUMS.txt`. A release needs both files, under those names.

### Testing

- `HallaStats-Uploader.exe --selftest 20` runs the watcher and uploader with no UI for 20 seconds and writes
  `selftest.json` next to the config.
- Add `--backfill` to `--selftest` to upload the files that were already in the folder too.
- `python tests/status.py <exe> <empty folder>` connects the app to a fake site on this PC by pressing its buttons, and
  checks what the window says at each step.
- `--test-setup <folder>` saves pictures of the setup banner and the status badge in each state.
- `--portable` (or `--no-install`) runs the exe where it is: no copy to `%LocalAppData%` and no automatic Start with
  Windows. Builds run from `bin\Debug` / `bin\Release` or under a debugger behave the same way.
- Set the `HALLASTATS_UPLOADER_HOME` environment variable to use a different settings folder; `SiteUrl` in its
  `config.json` can point the app at a local test server. The default is always `https://hallastats.app`. Such a copy
  installs into `app\` in that folder and leaves the real app and Start with Windows alone.
- `tests\updater.py` runs the update from start to finish against a fake GitHub on this PC.

## Linux

Unpack `HallaStats-Uploader-linux-x64.tar.gz` and run `./install.sh` (current user only, no root), then open **HallaStats
Replay Uploader** from your app menu. `./install.sh --uninstall` removes it.

- 64-bit Intel/AMD, GTK 3 and glibc 2.38 or newer (Ubuntu 24.04+, Debian 13+, Fedora 39+, current Arch). No .NET needed.
- The replay folder is inside Brawlhalla's Proton prefix:
  `<Steam library>/steamapps/compatdata/291550/pfx/drive_c/users/steamuser/BrawlhallaReplays`. *Find automatically* looks
  in every Steam library, including Flatpak and Snap Steam.
- The tray icon needs a desktop that shows AppIndicators (GNOME needs an extension). Without one, start the app again to
  get the window back. `--headless` runs with no window at all.
- Settings, token and log are in `~/.config/HallaStatsUploader`.
- Build it with `./build-linux.sh` (needs the .NET 10 SDK, clang and zlib headers). The code is in [`linux/`](linux); the
  watcher and uploader are the same files as the Windows app.

## License

[MIT](LICENSE). HallaStats is a fan project and isn't affiliated with Blue Mammoth Games or Ubisoft.
