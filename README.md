<div align="center">

<h1>
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/screenshots/logo-dark.png">
  <img src="docs/screenshots/logo-light.png" width="440" alt="ReTasked">
</picture>
</h1>

[![Release](https://img.shields.io/github/v/release/golab5234/ReTasked?label=release)](https://github.com/golab5234/ReTasked/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/golab5234/ReTasked/total?label=downloads)](https://github.com/golab5234/ReTasked/releases)
[![Licence: MIT](https://img.shields.io/badge/license-MIT-blue)](LICENSE)
[![Platform: Windows 10 / 11](https://img.shields.io/badge/platform-Windows%2010%20%2F%2011-blue)](#download)

**Record it once. Replay it any time.**

A small, free mouse and keyboard macro recorder for Windows 10 and 11.<br>
Record clicks and keys once, edit any step, and let ReTasked repeat them.

<a href="https://github.com/golab5234/ReTasked/releases/download/v0.7.1/ReTasked-0.7.1-slim-setup-x64.exe"><img src="docs/screenshots/button-installer.png" width="300" alt="Download the ReTasked installer for Windows 10 and 11, 4.1 MB"></a>
&nbsp;
<a href="https://github.com/golab5234/ReTasked/releases/download/v0.7.1/ReTasked-0.7.1-slim-portable-x64.zip"><img src="docs/screenshots/button-portable.png" width="300" alt="Download the portable ReTasked ZIP, 13 MB"></a>

Uses the free [Microsoft .NET Desktop Runtime 10](https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe). If your PC does not have it, ReTasked offers the download when you start it.

<img src="docs/screenshots/demo-record-play.gif" width="860" alt="Animation: in a farm game a person clicks Record, harvests six pumpkin plots, waits for them to grow back and clicks Stop. With Loop on, ReTasked plays three more rounds by itself until F12 is pressed.">

<kbd>F10</kbd> record &nbsp;&nbsp; <kbd>F9</kbd> play &nbsp;&nbsp; <kbd>F12</kbd> stop

**Free and open source** &nbsp;&middot;&nbsp; No account &nbsp;&middot;&nbsp; No ads &nbsp;&middot;&nbsp; No telemetry &nbsp;&middot;&nbsp; No administrator rights

[Version 0.7.1](https://github.com/golab5234/ReTasked/releases/tag/v0.7.1) is not signed yet, so Windows may show a warning. [What to expect and how to check your download](#windows-warnings-and-smart-app-control)

</div>

## Why ReTasked

### Fix one step, keep the rest

One key came too late? You do not have to record it all again. The editor lists every step in plain words, with the pauses between them. Click a step to change or delete it. Undo works too.

<img src="docs/screenshots/demo-edit-pause.gif" width="860" alt="Animation: a macro presses Q, W, E, R and F in a training game. A 750 ms pause before E breaks the combo. In the macro editor the pause is changed to 100 ms, Apply changes is clicked and all five hits land.">

### Wait for the screen, not for a timer

A fish bites when it wants, and a page loads when it is ready. Pick a point on the screen and its colour, and the macro waits until that colour appears.

<img src="docs/screenshots/demo-wait-colour.gif" width="860" alt="Animation: in a fishing game a macro casts the line, waits until a green sign appears at one point on the screen and reels in. The first fish bites after 1 second and the second after 3 seconds.">

### One key for each macro

Give a saved macro its own shortcut and start it from any program, without opening it first.

<img src="docs/screenshots/library.png" width="860" alt="The macro library: a list of five macros. Farm loop starts with F6, Fishing with F7 and Greeting in chat with Ctrl+Shift+G.">

<sub>The toolbar, editor and library in the pictures are the real ReTasked interface. The games are drawn examples. Before you use a macro in a game, [check that its rules allow it](#faq).</sub>

### More that comes with it

| Feature | What it does |
| --- | --- |
| **Loop and speed** | Repeat a macro a set number of times or until you stop it, from 0.25x to 8x speed. |
| **Auto clicker** | Choose the button, place, interval and number of clicks. Nothing to record. |
| **Your own shortcuts** | Change the keys for Record, Play, Stop and every toolbar button, and give your macros their own. |
| **Type text** | Add a text the macro types for you, in any language and with any keyboard layout. |
| **Follow a window** | Record clicks inside one window and they still land after the window moves. |
| **Simpler mouse path** | Remove needless mouse moves from a recording. Clicks, drags and pauses stay. |
| **Macro library** | Search, rename and duplicate your macros. Deleted ones go to a trash folder. |
| **TinyTask files** | Open your old `.rec` recordings and save them as ReTasked macros. |
| **English and Polish** | The whole program, the installer and every message are in both languages. Switch in Settings. |
| **Always a way out** | <kbd>F12</kbd> or moving the mouse into a screen corner stops playback, and held keys are released. |

## Common use cases

- **Forms and office work.** Record one pass through a form, an export or a renaming job, then repeat it. **Type text** fills in fields without the clipboard.
- **Games and programs that react to the screen.** The macro waits until a pixel has the colour of a bite, a ready skill or a finished loading bar. No guessed delays.
- **Timing of keys and shortcuts.** A combo or a key sequence runs too early or too late? Change that one delay in milliseconds and play it again.
- **Old TinyTask macros.** Open the `.rec` file, set the resolution and scaling it was recorded with, fix what no longer fits and save it as `.retask`.

## ReTasked vs TinyTask

| | ReTasked | TinyTask 1.77 |
| --- | --- | --- |
| Edit single steps and delays without a new recording | Yes | No [1] |
| Wait for a pixel colour | Yes | No |
| Clicks relative to a window | Yes | No |
| Opens TinyTask `.rec` files | Yes, and saves them as `.retask` | Yes, its own format |
| High DPI and modern resolutions | Works in physical pixels on every monitor | Toolbar enlarged for 1440p and 4K; positions are stored in scaled pixels [2] |
| Built-in auto clicker | Yes | No, only a recording in a loop |
| Compiles a macro to EXE | No | Yes |
| Size | 4.1 MB, needs .NET 10 | 36 KB, needs nothing |
| Official download | This repository only, with SHA-256 sums and build attestations | tinytask.net; other sites use similar names, and the download page lists no checksums |
| Source code | Open, MIT | Closed, freeware |

<sub>Checked in December 2026 on [tinytask.net](https://tinytask.net). "No" means that neither the site nor the revision history lists the feature. [1] The site also offers a separate "With Editor" build, which is not covered here. [2] Seen in recordings made at 150% scaling. ReTasked is not affiliated with TinyTask.</sub>

## Your first macro in one minute

1. [Download the installer](https://github.com/golab5234/ReTasked/releases/download/v0.7.1/ReTasked-0.7.1-slim-setup-x64.exe), start ReTasked and open a blank Notepad document.
2. Press <kbd>F10</kbd>. If a recording notice appears, read it and go back to Notepad.
3. Type `hello`, press Enter, then press <kbd>F10</kbd> again to finish.
4. Press <kbd>F9</kbd> and watch it type the line for you.

Want it ten times? Open **Options** on the toolbar and set **Repeat** to 10. Click **Save** to keep the macro.

## Download

ReTasked needs **Windows 10 (version 2004, build 19041) or newer, or any Windows 11, x64**.

> Tested on Windows 11 and, automatically, on Windows Server 2022. Not tested on a real Windows 10 PC yet.

**Slim**, uses the [.NET Desktop Runtime 10](https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe) (a free 60 MB download from Microsoft, once):

- [ReTasked-0.7.1-slim-setup-x64.exe](https://github.com/golab5234/ReTasked/releases/download/v0.7.1/ReTasked-0.7.1-slim-setup-x64.exe) - installer, 4.1 MB
- [ReTasked-0.7.1-slim-portable-x64.zip](https://github.com/golab5234/ReTasked/releases/download/v0.7.1/ReTasked-0.7.1-slim-portable-x64.zip) - portable, 13 MB

**Full**, brings its own .NET, for a PC without internet:

- [ReTasked-0.7.1-setup-x64.exe](https://github.com/golab5234/ReTasked/releases/download/v0.7.1/ReTasked-0.7.1-setup-x64.exe) - installer, 84 MB
- [ReTasked-0.7.1-portable-x64.zip](https://github.com/golab5234/ReTasked/releases/download/v0.7.1/ReTasked-0.7.1-portable-x64.zip) - portable, 105 MB

With [Scoop](https://scoop.sh):

```powershell
scoop install https://raw.githubusercontent.com/golab5234/ReTasked/main/packaging/scoop/retasked.json
```

With winget, once the package is accepted into the public catalogue (it is not there yet):

```powershell
winget install golab5234.ReTasked
```

The features are the same everywhere. The installer works for your Windows account only and adds a normal uninstall entry. For the portable version, extract the whole ZIP and open `ReTasked.exe`. Close ReTasked before you upgrade. To switch from an installed Full edition to Slim, uninstall Full and keep your data.

[What's new](CHANGELOG.md) &nbsp;|&nbsp; [Latest release](https://github.com/golab5234/ReTasked/releases/latest) &nbsp;|&nbsp; [All releases](https://github.com/golab5234/ReTasked/releases)

## Windows warnings and Smart App Control

ReTasked has no code signature yet, so SmartScreen may show a warning and Smart App Control may block the app. The project plans to apply for free signing through SignPath Foundation. The application has not been sent yet. See the [code signing policy](CODE_SIGNING.md) for the current status.

Keep Windows protections on. If Windows blocks ReTasked, read the [guidance for antivirus alerts](docs/ANTIVIRUS.md).

<details>
<summary>Verify file checksums and GitHub attestation</summary>

Open PowerShell in your download folder and run

```powershell
Get-FileHash .\ReTasked-0.7.1-slim-setup-x64.exe -Algorithm SHA256
```

Use your own file name in the command. Compare the whole hash with its entry in [SHA256SUMS-slim](https://github.com/golab5234/ReTasked/releases/download/v0.7.1/SHA256SUMS-slim), or in [SHA256SUMS](https://github.com/golab5234/ReTasked/releases/download/v0.7.1/SHA256SUMS) for the Full version. If they differ, do not run the file.

The [GitHub CLI](https://cli.github.com) shows where the file was built:

```powershell
gh attestation verify .\ReTasked-0.7.1-slim-setup-x64.exe --repo golab5234/ReTasked --signer-workflow golab5234/ReTasked/.github/workflows/slim.yml
gh attestation verify .\ReTasked-0.7.1-setup-x64.exe --repo golab5234/ReTasked --source-ref refs/tags/v0.7.1
```

Full builds come from the release tag. The Slim workflow checks that the application and installer sources match that tag before building. Attestations verify the origin of a file and do not guarantee its safety.

</details>

## Privacy

Your recordings stay on your PC. ReTasked always shows when it is recording or playing.

**Stop recording before you type a password**, or press <kbd>Pause</kbd> to pause keyboard recording. ReTasked skips password fields it recognises, but some apps report them late or not at all. Do not put passwords into a **Type text** action either: anyone who opens the macro file can read the text.

Update checks are off until you turn them on in **Menu > Settings > Updates**. Then ReTasked asks GitHub at most once a day, and you decide whether to download. More in [privacy details](PRIVACY.md) and [known limitations](SECURITY.md#known-limits).

## How to

<details>
<summary><b>Change a pause or a key</b></summary>

1. Click **Actions** on the toolbar and click the step after the pause.
2. On the right, type the new time in **Wait before this step**. 1000 ms is 1 second. Esc brings the old value back.
3. Click **Apply changes**, then **Save** on the toolbar to keep it.

Ctrl-click or Shift-click selects several steps, so you can change their pause or delete them together. Ctrl+Z takes the change back and Ctrl+Y repeats it. To replace a key, choose it from the list or click **Press a key**. **How long to hold** is the time between pressing and releasing it.

Mouse moves that follow each other are shown as one step. Click the arrow next to it to see and change its points.

</details>

<details>
<summary><b>Change where a click goes</b></summary>

1. Click **Actions** and click the step with the click. To add a new one, click **Mouse button** on the left.
2. Click **Point with the mouse**. The editor hides. Click the place on the screen.
3. Click **Apply changes**, then **Save** on the toolbar to keep it.

The program below does not get that click. Esc or the right mouse button cancels. It works for mouse moves too, and you can still type the pixels. If the macro works inside a window, the place has to be in that window.

</details>

<details>
<summary><b>Wait for a colour</b></summary>

1. Click **Actions**, click the step after which the macro should wait, then **Wait for colour** on the left.
2. Click **Pick on screen**, move the mouse over the spot without clicking and press Enter.
3. Click **Check now** to compare the colour, then **Apply changes**.

The time limit is 30 seconds unless you change it. After that the macro stops or goes on, as you choose. Fullscreen games and protected video may not be readable, and HDR can change colours. Versions before 0.4.0 refuse to play a macro with a colour wait.

</details>

<details>
<summary><b>Start a macro with its own shortcut</b></summary>

1. Click **Menu** on the toolbar and open **Macro library...**.
2. Select the macro, click **Shortcut...** and then the field, and press the keys.

The shortcut works in every program while ReTasked is running, but not while something is recorded or played. ReTasked refuses keys that type text, belong to Windows or are already used, and tells you why. A macro from someone else opens its preview the first time. After you approve it, the shortcut starts it at once until the file changes.

</details>

<details>
<summary><b>Let a macro type a text</b></summary>

1. Click **Actions**, click the step after which the text should be typed, then **Type text** on the left.
2. Write the text on the right, with new lines if you need them, and click **Apply changes**.

The text goes to the field that is active at that moment, about 400 characters per second. It does not use the clipboard. A new line presses Enter, which sends the message in many chats. Some games do not accept text sent this way.

</details>

<details>
<summary><b>Record clicks inside one window</b></summary>

1. Click **Options** and choose the window under **Target window**.
2. Turn on **Record positions inside this window** and record as usual.

Playback finds the window by its title and program and brings it to the front. If the title changes, for example with the open document, choose the window under **Target window** before you play. ReTasked does not click when the window is missing, minimised, covered or too small for the position. It stops and tells you why. The same happens to keys and typed text when another program becomes active, and to clicks you recorded outside the window. Dialogs of the same program count as the window.

Positions are pixels and do not scale. If the content of the window moves when you resize it, play the macro at the size it was recorded in. **Wait for colour** always uses a point on the screen.

</details>

<details>
<summary><b>Remove needless mouse moves</b></summary>

Click **Actions**, then **Simplify path...**. Enter how many pixels the path may change, and ReTasked shows how many events will stay. Select several steps first to simplify only a part. One Undo brings everything back. It is not available for recordings made in Game mode.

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

**Does it work on Windows 10?** Yes: Windows 10 x64, version 2004 (build 19041) or newer. Versions before 0.6.0 were built for Windows 11 only. The program is tested on Windows 11 and, automatically, on Windows Server 2022, but not on a real Windows 10 PC yet. Microsoft ended support for most Windows 10 editions in October 2025, so problems that exist only there may stay unfixed.

**Can I use macros in games?** Check the game's rules first. Some games block synthetic input or penalise automation. If macros are allowed but the mouse does not move, try Game mode and the Input Tester in Diagnostics. ReTasked uses Windows `SendInput` and has no kernel driver or hidden input mode.

**Can a macro from someone else start by itself?** No. Opening a file never plays it. The first time you play it, a preview shows every action, including the text it types and the window it clicks in, and asks for your approval.

**Can an older version play my new macros?** Yes, unless they type text or use window positions. Versions before 0.5.0 refuse to play those and do not skip the unknown actions.

**Why does playback pause in an administrator window?** Windows restricts input from apps running with fewer privileges. Run the target normally if possible. The optional elevated helper asks for consent each time. Only approve it when you started it yourself.

**How do I report a bug or suggest something?** In Diagnostics, select **Copy report**, review the redacted text and [open an issue](https://github.com/golab5234/ReTasked/issues/new/choose). For security issues, follow the [private reporting instructions](SECURITY.md).

<details>
<summary>Building from source</summary>

Needs the .NET SDK from `global.json` and Windows 10 or 11. NSIS 3.12 or newer (3.13.0 in CI) only for the installer.

```powershell
dotnet build ReTasked.slnx -c Release
powershell -NoProfile -ExecutionPolicy Bypass -File tools/verify.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools/build-installer.ps1
```

`verify.ps1` builds without warnings and runs the tests. `build-installer.ps1` publishes the program and writes the installer and the ZIP to `artifacts/release`. More in [CONTRIBUTING.md](CONTRIBUTING.md) and [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

</details>

## Licence

[MIT](LICENSE). Third-party components: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
