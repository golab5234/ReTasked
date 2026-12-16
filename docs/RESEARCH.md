# RESEARCH

Findings, newest at the bottom. One short block per topic.

## Reference computer and toolchain (2026-12-16)
- Reference computer: Smart App Control is in Evaluation mode (VerifiedAndReputablePolicyState = 2). Enforcement behaviour is still unknown (manual test M-11).
- NSIS 3.13 is installed but `makensis` is not on PATH; call it by full path under Program Files (x86)\NSIS.
- `dotnet test` with Microsoft.Testing.Platform on .NET 10 needs `--solution` or `--project`; TRX comes from `--report-trx`.
- Hello-world timing: `verify.ps1 -Fast` about 1.5 s (incremental), full `verify.ps1` about 4 s.

## Hosted runner probe (2026-12-16)
Workflow .github/workflows/envprobe.yml runs tools/EnvProbe (self-contained x64) and uploads probe.json and PNGs.

| Probe | windows-2025 (26100, x64) | windows-11-arm (26200, x64 emulated) |
|---|---|---|
| Session | id 2, interactive, input desktop opens, admin without UAC split | same; own window did not become foreground |
| Screen | 1 monitor 1024x768, 96 DPI | same |
| WPF render, RenderTargetBitmap, DWM, Mica attribute | OK (HRESULT 0) | OK |
| LL hooks receive SendInput with INJECTED flag | keys 2/2, moves 2/2 | keys 2/2, moves 2/2 |
| Raw Input WM_INPUT | 4 messages | 4 messages |
| RegisterHotKey F9, F10, F13 | registered and fired by injected key | same |
| RegisterHotKey F12 | fails, error 1409 | same |
| GDI BitBlt, WGC frame, DXGI duplication | OK (Basic Render Driver) | OK |
| 5 ms timer, 30 s, waitable only: p99 / max ms | 0.757 / 0.813 | 0.538 / 6.022 |
| 5 ms timer, 30 s, wait + 1 ms spin: p99 / max ms | 0.002 / 2.021 | 0.001 / 5.37 |

Decisions for CI:
- T0 and T1 run on both. T2 (FlaUI smoke) and T3 (real input, serial) can run on windows-2025; windows-11-arm stays an informational canary (foreground is not guaranteed).
- Not testable on hosted runners: several monitors, other DPI, HDR, a real GPU, a non-admin or elevated-foreground case.
- The 30 s timer measurement can run in CI as a trend only: max exceeded 2 ms on hosted machines, so "never > 2 ms" stays a local gate.
- F12 cannot be registered as a hot key on the runners (the documentation reserves it for debuggers); the emergency stop must use the low-level hook.

## Input, DPI and HDR on the reference computer (2026-12-16)
Tool: tools/InputProbe (throwaway console probe, not part of the solution): LL keyboard and mouse hooks, a Raw Input sink (RIDEV_INPUTSINK, GetRawInputData then a GetRawInputBuffer loop), RegisterHotKey, SendInput with a signature in dwExtraInfo, a CSV log, a debug-loop mode and a DXGI/DisplayConfig HDR probe. Output: artifacts/inputprobe.
Machine: Ryzen 7 7800X3D, Radeon RX 9070 XT (driver 32.0.32029.2010), one 2560x1440 280 Hz OLED (XG27AQWMG, 10 bpc, HDR capable, HDR off during the run), Windows 11 26H2 build 26300.10251, pointer speed 10, Enhance pointer precision off, LowLevelHooksTimeout not set (default). The foreground window was a normal desktop app, not a game.

