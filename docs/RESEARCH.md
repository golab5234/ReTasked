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
| Minecraft Java 26.3+ | LWJGL 3.4.3 in 26.3, 3.4.3-mojang in [26.4.1](https://piston-meta.mojang.com/v1/packages/2e78ccd27d8b41f8450ba452a9d47689ee544578/26.4.1.json) (2026-12-17), SDL3. Raw Input setting removed in 26.3 snapshot 4, relative mouse mode in game | as above | as above | no |
| Roblox | Hyperion (Byfron) anti-tamper; mouse lock in first person / Shift Lock and right-button camera | Community Standards + per-experience rules | borderless window | no |
| GTA V (Legacy / Enhanced) | in-game "Mouse Input Method": Raw Input / DirectInput / Windows | BattlEye since September 2024 (GTA Online) | Enhanced is DX12 (no exclusive fullscreen); Legacy DX11 offers exclusive fullscreen | no |
| Counter-Strike 2 | reads raw mouse input (no raw-input toggle in CS2 per community reports; not verified) | VAC; since August 2024 official servers kick players "automating multiple actions from one input" (Snap Tap, null binds), false positives reported | Fullscreen and Fullscreen Windowed; DX11 or Vulkan | no |

Minecraft details
- options.txt key `rawMouseInput` (true/false, default true per the Minecraft Wiki options.txt page). All owner profiles written by 1.21.x-26.2 have `rawMouseInput:true`; the options.txt last written by 26.4-pre-3 (data version 5023) has no such key, which matches the removal. `pauseOnLostFocus:true` everywhere: losing focus opens the pause menu.
- Still to measure by hand (manual test M-15): relative SendInput turns the camera on 1.21.11 with Raw Input on and off and on 26.3 (SDL3); absolute moves give a random camera jump (the GLFW conclusion from the design); Space held 5 / 50 / 100 ms - which holds make a jump (the 50 ms start value). Tool: `InputProbe game <label>` (10 s countdown to focus the game, F12 aborts, Space is always released).

Roblox details
- Roblox documents [Player.Idled](https://create.roblox.com/docs/reference/engine/classes/Player#Idled) about two minutes after idle classification, repeating every 30 seconds. Automatic disconnection occurs after at least 20 minutes of inactivity. Which inputs reset the timer remains unconfirmed (checked 2026-12-19).
- Cursor: DevForum reports for the Microsoft Store (UWP) client of the cursor drifting off screen in first person / Shift Lock and of "teleporting" during right-button camera (attributed to the UWP hardware cursor); a 2026 report says the right-button camera unlocks or drifts when the mouse is moved quickly, and another that LockFirstPerson locks the cursor even when the window is not focused. Troubleshooting text: try the website client and turning off the hardware cursor; never blame the macro by default.

Consequences for the design
- The anti-cheat warning list keeps CS2 ("may be kicked from official servers for input automation"), BattlEye for GTA Online and the Hypixel rule; nothing here needs a new evasion-like feature, and none is added.
- The exclusive-fullscreen case can be tested with GTA V Legacy or CS2 in Fullscreen mode if the owner has them; Minecraft and GTA V Enhanced are not exclusive.

Sources: minecraft.net article "Minecraft 26.3 Snapshot 4"; Minecraft Wiki "Options.txt"; bugs.mojang.com MC-230466; devforum.roblox.com threads "Bypass AFK 20 mins", "Player Idled Function issues", "Roblox Microsoft Application Cursor Drifts Offscreen", "Right click camera unlocks/drifts in Roblox on Windows when lifting or moving mouse quickly", "LockFirstPerson locks mouse cursor when Roblox window is not focused"; wccftech.com "GTA V PC finally gets anti-cheat" (September 2024); pcgamer.com "Valve ... bans Snap Tap keyboard automation from Counter-Strike 2" (August 2024); dexerto.com report on false input-automation kicks.

## Signing, Microsoft Store, winget and the NSIS installer (2026-12-16)
All facts below were read on 2026-12-16 from the sources listed at the end of this section.

SignPath Foundation conditions (signpath.org/terms)
- Free OSS subscription: no malware or PUP; OSI licence without commercial dual licensing for all components; no proprietary code (system libraries allowed); actively maintained; "already released in the form that should be signed"; functionality described on the download page.
- Foundation certificate: SignPath Foundation is the publisher; sign own projects and own binaries only; unsigned upstream OSS binaries may be included in signed packages, but the Foundation "reserves the right" to require fully signed packages later; SBOM may become mandatory.
- "No hacking tools": no features that identify or exploit vulnerabilities or circumvent security measures of the execution environment. Our answer: no anti-cheat, UAC or SAC bypass, no kernel driver, no stealth or hidden injection; the elevated helper starts only after consent at every start.
- End users: data sent to systems not chosen by the user needs a privacy policy, shown during installation, with an install option to turn it off (the update check is covered by the privacy page and the opt-out at install); no system configuration changes without proper warnings; uninstallation must exist.
- Team: MFA for SignPath and GitHub for every member; roles Authors, Reviewers, Approvers.
- Website: the term "Code signing policy" on the home page and the download/release pages; the sentence "Free code signing provided by SignPath.io, certificate by SignPath Foundation"; team roles; a privacy policy link.
- Configuration: every signed binary has product name = project name and the same product version in each build, enforced by file metadata restrictions; every release needs manual approval; builds must be verifiable from source.
- Reputation: executables need "a certain verifiable reputation"; no arbitration; the Foundation asks applicants not to argue policy.
- Nothing in the current terms blocks a macro recorder. The plan in the design (stage 2 after real releases and independent mentions) stays.

SignPath technical details (docs.signpath.io)
- Artifact elements include `<pe-file>`, `<msi-file>`, `<cab-file>`, `<catalog-file>`, `<appx-file>` and `<msix-file>` (.msix, .msixbundle); there is no NSIS element, so the installer is a `<pe-file>`. Whether the Foundation programme signs MSIX is still not stated anywhere (ask at application time).
- The GitHub connector checks that a GitHub workflow built the artifact, that origin metadata comes from GitHub, that the artifact was uploaded as a workflow artifact first and, for OSS projects, that every job leading to the request ran on GitHub-hosted runners (now stated in the SignPath GitHub documentation).
- Policies: `github-build-policies` (`disallow_reruns`; `runners` with the GitHub-hosted switch - the page spells it `require_github_hosted` in the example and `required_github_hosted` in the table, so use the spelling the SignPath policy editor accepts) and `github-scm-policies` with `ruleset_constraints` (each rule must be covered by an active GitHub ruleset; `allow_bypass_actors`; `enforced_from`).
- Draft policy matching the existing rulesets (main: deletion, non_fast_forward, required_linear_history, pull_request, no bypass actors; tags v*: deletion, non_fast_forward, update, no bypass actors). No required review count, because a one-person project cannot approve its own pull requests:
```yaml
github-build-policies:
  version: '1.0'
  disallow_reruns: true
  runners:
    required_github_hosted: true
github-scm-policies:
  version: '1.0'
  ruleset_constraints:
    - allow_bypass_actors: false
      rules:
        - type: deletion
        - type: non_fast_forward
        - type: required_linear_history
        - type: pull_request
```
- Action `signpath/github-action-submit-signing-request`: newest tag v3.2 = commit a2c5b60d9c75f073142b653c354b632eedce097b (pin this SHA), runtime node24; inputs include api-token, organization-id, project-slug, signing-policy-slug, artifact-configuration-slug, github-artifact-id, wait-for-completion, output-artifact-directory. The documentation example uploads with `actions/upload-artifact@v7`.

SignPath application pack (filed by the owner at stage 2)
- Repository: README with description, screenshots or GIF, download section, FAQ (anti-cheat, why no drivers or stealth mode) and a "Code signing policy" heading linking to CODE_SIGNING.md; the same heading in every release note.
- CODE_SIGNING.md (stages, roles: the owner as Author, Reviewer and Approver, manual approval of every signature, privacy link, risk of the shared certificate), PRIVACY.md, SECURITY.md, LICENSE (MIT), THIRD-PARTY-NOTICES.md, CHANGELOG.md.
- Evidence: 3-4 public releases over about two months, issue traffic, links to independent mentions, a reproducible CI build on GitHub-hosted runners with ProductName ReTasked and the version from the tag, MFA on GitHub and SignPath.
- Questions to ask in the application: (1) does the Foundation programme sign `<msix-file>` for an identity package with external location and for a full MSIX; (2) is an NSIS installer signed as `<pe-file>` with two signing requests per release (uninstaller, then installer) acceptable; (3) any concern about a macro recorder that injects input (answer prepared above under "No hacking tools").

Microsoft Store policies (version 7.20, published 2026-09-15, effective 2026-10-22)
- 10.2.2: no change or extension of the described functionality through "any form of dynamic inclusion of code"; the example given is downloading and running a remote script. 10.2.8: supported methods and user consent to change any Windows setting; accessibility or undocumented APIs used in unsupported ways count as unsupported. The change history shows no edits to either clause in 7.18-7.20 (10.2.8 was added in 7.17).
- 10.2.9: a non-gaming product may be listed with a direct HTTPS link to an .exe or .msi, but the binary AND all its PE files must be signed with a certificate chaining to the Microsoft Trusted Root Program, the URL must be versioned and immutable, the install must be silent and the installer standalone. This route therefore exists only after signing and only if every PE (including third-party DLLs) is signed; it is not a reserve before SignPath. The MSIX pilot stays the reserve, because Microsoft signs Store MSIX packages.
- Pilot design (stage 2b-a): a full-trust desktop MSIX (`runFullTrust`); macros are user data run by the described engine; no module downloads in the Store variant (modules only inside the package, otherwise 10.2.2); no own updater (Store updates); file associations and the startup task declared in the package manifest instead of HKCU keys; the default-app button opens ms-settings (a supported method with user consent, 10.2.8); no elevated helper in the pilot. Certification notes: the keyboard and mouse hooks record only while the user records, playback is visible and stops with the emergency key, no remote code, no Windows settings changed.
- Certification questions to answer with the pilot: is a low-level keyboard/mouse hook plus SendInput accepted under 10.2.2/10.2.8; is `runFullTrust` accepted for this category; does a Store-signed package start with SAC in Enforcement without reputation.

Identity package with external location ("sparse package"), per-user and without admin
- Microsoft Learn ("Grant package identity by packaging with external location"): per-user registration with `Add-AppxPackage -Path <package> -ExternalLocation <install folder>` or the PackageManager API (`AddPackageByUriAsync` with `AddPackageOptions.ExternalLocationUri`); unregister with `RemovePackageAsync`. Machine-wide provisioning needs elevation; per-user does not. Needs Windows build 19041 or later.
- The package must be signed with a certificate trusted on the target computer; a self-signed certificate works only after importing it into TrustedPeople. The manifest Publisher must equal the certificate Subject.
- Consequences: unsigned builds have no identity package (importing a certificate on users' computers is a system change we never make); after signing, the Publisher is the SignPath Foundation subject and the package is a SignPath `<msix-file>` (open question above). Registration is done by the signed application on first start through PackageManager (no PowerShell, no installer plugin) and removed by the uninstaller calling the application before files are deleted. Whether an identity package is needed at all depends on the stack review (OCR, notifications).

NSIS
- 3.13 (2026-09-27) is the newest release; the 3.14 entry in the changelog is unreleased. 3.12 (2026-04-19) fixed a privilege escalation (Low IL temp directory when elevated); 3.11 retries creating a restricted $PLUGINSDIR. 3.13 itself only fixed an nsExec crash and the build target. makensis 3.13 is installed on the reference computer.
- Goal: zero plugins. Everything the installer needs is built in: File, WriteRegStr/DeleteRegKey in HKCU, CreateShortcut, Delete/RMDir, Exec/ExecWait, MessageBox, FindWindow, and the license, components, directory and instfiles pages. Things that pull in a plugin and are therefore avoided: Modern UI Welcome and Finish pages and custom pages (nsDialogs), the language selection dialog (LangDLL), System::Call (System), nsExec, Banner, UserInfo. Replacements: the privacy page is a second license-type page with its own header; the update-check opt-out is a section on the components page; the language follows the Windows UI language without a dialog; a running copy is detected by a rename/delete attempt with a Retry message box (the updater closes the application before `/S`).
- With zero plugins nothing is extracted to $PLUGINSDIR, so Smart App Control sees only the installer and uninstall.exe, both signed after stage 2 (the uninstaller copies itself to %TEMP% before running, which is the same signed file). A CI check fails the build if an installer script calls a plugin (`::`).
- Smart App Control on the reference computer: the registry reports state 2 (Evaluation), but a test installer that called System::Call, carried a Zone.Identifier stream (ZoneId=3) and extracted System.dll to %TEMP%\nsiXXXX.tmp ran without any CodeIntegrity event (the log has no 3076/3077 entry at all since 2026-11-13). The reference computer cannot give SAC evidence; the clean-VM test stays required.
- Uninstaller signing: `!uninstfinalize` (3.08+) runs a synchronous command after the uninstaller is generated, with %1 replaced by its file name. Pass 1 can therefore export the unsigned uninstaller with `!uninstfinalize 'copy /Y "%1" "<artifact folder>\uninstall.exe"'` without building and running an inner installer (the older wiki recipe); pass 2 packs the signed copy with `File` instead of `WriteUninstaller`. The wiki also notes that a dummy `!uninstfinalize` avoids bogus header fields in the uninstaller.

winget
- Manifest schema documentation in winget-pkgs goes up to 1.28.0; winget-cli v1.30.320 (2026-12-08); Komac v2.17.2 (2026-11-03) needs a classic token with `public_repo` (a fine-grained token cannot open the pull request to winget-pkgs); winget-releaser's newest release is v2 (2025-01-27).
- `ElevationRequirement: elevationProhibited` is now documented: the installer must not run elevated and winget blocks the install when it runs elevated. It is kept: an elevated run under another administrator account would install into the wrong profile.
- For Nullsoft installers winget supplies the silent switches itself. AppsAndFeaturesEntries are used when name, publisher or version in Apps & Features differ from the manifest; our uninstall key name is constant, so no version-carrying product code exists.
- Draft installer manifest (the first submission is created with `komac new`, which writes the schema version it supports):
```yaml
PackageIdentifier: ReTasked.ReTasked
PackageVersion: 1.0.0
InstallerType: nullsoft
Scope: user
InstallModes: [interactive, silent, silentWithProgress]
UpgradeBehavior: install
ElevationRequirement: elevationProhibited
FileExtensions: [rec]
Installers:
  - Architecture: x64
    InstallerUrl: https://github.com/golab5234/ReTasked/releases/download/v1.0.0/ReTasked-1.0.0-setup-x64.exe
    InstallerSha256: <from SHA256SUMS>
AppsAndFeaturesEntries:
  - DisplayName: ReTasked
    Publisher: ReTasked
    DisplayVersion: 1.0.0
ManifestType: installer
```
  The locale manifest carries PackageName, Publisher, License MIT, LicenseUrl, ShortDescription, PrivacyUrl (PRIVACY.md), PublisherUrl and ReleaseNotesUrl. FileExtensions lists our own macro extension next to `rec` once its name is final.

Paid reserves (prices on 2026-12-16)
- Certum Open Source Code Signing on SimplySign: 49 EUR (activation code for an own card 25 EUR), 1 year, name in the certificate, manual signing.
- SSL.com IV: 129 USD for 1 year; eSigner cloud signing tier 1 = 20 signings per month for 20 USD/month or 180 USD/year (30-day free start). The design figure of 249 USD for the certificate is outdated.
- Public code-signing certificates are capped at 458 days since 2026-03-01 (SSL.com enforces it from 2026-02-27).

Open points
- Third-party managed DLLs in the package (for example Wpf.Ui.dll) are allowed unsigned by SignPath, but Smart App Control may block them; their Authenticode status is checked in the unsigned-PE inventory, and a single-file publish is a candidate mitigation to measure in the clean-VM test, not a decision.

Sources: signpath.org/terms; docs.signpath.io/artifact-configuration/reference; docs.signpath.io/trusted-build-systems/github; github.com/signpath/github-action-submit-signing-request (tags, action.yml at v3.2); learn.microsoft.com/windows/apps/publish/store-policies (7.20) and store-policies-change-history; learn.microsoft.com/windows/apps/desktop/modernize/grant-identity-to-nonpackaged-apps; devblogs.microsoft.com/insidemsix/sparse-package (2026-11-03); nsis.sourceforge.io/Docs (Chapter 5, Modern UI 2 readme, Appendix F) and the wiki page "Signing an Uninstaller"; github.com/microsoft/winget-pkgs doc/Authoring.md and doc/manifest/schema/1.28.0/installer.md; github.com/russellbanks/Komac README; shop.certum.eu; ssl.com IV product page and "eSigner Pricing for Code Signing".

## Stack confirmation: UI library, OCR, UI Automation, modules (2026-12-16)
Measured on the reference computer (Windows 11 build 26300.10251, .NET 10.0.15, SDK 10.0.404) with tools/StackProbe and tools/ModuleProbe; package facts read from the nuget.org v3 API on 2026-12-16.

WPF Fluent theme
- `Application.ThemeMode` and `System.Windows.ThemeMode` still raise diagnostic WPF0001 ("for evaluation purposes only and is subject to change or removal") as an ERROR in .NET 10 (scratch project, SDK 10.0.404). Using it would need a suppressed diagnostic. WPF UI stays the UI library.
- WPF-UI 4.3.0 (2026-05-04) is still the newest release; licence MIT (WPF-UI and WPF-UI.Abstractions), no vulnerable or deprecated packages. Wpf.Ui.dll is NOT Authenticode-signed: it goes into the unsigned-PE inventory.
- lepoco/wpfui issue 1727 (Wpf.Ui cannot load in a second AssemblyLoadContext since 4.2.1) is still OPEN (updated 2026-12-15).

Module loading (tools/ModuleProbe: host + contracts + a UI module with XAML and WPF UI controls)
- Non-collectible AssemblyLoadContext with AssemblyDependencyResolver; `Load` returns null for assemblies already loaded in Default (contracts, Wpf.Ui): the contract cast works, the module's XAML UserControl (InitializeComponent, ui:TextBlock, ui:Button) loads and renders; one copy of Wpf.Ui in the process (artifacts/moduleprobe/module-shared.png).
- Same module with its own copy of Wpf.Ui in the module ALC: XamlParseException, innermost ArgumentException "property FontTypographyStyle already registered by TextBlock". This reproduces issue 1727: a module must take Wpf.Ui from Default.

Windows.Media.Ocr in an unpackaged, self-contained app
- Project: `net10.0-windows10.0.22621.0`, SupportedOSPlatformVersion 10.0.22621.0, UseWPF, win-x64, SelfContained, no WindowsPackageType, no Windows App SDK. GetCurrentPackageFullName returns 15700 (APPMODEL_ERROR_NO_PACKAGE): the process really has no package identity.
- OCR works without a package: engine creation 4 ms, recognition of a 1000x300 test image 11 ms, MaxImageDimension 10000.
- This computer: user profile language `pl` only; AvailableRecognizerLanguages = `pl` only; IsLanguageSupported(en-US) = False, (pl-PL) = True. So a Polish OCR pack exists and is installed with the Polish display language; English is NOT available unless its pack is added.
- Result with the `pl` engine: the Polish pangram with all nine diacritics and the digits were read exactly; "fox jumps" lost the space; on the dark HUD-style line "Gold" became "Go" + l-with-stroke. The recognition language matters for game text: let the user choose it per action and suggest the en-US pack for English games.
- The CsWinRT projection (Microsoft.Windows.SDK.NET.dll 25 MB, WinRT.Runtime.dll 0.5 MB) is signed by Microsoft Corporation; the .NET runtime files are signed by .NET. They are listed in the PE inventory as Microsoft-signed, not as unsigned.
- Still open: a clean Windows 11 (en-US only, and a language without an OCR pack) with the same self-contained build.

UI Automation timeouts (CUIAutomation8 / IUIAutomation2, against a hung WPF window in a child process)
- Defaults read from a fresh object: ConnectionTimeout 2000 ms, TransactionTimeout 20000 ms (confirmed, not only documented).
- The timeouts are shared by every CUIAutomation8 object in the process: after setting 500/1000 ms on one object, a second fresh object reports 500/1000. One process-wide UIA client, configured once.
- Defaults against the hung window: ElementFromHandle fails with 0x800705B4 (ERROR_TIMEOUT) after 2001 ms; reading CurrentName of an element taken before the hang fails with 0x80131505 (UIA_E_TIMEOUT) after 20096 ms.
- With 500/1000 ms: ElementFromHandle 0x800705B4 after 501 ms; CurrentName 0x80131505 after 1005 ms. Short limits work as documented and turn a 20 s stall into about 1 s.
- Windows marked the window hung (IsHungAppWindow = True) about 5 s after it stopped pumping messages; that is a cheap pre-check before any UIA call.

OpenCV and Tesseract packages
- OpenCvSharp5 5.1.0.20261213 (Apache-2.0). OpenCvSharp5.runtime.win contains OpenCvSharpExtern.dll 79 MB and opencv_videoio_ffmpeg510_64.dll 39 MB (FFmpeg). OpenCvSharp5.runtime.win.slim contains only OpenCvSharpExtern.dll 67 MB, modules core, imgproc, imgcodecs, calib3d, features2d, flann, objdetect, photo, ml, video, barcode; videoio, highgui, dnn and contrib disabled. Both native DLLs are unsigned third-party PE files.
- TesseractOCR 5.5.8 (2026-12-12, Apache-2.0): managed TesseractOCR.dll plus native tesseract55.dll (2.9 MB) and leptonica-1.87.0.dll (5.3 MB) per architecture; depends on Microsoft.Extensions.Logging.Abstractions and Microsoft.Extensions.ObjectPool >= 11.0.1 and System.Reflection.Emit >= 4.7.0.
- H.NotifyIcon.Wpf: the feed lists only prerelease builds after 2.4.1 (2.5.0-beta.3, 2.5.0-dev.2); WPF-UI.Tray is at 4.3.0.

## Playback timing baseline and input backends (2026-12-16)
Tool: `ReTasked.exe --timing 30 <state> <file>` (the real app; deadlines 1-5 ms apart as absolute QPC times, waited on exactly like playback: high-resolution waitable timer + stop event, then a QPC spin; power-throttling opt-out on, no timeBeginPeriod, 200 ms warm-up). Reference computer as above, 30 s per state, about 10,000 deadlines per run. Raw results: docs/evidence/timing-baseline-2026-12-16.json.

| Window state | error p50 | p99 | p99.9 | max | > 1 ms | > 2 ms | timer overshoot p99 / max | final margin |
|---|---|---|---|---|---|---|---|---|
| visible | 0.2 us | 0.7 us | 252 us | 14.8 ms | 5 | 5 | 685 us / 1.68 ms | 1.04 ms |
| minimised | 0.2 us | 0.6 us | 362 us | 14.8 ms | 6 | 5 | 688 us / 1.48 ms | 1.11 ms |
| hidden (tray only) | 0.2 us | 0.6 us | 226 us | 15.8 ms | 6 | 5 | 723 us / 1.53 ms | 1.44 ms |

Conclusions:
- p99 is far under 1 ms in all three states: the waitable timer plus spin does not depend on the window being visible, so the Windows 11 timer-resolution drop for hidden windows does not hit this design. The adaptive margin settles at 0.7-1.4 ms (timer overshoot p99 about 0.7 ms, max about 1.5-1.7 ms), matching the start values of the design.
- Every 30 s run has ONE stall of about 15-20 ms at the same moment, roughly 30 s after process start (the five late samples are one stall and its catch-up). It is not a garbage collection (0 collections, 0 ms GC pause during the run) and it does not appear in a 10 s run. Cause still unknown; "never > 2 ms" is therefore NOT met yet and stays an open item. The engine re-anchors only after 50 ms, so such a stall plays a few events late in a short catch-up. The fourth state (a game maximised in front) and the stall are part of the manual timing test.
- Measured: Windows did not time out a low-level hook callback for input injected by the hook's own process (a callback that slept 1100 ms and 2500 ms delayed the event by that long and the hook stayed installed). A silent removal cannot be provoked from our own tests; the reinstall path is tested by unhooking on the hook thread while keeping the handle.
- Measured: the low-level keyboard hook reports right Shift (scancode 0x36) with the extended flag; the recorder stores it without the flag (0x36 is not an E0 key) and the replayed key equals the recorded one.
- Measured: SendInput of a mouse event can be preceded by a synthesized move with the same dwExtraInfo in the mouse hook; tests match events by message type, not by position in the stream.

## Named pipe flags in .NET and the elevated input helper (2026-12-17)
- System.IO.Pipes (dotnet/runtime, NamedPipeServerStream.Windows.cs) builds pipeMode from the transmission mode only: PIPE_REJECT_REMOTE_CLIENTS is never set. FILE_FLAG_FIRST_PIPE_INSTANCE is added only when maxNumberOfServerInstances is 1. PipeOptions.CurrentUserOnly becomes an ACL for the current user SID and is stripped from the flags.
- Consequence: a pipe that must refuse remote clients is created with CreateNamedPipeW and handed to NamedPipeServerStream through its SafePipeHandle constructor.
- Measured on Windows 11 26300: a second server with the same name fails with ERROR_PIPE_BUSY (231); FILE_FLAG_FIRST_PIPE_INSTANCE against a name already created by another process fails with ERROR_ACCESS_DENIED (5). A client connecting with TokenImpersonationLevel.Identification gives the server a token at level 1 (SecurityIdentification) after ImpersonateNamedPipeClient.
- UI Automation password detection: CUIAutomation8 with ConnectionTimeout 500 ms and TransactionTimeout 1000 ms (read back from IUIAutomation2); IsPassword is true for a WPF PasswordBox and false for a TextBox.

## Playback stall about 30 s after start: tiered compilation (2026-12-17)
- Symptom: the timing baseline (docs/evidence/timing-baseline-2026-12-16.json) showed one late wait of 15-20 ms about 30 s after process start. Nine runs of 90 s (3 each: window visible, minimised, hidden) all showed it at 30.86-31.18 s, always one event (the following waits were late by the remaining part of it).
- Not the garbage collector (0 collections, 0 ms pause), not a timer overshoot (the timer fired on time), not contention. The JIT counters grew by 1-2 methods around it. The time matches the runtime's switch of hot methods from tier 0 to tier 1 (call counting, installing the new code), which suspends all threads once.
- Experiments: `DOTNET_TieredPGO=0` shortened it to 4.3 ms; `DOTNET_TieredCompilation=0` removed it (max 0.85 ms in 50 s).
- Fix: `TieredCompilation=false` in the app and the input helper (runtimeconfig `System.Runtime.TieredCompilation: false`). Startup cost: the smoke start-to-exit time stays 2.2-2.8 s (default 1.6-2.8 s), framework code is ReadyToRun and is used as it is. Result: nine runs of 50 s over the same states, p99 0.5 us, no wait later than 2 ms (largest 1.95 ms), see docs/evidence/timing-stall-2026-12-17.json.
- A game in the foreground (maximised) is still a manual measurement.

## Toolbar and timeline editing (2026-12-20)

- [WPF Window](https://github.com/dotnet/wpf/blob/main/src/Microsoft.DotNet.Wpf/src/PresentationFramework/System/Windows/Window.cs) adds WS_MINIMIZEBOX for CanMinimize without a sizing frame. NoResize omits both. Changing WindowState on a visible window calls SW_MINIMIZE, which activates another window. [ShowWindow](https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-showwindow) offers SW_SHOWMINNOACTIVE to keep the current foreground window.
- [Windows shortcuts](https://support.microsoft.com/en-us/accessibility/windows/keyboard-shortcuts-in-windows) operate on the active window. A non-activating toolbar cannot count on Win+Down or first-click minimization. [Show Desktop](https://devblogs.microsoft.com/oldnewthing/20040527-00/?p=39153) can cover a window without minimizing it. Check the actual state on Windows.
- [Pulover's Macro Creator](https://www.macrocreator.com/docs/Main.html) undoes a history step. [Macro Recorder](https://www.macrorecorder.com/doc/edit/) supports Ctrl and Shift selection. Its [keyboard actions](https://www.macrorecorder.com/doc/keyboard/) distinguish a complete press from separate down/up events and retain scan and extended key information. Keep timing and physical identity in the underlying actions even when displaying a pair.
- [WPF ThreadFilterMessage](https://learn.microsoft.com/dotnet/api/system.windows.interop.componentdispatcher.threadfiltermessage) receives keyboard messages. During a short, explicit key selection, read the scan code and extended bit from [WM_KEYDOWN](https://learn.microsoft.com/windows/win32/inputdev/wm-keydown) to distinguish keypad Enter and right-hand modifiers. End capture on focus loss or timeout.
- Windows 11 desktop check, 2026-12-20. The Minimize button left a second window in front. From that window, one taskbar click activated ReTasked and the second minimized it. Another click restored the same position, topmost style and display affinity (0x11). Win+Down minimized only the active toolbar. Win+D minimized the toolbar and a second Win+D restored it. Close exited the idle app.

## Configurable hotkeys and a pixel colour wait (2026-12-21)
Sources: Microsoft Learn pages for RegisterHotKey, GetPixel, DisplayConfigGetDeviceInfo / DISPLAYCONFIG_DEVICE_INFO_TYPE, SetWindowDisplayAffinity and BitBlt (read 2026-12-21), plus the input probe results above.
- RegisterHotKey: F12 is reserved for the debugger and should never be registered, even with no debugger running (kernel and just-in-time debuggers); measured here too (error 1409). F12 as a configured hotkey therefore relies on the hook and the key-state poller only, and the settings page warns about it. MOD_NOREPEAT stops repeated WM_HOTKEY. Registering a combination that another program already holds fails: the page names the key and says it collides with another program.
- Ctrl+Alt is how Windows reports AltGr on layouts such as Polish (the fake left Ctrl with scan 0x21D): such a chord is rejected. Shift with a letter, digit or punctuation key types a character and is rejected like the bare key.
- The program already had every layer keyed on the hotkey settings object (hook commands, RegisterHotKey, the stop-key poller, the playback stop probe, the recording and playback filters, tooltips); only the settings were constant. The elevated input helper receives its stop key on its command line, so a changed stop key needs a protocol message.
- GetPixel on the screen DC returns CLR_INVALID (0xFFFFFFFF) for a point outside the clipping region; that value must be treated as a read error, never as a colour. The process is per-monitor DPI aware, so the screen DC works in physical pixels, negative coordinates included.
- A window with WDA_EXCLUDEFROMCAPTURE (the ReTasked bar) does not appear in captures: a read under the bar returns what is behind it, not what the user sees, hence the warning when a point lies under the bar. Protected (DRM) content and some exclusive fullscreen games can return black or stale pixels: the UI says so and nothing tries to get around it.
- HDR: DisplayConfigGetDeviceInfo with DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO (9) reports advancedColorEnabled per target. With Advanced Color on, DWM composes in FP16 and GDI returns SDR content at the "SDR content brightness" level, so colours picked in one mode may not match in the other. The wait stores the HDR state at pick time and warns when it differs; no promise of matching until a test on the owner's monitor.

## Project page (2026-12-22)
Sources: GitHub Docs pages on [attaching files](https://docs.github.com/en/get-started/writing-on-github/working-with-advanced-formatting/attaching-files), [READMEs](https://docs.github.com/en/repositories/managing-your-repositorys-settings-and-features/customizing-your-repository/about-readmes), [social previews](https://docs.github.com/en/repositories/managing-your-repositorys-settings-and-features/customizing-your-repository/customizing-your-repositorys-social-media-preview) and [accessibility settings](https://docs.github.com/en/account-and-profile/how-tos/account-settings/managing-accessibility-settings), [WCAG 2.2.2](https://www.w3.org/WAI/WCAG22/Understanding/pause-stop-hide.html), and the README files of PowerToys, Files, ShareX, Rufus, PyMacroRecord, atbswp and OntyTask.
- The large Windows apps open with a name, one sentence, a picture and a short way to the download. The three small macro recorders show a static picture first or keep the demo near the end, so a demo at the top is a real difference. Published numbers on GIFs and stars come from blog posts without a method and were not used.
- Images and GIFs may be up to 10 MB. The docs do not say that a video committed to the repository plays in a README, so the demos are GIFs. One shared palette and storing only what changes keep 25 frames per second at 1 to 3 MB each.
- GitHub follows the system setting for reduced motion for animated images. Every animation has a text description, no flashing, and a last frame that holds the result.
- The social preview is 1280 x 640 and under 1 MB. It is uploaded by hand in the repository settings; `docs/screenshots/social-preview.png` is the source.
- The toolbar and editor in the demos are rendered from the real windows. The farm, training and fishing games around them are drawn for the demos and copy no real game, and the README says so. Office scenes (invoices, a sales report) were tried first and looked unrealistic.
- The Slim packages come first because 85 to 105 MB puts people off. They need the .NET Desktop Runtime 10 (60 MB from Microsoft, once). The Slim program start file contains the standard Microsoft message that offers the download when the runtime is missing; the Slim installer itself does not check for it.

## Typed text, window positions and macro shortcuts (2026-12-22)
- `KEYEVENTF_UNICODE` (Microsoft Learn, KEYBDINPUT): `wVk` must be 0, `wScan` carries one UTF-16 unit, the flag combines only with `KEYEVENTF_KEYUP`. The target receives `VK_PACKET` and `TranslateMessage` turns it into `WM_CHAR`, so the keyboard layout does not matter. A character outside the BMP needs two units; ReTasked sends both in one `SendInput` call. A program that reads scan codes or Raw Input (many games) does not see this text.
- A new line and a tab are sent as the real Enter and Tab keys: many programs react to the key press and not to the character.
- `GetClientRect` gives a size with its origin at 0,0; `ClientToScreen` turns the corner into screen coordinates, which are negative on a monitor to the left of or above the primary one. The program is per-monitor DPI aware, so both are physical pixels.
- `GetDpiForWindow` reports 96 for a program that is not DPI aware, so the scale used for window positions is the scale of the monitor the window is on.
- Pixel offsets do not scale. A window with another scale and another client size has moved its content, so playback stops; a window with the same client size in pixels (typical for games) keeps its layout.
- Versions up to 0.4.1 ignore an unknown coordinate space only by refusing the file, and play the older `client` space as screen positions. Window positions therefore use new action types marked critical: older versions show the macro and refuse to play it.
- `RegisterHotKey` (Microsoft Learn): identifiers 0x0000-0xBFFF, fails when another program owns the shortcut, works while an elevated window is in front.
- Sources: https://learn.microsoft.com/en-us/windows/win32/api/winuser/ns-winuser-keybdinput, https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-clienttoscreen, https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-getclientrect, https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-registerhotkey

## Windows 10, package managers and the comparison with TinyTask (2026-12-22)
- .NET 10 [supported systems](https://github.com/dotnet/core/blob/main/release-notes/10.0/supported-os.md): Windows 11 23H2 to 26H1, and of Windows 10 only Enterprise and IoT editions (21H2, 1809, 1607). Windows 10 Home and Pro 22H2 left Microsoft support on 2025-10-14, so the README does not promise a fix for every Windows 10 problem.
- `PROCESS_POWER_THROTTLING_IGNORE_TIMER_RESOLUTION` came with Windows 11. The documentation does not say what Windows 10 does with an unknown bit in the mask; the program tries again without it when the call fails. Measured on Windows Server 2022 (build 20348): efficiency mode can be set, but `GetProcessInformation` does not report it back.
- `WDA_EXCLUDEFROMCAPTURE` exists since Windows 10 version 2004, which is the oldest supported build. High-resolution waitable timers exist since version 1803. `DwmSetWindowAttribute` answers an unknown attribute with an error code, not an exception.
- Hosted runners have no Windows 10 client. Windows Server 2022 (build 20348) is the closest one: it lacks the calls that came with Windows 11. A real Windows 10 PC is still a manual test.
- winget: schema 1.12.0, `nullsoft` installer, user scope, `Microsoft.DotNet.DesktopRuntime.10` as a dependency; checked with `winget validate`. Scoop: `suggest` names the runtime, because a hard dependency would need the `versions` bucket.
- TinyTask, from [tinytask.net](https://tinytask.net), its FAQ and revision history: 36 KB, freeware, last version 1.77, compiles macros to EXE, toolbar enlarged in 1.70 for 1440p and 4K. No pixel condition, window positions or auto clicker are listed. The download page also has a separate "With Editor" build without a version number and lists no checksums. Recordings made at 150% scaling hold scaled coordinates (measured on `.rec` files).

## Playback of fast mouse moves and coarse camera steps (2026-12-27)
Measured with the real engine, SendInput and the low-level hooks of the program, every injected event captured and blocked by a test hook; 4 s per run, a click every 200 ms, 16 logical processors, "load" = one busy thread per processor at normal priority.

| Macro | Playback time before / after | Latest click before / after | Distance between moves before / after (p50) |
|---|---|---|---|
| 1000 moves/s | 4.0 / 4.0 s | no change (under 0.05 ms with load) | 1.0 / 1.0 ms |
| 8000 moves/s | 4.8 / 4.0 s | 773 / 1.0 ms | 0.14 / 0.5 ms |
| 8000 moves/s, load | 5.6 / 4.0 s | 1484 / 0.4 ms | 0.14 / 0.5 ms |
| camera, 125 steps/s | 4.0 / 4.0 s | 0.03 / 0.02 ms | 8.0 / 2.0 ms |

- One SendInput call takes 0.1-0.2 ms (p50) and up to several ms at times, because it returns after all low-level hooks were called. 8000 calls a second do not fit into a second, so the schedule slipped and was re-anchored again and again.
- Busy processors were not the cause: the playback thread kept its time with one busy thread per processor.
- The coarse camera steps come from the limit for background Raw Input (about 125 reports a second, see above). The sum is exact, only the time inside a step is unknown; an even spread is the closest estimate.
- Without a run on the reference computer: programs with slow hooks of their own, a game in front, a PC with few processors.
