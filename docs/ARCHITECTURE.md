# ARCHITECTURE

How ReTasked is built and why. Measurements behind these choices are in RESEARCH.md.

## Platform and project settings
- Windows 10 (version 2004, build 19041) and newer, and every Windows 11, x64 only. C# on .NET 10, WPF.
- Projects: `ReTasked.Core` (macro model, file format, timing, mapping; no Windows calls), `ReTasked.Platform` (Windows API), `ReTasked` (the WPF program) and `ReTasked.InputHelper` (the elevated helper).
- Application project: `<TargetFramework>net10.0-windows10.0.19041.0</TargetFramework>`, `<SupportedOSPlatformVersion>10.0.19041.0</SupportedOSPlatformVersion>`, `UseWPF`, `RuntimeIdentifier win-x64`. The Full edition is self-contained, the Slim edition uses the installed .NET Desktop Runtime. No `WindowsPackageType`, no Windows App SDK, no `Microsoft.Windows.SDK.Contracts`: the TFM brings the WinRT projection (Microsoft.Windows.SDK.NET.dll and WinRT.Runtime.dll, both Microsoft-signed).
- Calls that Windows 10 does not know in full: the timer flag of `SetProcessInformation` (falls back to the efficiency-mode flag alone) and the dark title bar attribute of `DwmSetWindowAttribute` (the error code is ignored). Windows version numbers are never compared.
- No single-file publish: the libraries lie beside the program.
- Every package version is pinned exactly in Directory.Packages.props, with lock files and NuGet audit on.

## Processes
- The main process always runs WITHOUT elevation. It owns the UI, settings and macro files.
- Under Administrator Protection an elevated process runs under a separate system-managed account with its own profile, so "restart as administrator" would lose settings and macros. When a target window runs elevated, the program pauses and, after the user's consent at every start, launches a small input helper elevated.
- The input helper only sends input, keeps hooks and the emergency stop, and never reads or writes user files. It exits with the program and after an idle limit, and is a single image with no replaceable DLLs.
- Pipe: the non-elevated program is the SERVER. Explicit DACL, not `PipeOptions.CurrentUserOnly` (that rejects an elevated client under both UAC and Administrator Protection). `PIPE_REJECT_REMOTE_CLIENTS`, `FILE_FLAG_FIRST_PIPE_INSTANCE`, a random pipe name and a one-time secret. The helper connects at Identification impersonation level. The server checks the client process image (signature in signed builds, hash otherwise). Commands: send input, release all, stop, ping.
- No toasts from the elevated process.

## Threads in the main process
- Low-level hook thread: only records events into a queue; no UI, no UI Automation, no I/O.
- Playback thread: timing and SendInput; every pressed key and button is released through one exit path, `ReleaseAll()`.
- Moves in a row are sent at most every 0.5 ms and never late: a move whose successor is already due is left out, a camera step is added to the next one. A camera step recorded within 20 ms of the previous one is spread over that time in parts of 2 ms, but never across a click or a key.
- UI Automation worker thread (MTA): the only place that talks to UI Automation.
- UI thread (WPF dispatcher): never blocks on any of the above. The styles are the program's own (DESIGN.md); no UI library is shipped.

## UI Automation
- Used only to recognise password fields while recording.
- One process-wide UIA client (`CUIAutomation8`, `IUIAutomation2`), created and configured once on the worker thread. Measured: the timeouts are shared by every UIA object in the process, so no other component may create its own client with other limits.
- Defaults are ConnectionTimeout 2 s and TransactionTimeout 20 s (measured: a property read on a hung window stalls 20 s). The program sets 500 ms and 1 s, and treats a timeout or a vanished element as "unknown".
- Before any call, `IsHungAppWindow` is checked.

## Recording privacy
- Keyboard recording pauses when focus is in a password field (UIA `IsPassword`), read on focus-change events and cached, never through `ElementFromPoint` per key.
- Fail-closed: key events wait in a memory buffer until the focus is classified and are discarded for a password field; when UIA does not answer in an ordinary application, keyboard recording pauses and the UI says so. Extra paths: a pause hotkey and a clicks-only mode.
- Keys are recorded only during a visible recording. There is no hidden or background mode.

## Files and storage
- A macro is a ZIP file (`.retask`) with `macro.json` first. An action of a type the program does not know is kept when the file is saved again; if it is marked `critical`, the macro is not played. New kinds of actions that change what a macro does are always critical, so an older version refuses them instead of leaving them out.
- `library.json` holds the shortcuts of library macros and the approvals of macros from other people. It is written beside the settings, never into a macro file. An approval belongs to the SHA-256 of the file: a changed file needs a new one.
- Macros and settings live under the non-elevated user's profile.
- Controlled Folder Access may block saving to Documents for an unknown program: the access error is detected, the recording is first saved to LocalAppData, and the user gets the steps to allow the app or pick another folder. Never a crash, never a lost recording.
- Opening a macro file never plays it.

## Mouse positions
- Screen positions store the pixel, the monitor and the relative place on it. Playback maps them to the monitors connected now.
- Positions inside a window store the title, class and process of the window, the size of its inside, its scale, and an offset in physical pixels from the top-left corner of the client area (`GetClientRect`, `ClientToScreen`). They are own action types (`windowMove`, `windowButton`), always critical.
- Offsets never scale and never fall back to the screen. Without exactly one matching window playback does not start. It stops before the click when the window is closed or minimised, covered at that place, partly off the screen, too small for the position, or changed in both size and display scale.
- Every press is checked with `WindowFromPoint`, also on the title bar and outside the window. Key presses, text and the wheel are sent only while a window of the macro is active (the wheel: under the cursor); releases always pass. Dialogs, menus and drop-down lists of the window count as the window.
- The window is looked at for every action, and for every event when it arrives while recording. Its corner stands still while a button is held, so dragging a window by its title bar records and plays as the same drag.

## Typed text
- The "Type text" action sends characters with `KEYEVENTF_UNICODE`, independent of the keyboard layout and without the clipboard. New lines and tabs are real Enter and Tab presses.
- Four characters go out per call, 10 ms apart. Every call contains the releases of its presses, so a stop in the middle leaves nothing held. The stop key, pauses and the time limit are checked between calls.

## Shortcuts of macros
- Only `RegisterHotKey` starts a macro, and only while nothing is recorded or played. The keys are checked against the program's own shortcuts, other macros, typing keys and keys Windows needs, and are filtered out of recordings and playback.
- The file is read once and its hash is taken from the same bytes that are played. An unapproved file opens the preview instead. Pressing Stop while the file loads cancels the start.