| Probe | Result |
|---|---|
| Background Raw Input, injected relative moves (1000 per phase, one SendInput per move) | plain moves: 26-28 records per ~210 ms (about 125-130 per second), movement sum exact over the run; with MOUSEEVENTF_MOVE_NOCOALESCE: 1000 of 1000 records, RAWMOUSE.usFlags carries MOUSE_MOVE_NOCOALESCE (0x08) |
| Background Raw Input, real mouse | one second sample: 56 raw records vs 376 LL hook moves |
| LL hooks | every injected move and key seen, INJECTED flag set |
| dwExtraInfo | keyboard LL hook: full 64 bits; mouse LL hook and Raw Input (mouse and keyboard ExtraInformation): only the low 32 bits |
| Raw Input hDevice for injected input | 0 for all 2053 mouse and 1 key records (observation on this machine only) |
| SendInput latency, own LL hooks installed in the same process | p50 0.20-0.23 ms, p99 0.44-0.55 ms, max 0.72 ms per call; single-event calls reach about 4-5 kHz, not 8 kHz |
| Relative SendInput gain | speed 10, precision off: cursor and raw lLastX moved 1:1 (cursor returned to the same x after +1000/-1000) |
| RegisterHotKey | F9, F10 registered (MOD_NOREPEAT); F12 fails with error 1409 here too; an injected F9 fires the hot key |
| Order of consumers | a key swallowed by the LL hook produces no Raw Input record; a key-down consumed by a registered hot key produces no Raw Input record (its key-up does) |
| F12 with a debugger attached | probe run as a debuggee under a DEBUG_ONLY_THIS_PROCESS loop: IsDebuggerPresent true, the LL hook received injected F12 down/up twice and could swallow it |
| SHQueryUserNotificationState | 5 (accepts notifications) on the normal desktop |
| HDR state | DisplayConfig advanced colour: supported, off; SDR white level reported also in SDR (80 nits); GET_ADVANCED_COLOR_INFO_2 works (activeColorMode 0); DXGI GetDesc1: colour space 0 (G22 P709), max 1532 nits, full frame 336 nits |
| Hardware composition | IDXGIOutput6::CheckHardwareCompositionSupport flags 3 (fullscreen and windowed) |
| DXGI DuplicateOutput1 with FP16 + BGRA8 in SDR | returns BGRA8; the first acquired frame can be empty (LastPresentTime 0, all black); 43 of 49 points equal GDI GetPixel within +-1, the rest were live content that changed between the two reads |

Conclusions:
- Since the July 2023 update (KB5028185) Windows throttles and coalesces background raw mouse listeners and caps their message rate; Microsoft publishes no number (press coverage of the Windows blog, e.g. techpowerup.com/311178). Measured here: about 125-130 messages per second with the sum preserved. Game-mode recording while another app has focus therefore gets movement steps of about 8 ms, not per-report timing. Do not promise 8000 Hz background recording; store the read time and the exact sum.
- Our own playback is recognised in mouse paths only by the low 32 bits of dwExtraInfo: the session nonce must live in the low 32 bits (non-zero, not 0xFFC3D44F).
- The hook guard can compare Raw Input activity with hook silence: Raw Input only misses keys the hook or a hot key consumed.
- F12 cannot be a registered hot key; the LL hook sees it, also in a process that is being debugged. A physical F12 while a debugged process is in the foreground breaks into that debugger: still to check by hand.
- Injected relative moves are not scaled at speed 10 without precision; other pointer settings are measured in the Input Tester (the probe does not change system settings).
- DXGI capture must skip frames with LastPresentTime 0.
- Still open (need a game or HDR on): the background cap with a game in the foreground, borderless and exclusive fullscreen (hooks, hot keys, tray), HDR FP16 values and the SDR inverse.

Hardware notes (desk study):
- Hybrid laptops (Intel or AMD iGPU + NVIDIA or AMD dGPU): IDXGIOutput1::DuplicateOutput fails with DXGI_ERROR_UNSUPPORTED when the process runs on the discrete GPU and the display is driven by the integrated one (Microsoft support article 3019314, "by design"). The DXGI fallback must create its device on the adapter that owns the output (EnumAdapters1 + EnumOutputs), never on "the fast GPU"; do not export NvOptimusEnablement.
- With Advanced Color on, DWM composes in FP16 scRGB and draws SDR content at the "SDR content brightness" level; 8-bit captures that ignore it look washed out (Microsoft HDR documentation; the same reports exist for OBS, Snipping Tool and Zoom). The inverse in the design (linear = value x 80 / SDR white nits) is the fix; it is tested on the device when HDR is on.
- Nothing above depends on the refresh rate: all timings are QPC based, so 60 Hz monitors and monitors without HDR take the same paths.

## Input probe with a game in front (2026-12-16)
Two InputProbe listen runs (120 s from an elevated console, 300 s non-elevated) while Minecraft Java (javaw, Modrinth launcher) was played windowed and fullscreen on the reference computer, real 1000 Hz-class mouse.
- Background Raw Input with the game in front: at most about 125-130 records per second (max 130 in one second) while the LL hook saw up to about 850 moves per second; the same cap as with a desktop app in front. Real mouse records have hDevice != 0 and never MOUSE_MOVE_NOCOALESCE.
- LL hooks kept receiving keys and moves while the game had focus, windowed and fullscreen; a physical F12 was seen by the hook in both states (F9 too).
- Minecraft fullscreen reports SHQueryUserNotificationState 2 (busy, fullscreen app), not 3 (D3D exclusive fullscreen): it is not a true exclusive-fullscreen game, so the DX9-DX11 exclusive case still needs another game.
- A second process cannot register a hot key another process already holds: the non-elevated run got error 1409 for F9 and F10 while the elevated run was alive. The program must report a failed registration (another tool or our own second instance) instead of assuming it works.

