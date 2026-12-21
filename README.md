# ReTasked - Mouse and keyboard macro recorder for Windows 11

Record a task once, edit individual clicks or keystrokes, then replay it at your own speed. ReTasked is free and open source. Your recordings stay on your PC.

| Windows 11 x64 | Installer | Portable ZIP |
| --- | --- | --- |
| **Full** - includes .NET | **[Download EXE (85 MB)](https://github.com/golab5234/ReTasked/releases/download/v0.2.5/ReTasked-0.2.5-setup-x64.exe)** | [Download ZIP (105 MB)](https://github.com/golab5234/ReTasked/releases/download/v0.2.5/ReTasked-0.2.5-portable-x64.zip) |
| **Slim** - requires [.NET Desktop Runtime 10 x64](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) | **[Download EXE (4.2 MB)](https://github.com/golab5234/ReTasked/releases/download/v0.2.5/ReTasked-0.2.5-slim-setup-x64.exe)** | [Download ZIP (14 MB)](https://github.com/golab5234/ReTasked/releases/download/v0.2.5/ReTasked-0.2.5-slim-portable-x64.zip) |

[Version 0.2.5](https://github.com/golab5234/ReTasked/releases/tag/v0.2.5) is **unsigned**. [Check your download and read about Windows warnings](#windows-warnings-and-smart-app-control).

![ReTasked 0.3.0 toolbar preview with Record, Play, Loop, Speed, Actions, Minimize and Close. Default shortcuts are F10 to record, F9 to play and F12 to stop.](docs/screenshots/retasked.png)

**Preview of 0.3.0** - The screenshots show the upcoming toolbar and editor. The downloads above are for 0.2.5.

## Download

Choose **Full** if you are unsure. Choose **Slim** if you already have the Windows x64 .NET 10 Desktop Runtime installed. Both offer the same features in English and Polish on **Windows 11 x64 (25H2 or newer)**.

Close ReTasked before upgrading. When switching from Full to Slim, uninstall Full first and keep your data, or extract the Slim ZIP into a new folder.

- **Installer** - Choose this for a Start menu shortcut and a standard uninstall entry. It installs for your Windows account without administrator rights.
- **Portable ZIP** - Extract the entire archive and open `ReTasked.exe` from the extracted folder. Keep the other files alongside it.

[All releases](https://github.com/golab5234/ReTasked/releases) &nbsp; | &nbsp; [What's new](CHANGELOG.md) &nbsp; | &nbsp; [Full checksums](https://github.com/golab5234/ReTasked/releases/download/v0.2.5/SHA256SUMS) &nbsp; | &nbsp; [Slim checksums](https://github.com/golab5234/ReTasked/releases/download/v0.2.5/SHA256SUMS-slim)

## Try your first macro in Notepad

1. Start ReTasked, finish or skip the introduction, then open a blank Notepad document.
2. Press <kbd>F10</kbd> to record. If a recording notice appears, read it and return to Notepad.
3. Type `no`, pause briefly, then type `tes`. Press <kbd>F10</kbd> again to finish recording.
4. Press Enter to start a new line. With Notepad still in front, press <kbd>F9</kbd>. You should see `notes` appear again, including the pause.

**Press <kbd>F12</kbd> to stop playback.** You can also use the tray menu. The screen-corner stop is on by default.

## Fix a pause without recording again

Click the pencil icon (**Actions**) and select the **T** key. Change **Delay (ms)** from `750` to `100`. In 0.2.5, click **Update action**. In 0.3.0, press Enter or leave the field to save the edit. Esc restores the field.

Click **Apply macro** and replay it in Notepad. The pause before T is shorter, while the key stays down for the same amount of time. Use **Save** on the toolbar to keep the edited macro.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/screenshots/editor-dark.png">
  <img src="docs/screenshots/editor-light.png" alt="The action editor shows the keys for notes. T is selected with a 750 ms delay and a 65 ms hold.">
</picture>

### New in the 0.3.0 preview

- **Edit several rows.** Ctrl-click individual rows or Shift-click a range. Change their delay or click **Delete**. Undo the whole change with Ctrl+Z and redo it with Ctrl+Y.
- **Change a key.** Choose a name from the list or click **Press a key**. You have six seconds to press a key, including Esc, Tab or Enter. A simple press appears as one row. **Hold (ms)** sets the time between pressing and releasing it.
- **Minimize without leaving your app.** Click the minus sign. Restore from the tray or taskbar. If another app is active, the first taskbar click can activate ReTasked and the second minimizes it. Win+Down targets the active window.
- **Hide or show button names.** Open the three-dot menu and toggle **Show labels under icons**. Minimize and Close stay visible.

### In development (not released yet)

- **Change the shortcuts.** Open **Settings**, then **Shortcuts**. Click a shortcut and press the new keys. Esc cancels, Delete or Backspace turns it off, and **Reset** brings back the default. Shortcuts that would type text, belong to Windows (the Windows key, Ctrl+Alt) or repeat another shortcut are refused with the reason. The emergency stop is a single key such as F12. If you turn it off, the screen-corner stop stays on.
- **Wait for a colour.** In the action editor, choose **Wait for colour** and click **Insert after**. Click **Point**, move the mouse over the spot without clicking and press Enter. Playback waits until that pixel has the colour, up to a time limit (30 seconds by default), then stops or continues as you choose. **Test** checks the pixel now. Fullscreen games and protected video may not be readable, and HDR can change colours. ReTasked versions before this one refuse to play a macro with a colour wait.

## More ways to use ReTasked

- **Reuse TinyTask recordings.** Open a `.rec` file, enter the original screen resolution and scaling, then review the preview before playback. Save a copy as `.retask`. ReTasked is an independent TinyTask alternative and is not affiliated with TinyTask.
- **Repeat a sequence.** Set a repeat count and playback speed. Search your macro library to reuse or duplicate a recording.
- **Repeat one click.** In **Options**, choose a mouse button, position, interval and number of clicks for the built-in auto clicker.

## Privacy and updates

No account, advertising or telemetry. ReTasked shows when it is recording or playing. **Stop recording before entering passwords.** You can also press <kbd>Pause</kbd> to pause keyboard recording. Some apps report password fields late or do not identify them at all.

Update checks are off by default. In **Settings > Updates**, choose stable or beta to check GitHub at most once a day. You decide whether to download an update. [Privacy details](PRIVACY.md) and [known limitations](SECURITY.md#known-limits).

## Windows warnings and Smart App Control

The installer and portable app are unsigned. SmartScreen may show a warning, and Smart App Control may block the app. Keep Windows protections enabled. If Windows blocks ReTasked, [check the guidance for antivirus alerts](docs/ANTIVIRUS.md).

To check the installer, open PowerShell in your download folder and run

```powershell
Get-FileHash .\ReTasked-0.2.5-setup-x64.exe -Algorithm SHA256
```

Use your downloaded file name in the command. Compare the entire hash with its entry in [SHA256SUMS](https://github.com/golab5234/ReTasked/releases/download/v0.2.5/SHA256SUMS) for Full or [SHA256SUMS-slim](https://github.com/golab5234/ReTasked/releases/download/v0.2.5/SHA256SUMS-slim) for Slim. If the hashes differ, do not run the file.

<details>
<summary>Verify build provenance with the GitHub CLI</summary>

```powershell
gh attestation verify .\ReTasked-0.2.5-setup-x64.exe --repo golab5234/ReTasked --source-ref refs/tags/v0.2.5
gh attestation verify .\ReTasked-0.2.5-slim-setup-x64.exe --repo golab5234/ReTasked --signer-workflow golab5234/ReTasked/.github/workflows/slim.yml
```

Full builds come from the release tag. The Slim workflow checks that the application and installer sources match that tag before building. Attestations verify the origin of a file and do not guarantee its safety.

</details>

## FAQ

**Can I use macros in games?** Check the game's rules first. Some games block synthetic input or penalise automation. If macros are allowed but mouse movement does not work, try Game mode and the Input Tester in Diagnostics. ReTasked uses Windows `SendInput` and has no kernel driver or hidden input mode.

**Why does playback pause in an administrator window?** Windows restricts input from apps running with fewer privileges. Run the target normally if possible. The optional elevated helper asks for consent each time. Only approve it when you started it yourself.

**How do I report a bug?** In Diagnostics, select **Copy report**, review the redacted text and [open a bug report](https://github.com/golab5234/ReTasked/issues/new/choose). For security issues, follow the [private reporting instructions](SECURITY.md).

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
