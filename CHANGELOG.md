# Changelog

All notable changes are listed here. Format: [Keep a Changelog](https://keepachangelog.com/en/1.1.0/); versions follow [Semantic Versioning](https://semver.org/).

## [Unreleased]

## [0.7.2]

Close ReTasked before upgrading. Macros and settings stay as they are, and older recordings play better too.

### Fixed
- Playback no longer falls behind when a macro was recorded with a very fast mouse (4000 or 8000 Hz) or is played several times faster. Before, every single move was sent, the sending could not keep up, and clicks came up to a second late. Moves that are already out of date are now left out, and the clicks and keys keep their time.
- After a short hitch of the computer the pointer goes straight to the right place instead of running through the missed moves in a burst. Camera moves are added up, so the view turns by exactly the recorded amount.

### Changed
- Game mode turns the camera more smoothly. Windows reports the mouse to a program in the background only about 125 times a second, so the recorded view moved in jumps of about 8 ms. Playback now spreads each jump over the time it was made in, in steps of 2 ms. The total movement and the time of clicks and keys do not change.

## [0.7.1]

Close ReTasked before upgrading. Macros and settings stay as they are.

### Added
- "Point with the mouse" in the macro editor: click the place on the screen where a click or a mouse move should go, and the position is filled in. The program below does not get that click. Esc or the right mouse button cancels. Typing the pixels still works.

## [0.7.0]

Close ReTasked before upgrading. Macros and settings stay as they are.

### Changed
- The macro editor has a new window with three parts: add a step, the steps of the macro, and the details of the selected step. Every kind of step has its own button with an icon and a name.
- Steps are described in plain words, with the pauses between them. Mouse moves that follow each other are shown as one step, for example "Mouse move to (836, 452), 0.8 s", which can be opened to see and change every point. The macro file and the playback stay the same.
- The details show only the fields of the selected step, with units and a short explanation, and a wrong value is explained at its field.
- The bottom line says whether there are changes that the macro does not use yet.
- "Key" and "Mouse button" now add a press with its release. In the details you choose "Press and release", "Press and hold" or "Release".

### Fixed
- After a step is deleted or changed in the editor, no key or mouse button stays pressed: the matching press or release is changed or deleted with it.

## [0.6.0]

Close ReTasked before upgrading. Macros and settings stay as they are.

### Added
- Windows 10 support: the program is built for Windows 10 version 2004 (build 19041) and newer, and for every Windows 11. Before, it was built for Windows 11 only.
- Manifests for winget and Scoop in `packaging/`, updated after each release.

### Fixed
- On a Windows that does not know the timer setting of Windows 11, the program still turns efficiency mode off for itself, and Diagnostics says when the state cannot be read.

## [0.5.0]

Close ReTasked before upgrading. Macros that type text or use window positions cannot be played by older versions.

### Added
- Shortcuts for saved macros: in the library, give a macro its own keys and start it from any program while nothing is recorded or played. Used and forbidden keys are refused with a message. A macro from someone else opens its preview first, and the approval ends when the file changes. A missing file is shown and not ignored.
- A "Type text" action in the editor: types any text, including Polish letters, emoji and new lines, with any keyboard layout and without the clipboard.
- Positions inside a window: record clicks relative to the chosen target window, and they follow it to another place or monitor. Playback stops with a message and does not click when the window is missing, closed, minimised, covered, off the screen, too small or changed in size and scale, or when the click was recorded outside the window. Keys, text and the wheel stop as well when another program is in front. The editor shows and changes these positions, and the preview names the window.
- "Simplify path" in the editor removes needless mouse moves within a tolerance you choose and shows how many actions stay. Clicks, drags, keys, the wheel and pauses are kept.

### Changed
- The macro library has a column for shortcuts, and the editor window is a little wider.
- The uninstaller option that deletes the settings also deletes the macro shortcuts.

### Fixed
- The selected row and the column headers of the macro library are readable in the dark theme.

## [0.4.1]

Bug fix only. Close ReTasked before upgrading.

### Fixed
- Selected text in text fields is visible again. Before, the selection colour covered it.

## [0.4.0]

Close ReTasked before upgrading. Macros with a colour wait cannot be played by older versions.

### Added
- A Shortcuts page in the settings: change Record, Play, the emergency stop and every toolbar command by pressing the new keys. Shortcuts are saved and kept after a restart, apply at once and are checked against Windows shortcuts, typing keys and each other. With Ctrl, Shift or Alt shortcuts the modifiers are not recorded and playback waits until you release them.
- A "Wait for colour" action in the editor: playback waits until a screen pixel has a colour (with a tolerance and a time limit), with Point and Test buttons. Older versions refuse to play macros that contain it.

## [0.3.1]

Bug fixes only. Close ReTasked before upgrading.

### Fixed
- Keys typed before a recording starts (for example in the first-recording dialog) are no longer recorded. In Game mode, action times never go backwards.
- Holding the record or play key no longer toggles it again and again. Keys released while playback was paused (lock screen, UAC, sleep) are released safely when it resumes, without pressing modifiers again.
- The overwrite question defaults to No, and the suggested file name never matches an existing macro. Save As always asks before replacing a file that changed since you saved it. A name with a dot, such as "Farm v1.2", still gets the .retask extension.
- The recording history never deletes the newest entry when the clock is set back, edits reuse their entry, and a history write error is shown.
- Clicks on the toolbar that start or stop playback or recording are not recorded or replayed. Opening or importing a file during recording or playback is refused.
- Long recordings (well over 64 MB of data) open again. A damaged autosave draft is kept beside the new one instead of being lost, and the autosave no longer stalls the toolbar.
- Numpad digits recorded with NumLock on pass the keyboard layout check.
- Playback, the screen-corner stop and recording follow monitor changes: an unplugged monitor, a new resolution or position. Clicks keep their place when Windows renumbers the monitors.
- A macro that clicks in a screen corner no longer stops itself; moving the mouse into a corner yourself still stops playback.
- TinyTask import: negative coordinates, points off the primary monitor, exact size at 175 percent scaling and clock steps back are handled.
- The auto-hidden toolbar never slides over a taskbar or onto a neighbouring screen. The toolbar returns to its place after the Advanced panel closes, and the open panel stays on screen.
- Coordinates typed in the editor use the monitors connected now.
- A duplicate key or a briefly locked settings file no longer resets your settings, and a start error no longer leaves a hidden copy running.
- The emergency stop key seen by the input helper now shows "Stopped", not "Windows blocked the input".
- A slow focus check from a previous recording can no longer let keys typed in a password field into a new recording.
- A typed loop count counts at once, without leaving the field. Opening a file by a relative path while ReTasked runs opens the right file.
- Update checks resume when the saved check date lies in the future.
- A macro file too large for the memory of the computer is refused instead of closing the program. Keeping a recording no longer waits for the autosave, and autosave errors are always shown.

## [0.3.0]

### Added
- Minimize and Close are always visible on the toolbar. Minimize keeps the current app in focus. Restore the toolbar from the taskbar or the notification area.
- The tray icon shows recording, playback and pause states.
- Undo and redo edits with Ctrl+Z and Ctrl+Y. Select several actions with Ctrl or Shift to delete them or set a common delay in one step.
- Pick a key by name or press it. Simple presses and clicks show a separate hold time. Shortcuts and drags keep their individual events.

### Fixed
- Moving to another action saves valid field edits. Invalid values stay visible for correction. Apply updates the macro, and closing with pending changes asks for confirmation.
- Closing during recording stops the recorder before asking about unsaved changes. Window control clicks are filtered from recordings.
- Simultaneous reports of a global shortcut no longer trigger the command twice.

## [0.2.5]

Close ReTasked before upgrading. Choose the setup EXE for a per-user installation or extract the entire portable ZIP.

### Fixed
- The compact toolbar keeps its own Windows taskbar button when you close other windows. Restoring it wakes the toolbar.
- The toolbar stays bright while you use menus, dialogs and other visible ReTasked windows. Normal idle dimming resumes after you close them.
- Resizing a dimmed toolbar restores its brightness and lets it receive clicks again.

### Changed
- New installations show labels under all nine toolbar icons. Existing preferences are preserved. To change this, open the three-dot menu and toggle **Show labels under icons**.

## [0.2.0]

UNSIGNED pre-release.

### Added
- Edit actions and delays on a timeline, including long recordings.
- Optional daily checks for stable or beta releases on GitHub. Review changes in Settings and open the release page yourself.
- Playback notifications in Settings, the notification area and a click-through overlay. Stop playback from the tray menu.
- Settings window: interface size (small, medium, large), theme (dark or light) and language (Windows, Polish, English), applied without a restart.
- First-run introduction in three skippable steps: shortcuts with conflicts, mouse mode with an input test, appearance.
- Macro library window: search, open, rename, duplicate, delete and import.
- The chosen mouse recording mode is remembered.

### Fixed
- Release held input on pauses during long delays and enforce the playback time limit while waiting.
- Stop movement and scrolling on emergency stop, including playback through the elevated helper.
- Recheck the focused field before recording the first keystroke after a click.
- Ask for confirmation before playing a recovered draft.
- Keep original macro names when restoring from trash.
- Preserve unrelated files on upgrade and other applications' file associations on uninstall.
- Retry adding the notification icon when Explorer is still starting.
- Refuse playback if physical keys disagree with their preview or a macro mixes relative and absolute moves.
- Validate backup entries and restore to unused names.

## [0.1.2]

First published release (the 0.1.0 and 0.1.1 tags produced no download). UNSIGNED, pre-release (see CODE_SIGNING.md).

### Added
- Setting "Stop when mouse hits a corner" so a macro can click in a screen corner.

### Fixed
- The portable ZIP is built with the system tar (the release build failed without it).

## [0.1.0]

First release. UNSIGNED (see CODE_SIGNING.md).

### Added
- Record and play keyboard and mouse input with loops and speed; default hotkeys F10 record, F9 play, F12 emergency stop; mouse-corner failsafe.
- Emergency stop in several layers and release of every key and button the program pressed, on every way out.
- Compact capsule bar with OLED idle states, an advanced panel and an autoclicker.
- Import of TinyTask `.rec` files with a preview; own `.retask` files; saving that never loses an unsaved recording.
- Privacy for password fields; Pause key for keyboard recording.
- Optional elevated input helper (consent at every start), Diagnostics with an Input Tester and a redacted report.
- Per-user NSIS installer (no administrator rights, current-user registry only), portable ZIP, SHA256SUMS and build attestation.
- Polish and English interface.
