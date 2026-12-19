# ReTasked - Mouse and keyboard macro recorder for Windows 11

Record a task once, edit individual clicks or keystrokes, then replay it at your own speed. ReTasked is free and open source. Your recordings stay on your PC.

**[Download the Windows installer (EXE, 85 MB)](https://github.com/golab5234/ReTasked/releases/download/v0.2.0/ReTasked-0.2.0-setup-x64.exe)** &nbsp; | &nbsp; **[Portable ZIP (105 MB)](https://github.com/golab5234/ReTasked/releases/download/v0.2.0/ReTasked-0.2.0-portable-x64.zip)**

[Version 0.2.0](https://github.com/golab5234/ReTasked/releases/tag/v0.2.0) is **unsigned**. [Check your download and read about Windows warnings](#windows-warnings-and-smart-app-control).

![ReTasked toolbar with Record, Play, Loop, Speed and Actions. Default shortcuts are F10 to record, F9 to play and F12 to stop.](docs/screenshots/retasked.png)

## Download

Both versions run on **Windows 11 x64 (25H2 or newer)** and include .NET. The interface is available in English and Polish.

- **Installer** - Choose this for a Start menu shortcut and a standard uninstall entry. It installs for your Windows account without administrator rights.
- **Portable ZIP** - Extract the entire archive and open `ReTasked.exe` from the extracted folder. Keep the other files alongside it.

[All releases](https://github.com/golab5234/ReTasked/releases) &nbsp; | &nbsp; [What's new](CHANGELOG.md) &nbsp; | &nbsp; [SHA256 checksums](https://github.com/golab5234/ReTasked/releases/download/v0.2.0/SHA256SUMS)

## Try your first macro in Notepad

1. Start ReTasked, finish or skip the introduction, then open a blank Notepad document.
2. Press <kbd>F10</kbd> to record. If a recording notice appears, read it and return to Notepad.
3. Type `no`, pause briefly, then type `tes`. Press <kbd>F10</kbd> again to finish recording.
4. Press Enter to start a new line. With Notepad still in front, press <kbd>F9</kbd>. You should see `notes` appear again, including the pause.

**Press <kbd>F12</kbd> to stop playback.** You can also use the tray menu. The screen-corner stop is on by default.

## Fix a pause without recording again

Click the pencil icon (**Actions**) and select **Key T Pressed**. To see the button names shown above, open the three-dot menu and select **Show labels under icons**.

In this example the pause before the T is 750 ms. Change **Delay (ms)** to `100`, click **Update action**, then **Apply macro**. Replay it in Notepad to see the shorter pause. Use **Save** on the toolbar to keep the edited macro.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/screenshots/editor-dark.png">
  <img src="docs/screenshots/editor-light.png" alt="The action editor shows the keys for notes. Key T Pressed is selected with a 750 ms delay.">
</picture>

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
Get-FileHash .\ReTasked-0.2.0-setup-x64.exe -Algorithm SHA256
```

Compare the entire hash with the installer entry in [SHA256SUMS](https://github.com/golab5234/ReTasked/releases/download/v0.2.0/SHA256SUMS). For the ZIP, use `ReTasked-0.2.0-portable-x64.zip` instead. If the hashes differ, do not run the file.

<details>
<summary>Verify build provenance with the GitHub CLI</summary>

```powershell
gh attestation verify .\ReTasked-0.2.0-setup-x64.exe --repo golab5234/ReTasked --source-ref refs/tags/v0.2.0
```

This checks that the file came from this project's build for the specified tag. It does not guarantee that the software is safe.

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
