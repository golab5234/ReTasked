# Compatibility and safety checklist

Every change is reviewed against this list. A "no" needs a fix or a recorded reason. Background: ARCHITECTURE.md, DESIGN.md, RESEARCH.md.

## Safety and input release
- [ ] Every key and mouse button the program presses is tracked and released through the single exit path `ReleaseAll()` on stop, emergency stop, error, unhandled exception and exit; user-held modifiers are restored, not released.
- [ ] Keys are held in short renewed chunks, never indefinitely without a watchdog.
- [ ] One atomic stop flag is checked before every injection and inside the spin loop.
- [ ] Emergency stop layers work independently of the UI thread and the playback thread: low-level hook, key-state poller between events, `RegisterHotKey`, screen-corner poller (>= 50 Hz), tray/bar stop button, UI watchdog, time and iteration limits. At least one stop method is always on.
- [ ] Stop modes "immediately" and "finish the iteration" exist; the after-finish action runs only with consent and never after an error.
- [ ] Foreground window of higher integrity: playback pauses, keys are released, a clear message is shown; resume never re-presses held keys.
- [ ] Secure desktop, minimised Remote Desktop, screen saver, another virtual desktop and the Sticky Keys dialog pause playback with a message.
- [ ] Keep-awake is requested only during playback and released on stop, error and exit.
- [ ] Opening a macro never plays it; a foreign macro shows a faithful preview computed from parsed actions; trust is bound to the file hash and stored outside the file.

## Hooks, Raw Input and SendInput
- [ ] Hook callbacks only copy `{qpc, vk, scan, flags, extraInfo, layout}` into a lock-free queue: no allocation, logging, I/O, locks or UI Automation; the delegate is kept alive in a static field.
- [ ] The hook guard reinstalls a silently removed hook on the same thread and never loops while an elevated window is in the foreground.
- [ ] Raw Input uses `RIDEV_INPUTSINK` (not `EXINPUTSINK`), no `RIDEV_NOLEGACY`, reads `GetRawInputData` then a `GetRawInputBuffer` loop; absolute reports are converted to deltas.
- [ ] SendInput: batches of at most 16, the returned count is always checked, `dwExtraInfo` carries the session nonce in the low 32 bits, scancode + extended flag by default, Pause and NumLock by virtual key, AltGr sends right Alt only, wheel keeps raw signed deltas, `MOUSEEVENTF_MOVE_NOCOALESCE` on moves.
- [ ] Game mode uses relative moves only (never absolute or `SetCursorPos`); Desktop mode uses absolute virtual-desktop coordinates; the two are never mixed in one path.
- [ ] Own injected input and own hotkeys are never recorded; "stop when I move the mouse" reacts only to real input.
- [ ] Bare left or right click is never accepted as a hotkey; mouse side and middle buttons are allowed.
- [ ] `UnregisterHotKey` before every `RegisterHotKey` change and on exit; hotkeys are registered again after an Explorer restart, resume and session change; a failed registration is a warning that names the likely owner (game recorders, Steam, AMD, NVIDIA, Xbox Game Bar, Discord, OBS, browsers).
- [ ] No Win-key combinations in defaults; F8 is never a default.

## Timing
- [ ] No `timeBeginPeriod`, no `Timer` or `Task.Delay` in playback.
- [ ] Playback runs on its own thread with a high-resolution waitable timer plus a QPC spin; deadlines are absolute from the macro start in 64-bit integers; a stall over about 50 ms re-anchors instead of bursting.
- [ ] Power throttling opt-out and keep-awake are restored after playback; MMCSS stays off by default.
- [ ] Loops without delays yield at least 1 ms; every wait for an image or pixel has a timeout branch.

## Screen, DPI and monitors
- [ ] The process is PerMonitorV2; nothing assumes a resolution, scaling, monitor count, primary position, taskbar side or refresh rate.
- [ ] Mouse events store physical coordinates, monitor id and bounds, DPI and normalised coordinates; playback maps to the current layout (missing monitor -> primary).
- [ ] Absolute SendInput coordinates use `ceil((x - vx) * 65536 / vw)` with the virtual-desktop flag; negative origins work.
- [ ] Window-relative coordinates use the client area and `DWMWA_EXTENDED_FRAME_BOUNDS`; the target window is a rule (process, class, title), not a stored handle.
- [ ] Display changes and DPI changes at run time are handled without restart.
- [ ] All own windows (bar, overlay, previews) use `WDA_EXCLUDEFROMCAPTURE`.

