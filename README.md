<div align="center">

# ReTasked

**Record it once. Replay it any time.**

A small, free macro recorder for Windows 11. Farm, craft or fill in forms once,<br>
and ReTasked repeats your clicks and keys for you.

<a href="https://github.com/golab5234/ReTasked/releases/download/v0.4.0/ReTasked-0.4.0-slim-setup-x64.exe"><img src="docs/screenshots/button-installer.png" width="300" alt="Download the ReTasked installer for Windows 11, 4.2 MB"></a>
&nbsp;
<a href="https://github.com/golab5234/ReTasked/releases/download/v0.4.0/ReTasked-0.4.0-slim-portable-x64.zip"><img src="docs/screenshots/button-portable.png" width="300" alt="Download the portable ReTasked ZIP, 14 MB"></a>

Uses the free [Microsoft .NET Desktop Runtime 10](https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe). If your PC does not have it, ReTasked offers the download when you start it.

<img src="docs/screenshots/demo-record-play.gif" width="860" alt="Animation: in a farm game a person clicks Record, harvests six pumpkin plots, waits for them to grow back and clicks Stop. With Loop on, ReTasked plays three more rounds by itself until F12 is pressed.">

<kbd>F10</kbd> record &nbsp;&nbsp; <kbd>F9</kbd> play &nbsp;&nbsp; <kbd>F12</kbd> stop

**Free and open source** &nbsp;&middot;&nbsp; No account &nbsp;&middot;&nbsp; No ads &nbsp;&middot;&nbsp; No telemetry &nbsp;&middot;&nbsp; No administrator rights

