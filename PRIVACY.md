# Privacy

ReTasked is a local program. It has no accounts, no telemetry and no advertising.

## What it records, and when
- Keyboard and mouse input, ONLY between pressing Record and Stop. The recording stays in memory and in files you save yourself (your folders, or the emergency copy in `%LOCALAPPDATA%\ReTasked`). Nothing is uploaded.
- ReTasked pauses keyboard recording when it detects a password field or cannot classify the field. Some apps report a focus change late or fail to identify password fields, so sensitive text can still be recorded. Stop recording before entering passwords. The Pause key pauses keyboard recording.
- A text you add with "Type text" is saved in the macro file as plain text. Do not put passwords there.
- If you record positions inside a window, the macro file contains the title, class and program name of that window. A title can name a document or a web page: check it before you share the file.
- Shortcuts of your macros and your approvals of macros from other people are kept in `library.json` in the settings folder of the program, with the file names and checksums of those macros.
- There is no hidden mode: while recording or playing, the program shows it.

## What it sends
- Update checks are off by default. The installer stores your initial choice under `HKEY_CURRENT_USER\Software\ReTasked`. Change it during the introduction or under Settings > Updates. A saved preference takes priority over the installer.
- If enabled, ReTasked requests public release information from `api.github.com` at most once every 24 hours. Stable requests the latest release. Beta requests the release list. GitHub sees your IP address and the application name. No recording, file, account identifier or diagnostic data accompanies the request.
- This is the only network request. ReTasked displays release notes locally. Only clicking the release button opens GitHub in your browser. The app never downloads or starts an installer.
- "Report a problem" opens the GitHub issue form in your browser, only when you click it. The report text is copied by you; it is redacted (no key history, no file names from your folders).

## What the installer changes
Current user only, no administrator rights: program files in `%LOCALAPPDATA%\Programs\ReTasked`, a Start Menu shortcut, and registry entries under `HKEY_CURRENT_USER` (the uninstall entry, the `.retask` file type, and ReTasked listed under "Open with" for `.rec`). It never changes your default program for any file type. The uninstaller removes exactly these. Settings, recordings and saved macros stay unless you tick the option to delete the settings (with the macro shortcuts) and logs; recordings (history, drafts, emergency copies) and saved macros are never deleted.

## The elevated input helper
For windows that run as administrator the program can start a small helper with administrator rights. It asks for your consent at every start, only sends input and keeps the emergency stop, never reads or writes your files, and exits with the program or after an idle limit.

## Contact
Questions: open an issue on the project page. Security problems: [SECURITY.md](SECURITY.md).