## Privacy
- [ ] Keyboard recording pauses in password fields (UI Automation `IsPassword`, cached on focus change); key events wait in a buffer until the focus is classified and are dropped for a password field; when UI Automation does not answer, keyboard recording pauses and says so.
- [ ] A recording indicator is always visible during recording; there is no hidden, background, stealth or incognito mode and no automatic recording.
- [ ] No network path for input; diagnostics off by default; reports are redacted by construction (paths, user and machine names).
- [ ] The canary test passes: a marker typed while recording into a password field never appears in logs, diagnostics, drafts or macro files.

## UI Automation
- [ ] One process-wide client on the UI Automation worker thread with short timeouts (about 500 ms connection, 1 s transaction); `IsHungAppWindow` checked first; games and fullscreen windows skip it; timeouts and "element not available" are normal outcomes.
- [ ] Never called from the hook, playback or UI thread.

## Files and settings
- [ ] Paths only through Known Folders; spaces, non-ASCII and long paths work; UTF-8 and InvariantCulture everywhere.
- [ ] The macro reader treats every file as hostile: in-memory only, name whitelist, no duplicates or traversal, limits checked before opening an entry, PNG size from the header, SHA-256 against the manifest.
- [ ] Unknown keys and unknown actions survive load and save; every schema change has a migrator and a frozen fixture test.
- [ ] A corrupt settings or macro file gives a backup copy, safe defaults and a readable message, never a crash.
- [ ] An unsaved recording never disappears (working save, overwrite question, every Cancel path); a blocked save (Controlled Folder Access) writes an emergency copy to LocalAppData and explains the fix.
- [ ] `.rec` import parses fixed little-endian offsets, checks length % 20, caps the size, wraps ticks unsigned and removes the orphan trailing key-down.

## Processes and elevation
- [ ] The main process never runs elevated; settings and files never live in an elevated process.
- [ ] The input helper starts only after consent at every start, has a minimal command set (send input, release all, stop, ping), never touches user files, exits with the program and after an idle limit, and is a single image with no replaceable DLLs.
- [ ] The pipe: the non-elevated program is the server, explicit DACL (not `CurrentUserOnly`), reject remote clients, first pipe instance, random name, one-time secret, client image verified, helper connects at Identification level.
- [ ] No toasts from an elevated process.

## Signing, Smart App Control and antivirus
- [ ] No new unsigned PE file outside the inventory allow-list (each entry has a reason); both UI languages are embedded, no satellite DLLs.
- [ ] No packing or obfuscation; readable file names and version info; product name and version identical in every build.
- [ ] No kernel driver, no anti-cheat or UAC bypass, no FPS unlocker, no change of system settings (accessibility flags, cursor schemes, mouse speed) - only read and warn.
- [ ] Every new dependency has an allowed licence (MIT, Apache-2.0, BSD, zlib, MS-PL) and an exact pinned version; THIRD-PARTY-NOTICES.md is updated.

## Installer and CI
- [ ] The installer writes only HKCU and the per-user folder, uses no NSIS plugins and its uninstaller removes only its own keys and files.
- [ ] Workflows start with `permissions: {}`, pin actions to a full commit SHA, run only on GitHub-hosted runners and never use `pull_request_target` or `workflow_run` for forks.
- [ ] Every `.ps1` runs in Windows PowerShell 5.1 and Constrained Language Mode and is ASCII.
- [ ] No silenced warnings, no skipped tests; every test name starts with its feature id.

## Look and accessibility
- [ ] Colours, sizes and durations come from `Tokens.xaml`; text and state colours meet 4.5:1.
- [ ] State is shown by colour plus shape plus text; animations stop with the Windows animation setting.
- [ ] Targets are at least 24x24 DIP; icon buttons have automation names; every bar command has a global hotkey and a keyboard path exists.
- [ ] The bar never takes focus from a game and is a solid surface (no Mica).