[Version 0.4.0](https://github.com/golab5234/ReTasked/releases/tag/v0.4.0) is not signed yet, so Windows may show a warning. [What to expect and how to check your download](#windows-warnings-and-smart-app-control)

</div>

## Why ReTasked

### Fix one step, keep the rest

One key came too late? You do not have to record it all again. Every click, key and pause is a row you can change, move or delete. Undo works too.

<img src="docs/screenshots/demo-edit-pause.gif" width="860" alt="Animation: a macro presses Q, W, E, R and F in a training game. A 750 ms pause before E breaks the combo. In the macro editor the delay is changed to 100 and all five hits land.">

### Wait for the screen, not for a timer

A fish bites when it wants, and a page loads when it is ready. Pick a point on the screen and its colour, and the macro waits until that colour appears.

<img src="docs/screenshots/demo-wait-colour.gif" width="860" alt="Animation: in a fishing game a macro casts the line, waits until a green sign appears at one point on the screen and reels in. The first fish bites after 1 second and the second after 3 seconds.">

<sub>The toolbar and editor in the animations are the real ReTasked interface. The games are drawn examples. Before you use a macro in a game, [check that its rules allow it](#faq).</sub>

### More that comes with it

| Feature | What it does |
| --- | --- |
| **Loop and speed** | Repeat a macro a set number of times or until you stop it, from 0.25x to 8x speed. |
| **Auto clicker** | Choose the button, place, interval and number of clicks. Nothing to record. |
| **Your own shortcuts** | Change the keys for Record, Play, Stop and every toolbar button. |
| **Macro library** | Search, rename and duplicate your macros. Deleted ones go to a trash folder. |
| **TinyTask files** | Open your old `.rec` recordings and save them as ReTasked macros. |
| **Always a way out** | <kbd>F12</kbd> or moving the mouse into a screen corner stops playback, and held keys are released. |

## Your first macro in one minute

1. [Download the installer](https://github.com/golab5234/ReTasked/releases/download/v0.4.0/ReTasked-0.4.0-slim-setup-x64.exe), start ReTasked and open a blank Notepad document.
2. Press <kbd>F10</kbd>. If a recording notice appears, read it and go back to Notepad.
3. Type `hello`, press Enter, then press <kbd>F10</kbd> again to finish.
4. Press <kbd>F9</kbd> and watch it type the line for you.

Want it ten times? Open **Options** on the toolbar and set **Repeat** to 10. Click **Save** to keep the macro.

## Download

ReTasked needs **Windows 11 x64, version 25H2 or newer**.

| | Installer | Portable ZIP |
| --- | --- | --- |
| **ReTasked** (Slim) - uses the [.NET Desktop Runtime 10](https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe) on your PC | [**EXE, 4.2 MB**](https://github.com/golab5234/ReTasked/releases/download/v0.4.0/ReTasked-0.4.0-slim-setup-x64.exe) | [**ZIP, 14 MB**](https://github.com/golab5234/ReTasked/releases/download/v0.4.0/ReTasked-0.4.0-slim-portable-x64.zip) |
| **Full** - .NET included, for a PC without internet or without .NET | [EXE, 85 MB](https://github.com/golab5234/ReTasked/releases/download/v0.4.0/ReTasked-0.4.0-setup-x64.exe) | [ZIP, 105 MB](https://github.com/golab5234/ReTasked/releases/download/v0.4.0/ReTasked-0.4.0-portable-x64.zip) |

Both have the same features, in English and Polish. The .NET runtime is a free 60 MB download from Microsoft that you install once.

- **Installer** - adds a Start menu shortcut and a normal uninstall entry. It installs for your Windows account only.
- **Portable ZIP** - extract the whole archive to a folder and open `ReTasked.exe`. Keep the other files next to it.
- **Upgrading** - close ReTasked first. To switch from an installed Full edition to Slim, uninstall Full and keep your data.

[What's new](CHANGELOG.md) &nbsp;|&nbsp; [All releases](https://github.com/golab5234/ReTasked/releases)

## Windows warnings and Smart App Control

ReTasked has no code signature yet. SmartScreen may show a warning, and Smart App Control may block the app. Keep Windows protections on. If Windows blocks ReTasked, [read the guidance for antivirus alerts](docs/ANTIVIRUS.md).

You can check that your file is the one published here. Open PowerShell in your download folder and run

```powershell
Get-FileHash .\ReTasked-0.4.0-slim-setup-x64.exe -Algorithm SHA256
```

Use your own file name in the command. Compare the whole hash with its entry in [SHA256SUMS-slim](https://github.com/golab5234/ReTasked/releases/download/v0.4.0/SHA256SUMS-slim), or in [SHA256SUMS](https://github.com/golab5234/ReTasked/releases/download/v0.4.0/SHA256SUMS) for the Full version. If they differ, do not run the file.

<details>
<summary>Verify where the file was built with the GitHub CLI</summary>

```powershell
gh attestation verify .\ReTasked-0.4.0-slim-setup-x64.exe --repo golab5234/ReTasked --signer-workflow golab5234/ReTasked/.github/workflows/slim.yml
gh attestation verify .\ReTasked-0.4.0-setup-x64.exe --repo golab5234/ReTasked --source-ref refs/tags/v0.4.0
```

Full builds come from the release tag. The Slim workflow checks that the application and installer sources match that tag before building. Attestations verify the origin of a file and do not guarantee its safety.

</details>

## Privacy

Your recordings stay on your PC. ReTasked always shows when it is recording or playing.

**Stop recording before you type a password**, or press <kbd>Pause</kbd> to pause keyboard recording. ReTasked skips password fields it recognises, but some apps report them late or not at all.

Update checks are off until you turn them on in **Menu > Settings > Updates**. Then ReTasked asks GitHub at most once a day, and you decide whether to download. More in [privacy details](PRIVACY.md) and [known limitations](SECURITY.md#known-limits).

## How to

<details>
<summary><b>Change a pause or a key</b></summary>

1. Click **Actions** on the toolbar and select the key or click after the pause.
2. Type the new time in **Delay (ms)** and press Enter. Esc brings the old value back.
3. Click **Apply macro**, then **Save** on the toolbar to keep it.

Ctrl-click or Shift-click selects several rows, so you can change their delay or delete them together. Ctrl+Z takes the change back and Ctrl+Y repeats it. To replace a key, choose it from the list or click **Press a key**. **Hold (ms)** is the time between pressing and releasing it.

</details>

<details>
<summary><b>Wait for a colour</b></summary>

1. Click **Actions**, choose **Wait for colour** in the list and click **Insert after**.
2. Click **Point**, move the mouse over the spot without clicking and press Enter.
3. Click **Test** to compare the pixel now, then **Apply macro**.

The time limit is 30 seconds unless you change it. After that the macro stops or goes on, as you choose. Fullscreen games and protected video may not be readable, and HDR can change colours. Versions before 0.4.0 refuse to play a macro with a colour wait.

</details>

<details>
<summary><b>Change the shortcuts</b></summary>

Click **Menu** on the toolbar, open **Settings...** and choose **Shortcuts**. Click a shortcut and press the new keys. Esc cancels, Delete or Backspace turns it off, and **Reset** brings back the default. ReTasked refuses shortcuts that type text, belong to Windows or are already used, and tells you why.

The emergency stop is a single key such as F12. If you turn it off, the screen-corner stop stays on.

</details>

<details>
<summary><b>Open a TinyTask recording</b></summary>

Open the `.rec` file, enter the screen resolution and scaling it was recorded with, and check the preview before you play it. Save a copy as `.retask`. ReTasked is an independent project and is not affiliated with TinyTask.

</details>

<details>
<summary><b>Get the toolbar out of the way</b></summary>

Click the minus sign to minimize it and restore it from the tray or taskbar. To make it smaller, click **Menu** and turn off **Show labels under icons**.

</details>

## FAQ

**Why are there two sizes?** The small one uses the .NET runtime installed in Windows. The Full version carries its own copy, so it is larger but needs nothing else.

**Is it really free?** Yes. ReTasked is open source under the [MIT licence](LICENSE), with no paid version.

**Does it work on Windows 10?** No. It needs Windows 11 x64, version 25H2 or newer.

**Can I use macros in games?** Check the game's rules first. Some games block synthetic input or penalise automation. If macros are allowed but the mouse does not move, try Game mode and the Input Tester in Diagnostics. ReTasked uses Windows `SendInput` and has no kernel driver or hidden input mode.

**Why does playback pause in an administrator window?** Windows restricts input from apps running with fewer privileges. Run the target normally if possible. The optional elevated helper asks for consent each time. Only approve it when you started it yourself.

**How do I report a bug or suggest something?** In Diagnostics, select **Copy report**, review the redacted text and [open an issue](https://github.com/golab5234/ReTasked/issues/new/choose). For security issues, follow the [private reporting instructions](SECURITY.md).

## Code signing policy

The project plans to apply for code signing through SignPath Foundation. See the [code signing policy](CODE_SIGNING.md) for the current status and approval process.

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