## Open-source clones: OntyTask and CrossMacro (2026-12-16)
Shallow clones read outside the repository (ideas only, no code copied; both GPL-3.0): Agzes/OntyTask (C++/Win32, last push 2026-11-11, 10 stars) and alper-han/CrossMacro (C#/.NET + Avalonia, cross-platform, last push 2026-12-01, about 500 stars).

OntyTask
- 3D camera: every recording keeps Raw Input deltas (mouse only, RIDEV_INPUTSINK) accumulated and flushed into a path of (dx, dy, delay) on each LL-hook WM_MOUSEMOVE; playback sends them with the deprecated `mouse_event` relative call and uses `SetCursorPos` for clicks and the first position. There is no hidden/clipped-cursor detection, lLastX is treated as a delta even when MOUSE_MOVE_ABSOLUTE is set (tablets, remote desktop), and raw records are not filtered for injected input (only the hook checks LLMHF_INJECTED). Lesson: separate Desktop and Game modes, convert absolute raw records, never mix SetCursorPos into a Game-mode path.
- Timing: absolute deadlines (start + accumulated delay x speed factor) like our engine, but waits with Sleep(10)/Sleep(1)/Sleep(0) instead of a high-resolution waitable timer; per-event delays are 16-bit (max 65535 ms).
- Hot keys: record/play via RegisterHotKey (MOD_NOREPEAT, retried without it); the emergency stop is POLLED with GetAsyncKeyState inside the playback thread (Pause, Scroll Lock, Esc, custom), so it survives a silently removed hook; "stop on physical mouse movement" uses a playback-time LL hook that ignores injected moves.
- Safety gaps: ReleaseAll releases its mouse buttons and only Ctrl/Shift/Alt, not other held keys (for example W); keys are sent as VK with MapVirtualKey scan codes and no signature in dwExtraInfo. It checks TokenElevation of the foreground process and warns (the same idea as our elevated-window pause).
- File `.onty`: JSON {onty, speed, loops, continuous, events[]}; events {t, e: kd/ku, vk, ext}, {t, e: md/mu, b, x, y}, {t, e: wh, d}, {t, e: mv, rel, p: [[dx, dy, delay]...]}; coordinates are physical pixels without monitor information; the extension is registered per user under HKCU\Software\Classes.

CrossMacro
- Capture on Windows: LL hooks + Raw Input sink on a dedicated message-pump thread; in raw relative mode it DROPS records with MOUSE_MOVE_ABSOLUTE (movement from tablets or remote desktop is lost) - ours converts them into deltas.
- One coordinate mode per macro (header IsAbsolute), no mixing inside a file. Two playback modes: Precision (all samples, may run slower than recorded) and StrictSpeed (resamples dense motion to a bounded rate, keeps the duration) - useful for dense game paths, since one SendInput per event tops out at about 4-5 kHz here (input probe above).
- Playback: one SendInput per event; relative moves with MOUSEEVENTF_MOVE_NOCOALESCE; absolute moves with VIRTUALDESK normalised as offset x 65535 / (extent - 1); a partial acceptance count is reported as an error. Mouse events carry no dwExtraInfo marker (only its text-expansion keyboard events are marked), so its own mouse playback cannot be told apart from other tools.
- It calls timeBeginPeriod(1) for the whole process ("15.6 ms default halves the speed"). We keep the design rule: no timeBeginPeriod; the high-resolution waitable timer + QPC spin gives the pacing without a global request.
- Hot keys come from the same LL-hook stream (not RegisterHotKey), stored as Linux evdev codes for portability; mouse buttons may be hot keys, but a bare left or right click counts only with a modifier held. Defaults F8/F9/F10.
- File `.macro`: text, header comments (# Name, # Created, # DurationMs, # IsAbsolute, # Format: CrossMacroFormatV4), then [Script] and [Events]; waits are separate lines "WU,<microseconds>" and "WR,<min ms>,<max ms>" (random wait as data), key lines KP/KR with evdev codes, mouse lines P/R/C; comments and text boundaries as base64 JSON headers; images embedded as header lines. The reader enforces limits (2 GiB, 10 million events, 128 Mi chars per line). Lesson: explicit format version, reader limits for untrusted files, microsecond delays, randomness stored as data. Evdev codes lose the Windows scan code and extended flag - we store VK + scan + extended.

## The owner's games: input path, anti-cheat, display mode (2026-12-16)
| Game | Input backend / mouse | Anti-cheat and rules | Display | Elevated |
|---|---|---|---|---|
| Minecraft Java 1.21.x | LWJGL 3.3.3, GLFW (version JSON 1.21.11 and 1.21.4 on disk) | none in vanilla; servers decide (Hypixel bans macros and autoclickers) | windowed or fullscreen; fullscreen reports QUNS 2, not exclusive (probe above) | no (javaw from the Modrinth launcher) |
| Minecraft Java 26.1-26.2 | LWJGL 3.4.1, GLFW (26.1.2, 26.2 version JSON) | as above | as above | no |
| Minecraft Java 26.3+ | LWJGL 3.4.3, SDL3 (26.3, 26.4-pre-3 version JSON); Raw Input setting removed in 26.3 snapshot 4, mouse "always uses relative mouse mode" in game | as above | as above | no |
| Roblox | Hyperion (Byfron) anti-tamper; mouse lock in first person / Shift Lock and right-button camera | Community Standards + per-experience rules | borderless window | no |
| GTA V (Legacy / Enhanced) | in-game "Mouse Input Method": Raw Input / DirectInput / Windows | BattlEye since September 2024 (GTA Online) | Enhanced is DX12 (no exclusive fullscreen); Legacy DX11 offers exclusive fullscreen | no |
| Counter-Strike 2 | reads raw mouse input (no raw-input toggle in CS2 per community reports; not verified) | VAC; since August 2024 official servers kick players "automating multiple actions from one input" (Snap Tap, null binds), false positives reported | Fullscreen and Fullscreen Windowed; DX11 or Vulkan | no |

Minecraft details
- options.txt key `rawMouseInput` (true/false, default true per the Minecraft Wiki options.txt page). All owner profiles written by 1.21.x-26.2 have `rawMouseInput:true`; the options.txt last written by 26.4-pre-3 (data version 5023) has no such key, which matches the removal. `pauseOnLostFocus:true` everywhere: losing focus opens the pause menu.
- Still to measure by hand (manual test M-15): relative SendInput turns the camera on 1.21.11 with Raw Input on and off and on 26.3 (SDL3); absolute moves give a random camera jump (the GLFW conclusion from the design); Space held 5 / 50 / 100 ms - which holds make a jump (the 50 ms start value). Tool: `InputProbe game <label>` (10 s countdown to focus the game, F12 aborts, Space is always released).

Roblox details
- The 20-minute idle kick: DevForum threads agree on about 20 minutes without player input; Player.Idled fires after about 2 minutes; there is no supported way to disable it; nothing official says which input resets the timer. Still open: a 25-minute test in a private place with a keep-alive preset is a manual test for a later milestone (not done in this session).
- Cursor: DevForum reports for the Microsoft Store (UWP) client of the cursor drifting off screen in first person / Shift Lock and of "teleporting" during right-button camera (attributed to the UWP hardware cursor); a 2026 report says the right-button camera unlocks or drifts when the mouse is moved quickly, and another that LockFirstPerson locks the cursor even when the window is not focused. Troubleshooting text: try the website client and turning off the hardware cursor; never blame the macro by default.

Consequences for the design
- The anti-cheat warning list keeps CS2 ("may be kicked from official servers for input automation"), BattlEye for GTA Online and the Hypixel rule; nothing here needs a new evasion-like feature, and none is added.
- The exclusive-fullscreen case can be tested with GTA V Legacy or CS2 in Fullscreen mode if the owner has them; Minecraft and GTA V Enhanced are not exclusive.

Sources: minecraft.net article "Minecraft 26.3 Snapshot 4"; Minecraft Wiki "Options.txt"; bugs.mojang.com MC-230466; devforum.roblox.com threads "Bypass AFK 20 mins", "Player Idled Function issues", "Roblox Microsoft Application Cursor Drifts Offscreen", "Right click camera unlocks/drifts in Roblox on Windows when lifting or moving mouse quickly", "LockFirstPerson locks mouse cursor when Roblox window is not focused"; wccftech.com "GTA V PC finally gets anti-cheat" (September 2024); pcgamer.com "Valve ... bans Snap Tap keyboard automation from Counter-Strike 2" (August 2024); dexerto.com report on false input-automation kicks.
