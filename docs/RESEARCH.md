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
