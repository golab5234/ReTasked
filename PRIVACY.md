# Privacy

ReTasked is a local program. It has no accounts, no telemetry and no advertising.

## What it records, and when
- Keyboard and mouse input, ONLY between pressing Record and Stop. The recording stays in memory and in files you save yourself (your folders, or the emergency copy in `%LOCALAPPDATA%\ReTasked`). Nothing is uploaded.
- Keys typed into password fields are not recorded. If the program cannot tell whether the focused field is a password field (for example UI Automation is not available), it does not record keys at all. The Pause key pauses keyboard recording.
- There is no hidden mode: while recording or playing, the program shows it.

## What it sends
- Version 0.1.0 makes no internet connection.
- A later version may check GitHub Releases for a new version at most once a day. That will be the only connection the program ever makes, it sends no personal data, and it can be switched off. The installer asks about it (the option "Check GitHub for a new version") and stores your choice in `HKEY_CURRENT_USER\Software\ReTasked` as `UpdateCheck` (1 or 0); the program asks again at its first run.
- "Report a problem" opens the GitHub issue form in your browser, only when you click it. The report text is copied by you; it is redacted (no key history, no file names from your folders).

## What the installer changes
Current user only, no administrator rights: program files in `%LOCALAPPDATA%\Programs\ReTasked`, a Start Menu shortcut, and registry entries under `HKEY_CURRENT_USER` (the uninstall entry, the `.retask` file type, and ReTasked listed under "Open with" for `.rec`). It never changes your default program for any file type. The uninstaller removes exactly these. Settings and saved macros stay unless you tick the option to delete the settings (your saved macros are never deleted).

## The elevated input helper
For windows that run as administrator the program can start a small helper with administrator rights. It asks for your consent at every start, only sends input and keeps the emergency stop, never reads or writes your files, and exits with the program or after an idle limit.

## Contact
Questions: open an issue on the project page. Security problems: [SECURITY.md](SECURITY.md).
