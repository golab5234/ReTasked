# ReTasked

Open source macro recorder and player for Windows 11 x64, a successor to TinyTask: record what you do with the keyboard and mouse, play it back, loop it, change the speed. Hotkeys are yours to choose, the emergency stop always works, and nothing is hidden: while the program records or plays it says so.

ReTasked is not affiliated with TinyTask.

**Version 0.2.0 is an unsigned pre-release.** See "Windows warnings and Smart App Control" below.

## Download

Get `ReTasked-<version>-setup-x64.exe` from the [Releases page](https://github.com/golab5234/ReTasked/releases). It installs for the current user only, without administrator rights (into `%LOCALAPPDATA%\Programs\ReTasked`), adds a Start Menu shortcut and removes cleanly. A portable ZIP (`ReTasked-<version>-portable-x64.zip`) is available on the same page.

Requirements: Windows 11 x64 (25H2 or newer). No .NET installation is needed, the runtime is included.

## What it does

- Record keyboard and mouse input, play it back, loop it, change the speed.
- Default hotkeys: **F10** record, **F9** play, **F12** emergency stop (all can be changed). The mouse corner failsafe is on by default.
- A compact capsule bar that stays out of the way; OLED-friendly (dims and hides when idle).
- Opens TinyTask `.rec` files (import dialog with a preview; imported macros are untrusted until you accept the preview) and saves its own `.retask` files.
- Autoclicker.
- Keys typed into password fields are not recorded. If the program cannot tell, it does not record keys at all.
- Diagnostics window with an Input Tester and a redacted report you can paste into a bug report.
- Optional elevated input helper for windows that run as administrator; it starts only after you agree, every time.
- Search the macro library and edit actions and delays on a timeline.
- Change the interface size, theme and language (Polish or English) in Settings.
- Review playback notifications in Settings. Stop playback from the tray menu.

Under **Settings > Updates**, choose stable releases or include beta releases to hear about pre-releases. Checks are off by default. If enabled, ReTasked checks GitHub at most once a day and shows release notes in Settings. You decide whether to open GitHub and download an update. See [Privacy](PRIVACY.md) and the [changelog](CHANGELOG.md).

## FAQ

**Does it work in games?** Often, but not always. ReTasked sends input with the standard Windows `SendInput` call. Games and anti-cheat systems can see that such input is injected. Some games ignore it, some kick you for it. For games that read the mouse differently there is "Game mode" and the Input Tester in Diagnostics ("the mouse does not move in a game" is the classic TinyTask problem). Use it only where the game's rules allow macros; a ban is your risk, not ours.

**Why is there no kernel driver and no "incognito" mode?** Because drivers (Interception, ViGEmBus) break anti-cheat protected games and need a signature we should not ask users to trust, and because hiding input injection is a trust problem for a tool that watches your keyboard. ReTasked will never add either. A request for them will be declined.

**Which anti-cheats are a problem?** Kernel-level anti-cheats (for example Vanguard, Easy Anti-Cheat, BattlEye, FACEIT) may flag or block any automation. Do not use ReTasked with games that forbid it. Offline and single-player use is the safe case.

**Does it send my keystrokes anywhere?** No. There is no telemetry and no account. See [PRIVACY.md](PRIVACY.md).

**It runs in a window "as administrator" and ignores my macro.** Windows blocks input from a normal program into an elevated one. Start the elevated helper when the program offers it (you agree each time), or run the target without administrator rights.

**How do I report a bug?** Open Diagnostics, click "Copy report", and use the bug form on the [issues page](https://github.com/golab5234/ReTasked/issues/new/choose). The report is redacted (no key history, no file names from your folders).

## Windows warnings and Smart App Control

Version 0.x is not signed yet, so Windows is cautious:

- **SmartScreen** may show "Windows protected your PC" for a new, unsigned program. This also happens for signed programs for several weeks after they appear. Choose "More info" > "Run anyway" only after checking the download (below).
- **Smart App Control (SAC)** is a Windows 11 protection that blocks unsigned programs it does not know. If SAC is on, an unsigned ReTasked may not start ("Part of this app has been blocked"). There is no per-app exception. Turning SAC off cannot be undone without a Windows reset and we do **not** ask you to do it. Until a signature exists, ReTasked is for computers with SAC off or in evaluation mode. See [CODE_SIGNING.md](CODE_SIGNING.md) for the plan to get a free signature.
- Antivirus programs sometimes flag macro tools. See [docs/ANTIVIRUS.md](docs/ANTIVIRUS.md). We never ask you to disable Defender or add exclusions.

Check a download before you run it:

```powershell
Get-FileHash .\ReTasked-0.1.0-setup-x64.exe -Algorithm SHA256
gh attestation verify .\ReTasked-0.1.0-setup-x64.exe --repo golab5234/ReTasked
```

The first command must print the hash listed in `SHA256SUMS` on the release page. The second proves that GitHub Actions built the file from this repository.

## Code signing policy

Free code signing is planned from SignPath.io (certificate by SignPath Foundation). The policy, the team roles and the current stage are in [CODE_SIGNING.md](CODE_SIGNING.md). Until a signature exists every release says "UNSIGNED" in its notes.

## Building from source

Needs the .NET SDK from `global.json` and Windows 11. NSIS 3.12 or newer (3.13.0 in CI) only for the installer.

```powershell
dotnet build ReTasked.slnx -c Release
powershell -NoProfile -ExecutionPolicy Bypass -File tools/verify.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools/build-installer.ps1
```

`verify.ps1` builds without warnings and runs the tests. `build-installer.ps1` publishes the program and writes the installer and the ZIP to `artifacts/release`. More in [CONTRIBUTING.md](CONTRIBUTING.md) and [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

## Licence

[MIT](LICENSE). Third-party components: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
