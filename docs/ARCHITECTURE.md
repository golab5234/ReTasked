# ARCHITECTURE

How ReTasked is built and why. Measurements behind these choices are in RESEARCH.md ("Stack confirmation", 2026-12-16, and the input and signing sections).

## Platform and project settings
- Windows 11 x64 only. C# on .NET 10, WPF.
- Application project: `<TargetFramework>net10.0-windows10.0.22621.0</TargetFramework>`, `<SupportedOSPlatformVersion>10.0.22621.0</SupportedOSPlatformVersion>`, `UseWPF`, `RuntimeIdentifier win-x64`, `SelfContained`. No `WindowsPackageType`, no Windows App SDK, no `Microsoft.Windows.SDK.Contracts`: the TFM brings the WinRT projection (Microsoft.Windows.SDK.NET.dll and WinRT.Runtime.dll, both Microsoft-signed).
- No single-file publish: modules and native DLLs live in folders.
- Every package version is pinned exactly in Directory.Packages.props, with lock files and NuGet audit on.

## UI library: WPF UI 4.3.0
- WPF's own Fluent theme (`ThemeMode`) is still marked experimental in .NET 10: the compiler reports WPF0001 as an error unless the diagnostic is suppressed, and the API may change or be removed. We do not ship on an evaluation API and we do not suppress diagnostics.
- WPF UI (MIT) gives Fluent 2 controls, `FluentWindow`, Mica and theme switching today. It is pinned to exactly 4.3.0, the newest release.
- Limits we design around: `FluentWindow` drops the backdrop in high contrast; Mica needs `ExtendsContentIntoTitleBar=true` and turns neutral when the window is inactive. So Mica is used only in the editor and settings windows. The compact bar is a solid dark surface.
- Wpf.Ui.dll is not Authenticode-signed upstream; it is listed in the PE inventory used for the Smart App Control checks.

## Processes
- The main process always runs WITHOUT elevation. It owns the UI, settings, macro files and modules.
- Under Administrator Protection an elevated process runs under a separate system-managed account with its own profile, so "restart as administrator" would lose settings and macros. When a target window runs elevated, the program pauses and, after the user's consent at every start, launches a small input helper elevated.
- The input helper only sends input, keeps hooks and the emergency stop, and never reads or writes user files. It exits with the program and after an idle limit, and is a single image with no replaceable DLLs.
- Pipe: the non-elevated program is the SERVER. Explicit DACL (`NamedPipeServerStreamAcl.Create`), not `PipeOptions.CurrentUserOnly` (that rejects an elevated client under both UAC and Administrator Protection). `PIPE_REJECT_REMOTE_CLIENTS`, `FILE_FLAG_FIRST_PIPE_INSTANCE`, a random pipe name and a one-time secret. The helper connects at Identification impersonation level. The server checks the client process image (signature in signed builds, hash otherwise). Commands: send input, release all, stop, ping.
- No toasts from the elevated process.

## Threads in the main process
- Low-level hook thread: only records events into a queue; no UI, no UI Automation, no I/O.
- Playback thread: timing and SendInput; every pressed key and button is released through one exit path, `ReleaseAll()`.
- UI Automation worker thread (MTA): the only place that talks to UI Automation.
- UI thread (WPF dispatcher): never blocks on any of the above.

## UI Automation
- Used for the smart click target (store a UIA selector plus a small image crop; replay UIA element, then image, then normalised coordinates) and for password-field detection.
- One process-wide UIA client (`CUIAutomation8`, `IUIAutomation2`), created and configured once on the worker thread. Measured: the timeouts are shared by every UIA object in the process, so no other component may create its own client with other limits.
- Defaults are ConnectionTimeout 2 s and TransactionTimeout 20 s (measured: a property read on a hung window stalls 20 s). We set short limits (about 500 ms connection, 1 s transaction) and treat `UIA_E_TIMEOUT`, `ERROR_TIMEOUT` and `UIA_E_ELEMENTNOTAVAILABLE` as normal outcomes.
- Before any call, `IsHungAppWindow` is checked; games and fullscreen windows skip UIA completely.

## Recording privacy
- Keyboard recording pauses when focus is in a password field (UIA `IsPassword`), read on focus-change events and cached, never through `ElementFromPoint` per key.
- Fail-closed: key events wait in a memory buffer until the focus is classified and are discarded for a password field; when UIA does not answer in an ordinary application, keyboard recording pauses and the UI says so. Extra paths: a pause hotkey, a clicks-only mode, and a "secret input" action whose value is asked at playback and never stored.
- Keys are recorded only during a visible recording. There is no hidden or background mode.

## Modules
- Optional features ship with the installer as separate assemblies, installed or removed from the program, and are loaded only when installed.
- Each module loads in its own NON-collectible `AssemblyLoadContext` with an `AssemblyDependencyResolver`. Any assembly already loaded in the default context (the contracts, Wpf.Ui, CommunityToolkit.Mvvm) is taken from there, so there is one copy of each shared type.
- Measured with a probe: a UI module with XAML and WPF UI controls loads and renders this way. The same module with its own copy of Wpf.Ui fails ("property FontTypographyStyle already registered"; upstream wpfui issue 1727, open). Modules therefore never carry their own Wpf.Ui.
- Collectible contexts are not used: WPF does not unload assemblies with controls, and collectible contexts skip ReadyToRun code.
- Install, update and uninstall go through a `modules\.pending\` queue that runs at the next start, before any module loads.
- Modules are trusted code (signed, shipped with the installer, verified on load); an `AssemblyLoadContext` is not a security boundary.

## Screen capture and image matching
- Capture: Windows.Graphics.Capture with the cursor excluded and the border request handled as optional; DXGI Desktop Duplication as fallback; minimised windows are detected and reported. Our own windows use `WDA_EXCLUDEFROMCAPTURE`.
- Image matching is our own C# code: normalised cross-correlation (equivalent to TM_CCOEFF_NORMED), optional squared-difference for sprites, masked matching on integral images with SIMD, non-maximum suppression and a narrowed search area.
- OpenCV is NOT part of the first release. Even the slim OpenCvSharp5 runtime (no video I/O, no FFmpeg) is a single 67 MB unsigned native DLL, a Smart App Control and signing risk for a feature our own code covers. If it is ever needed, it is an optional module on OpenCvSharp5 with the slim runtime only.

## OCR
- Behind an `IOcrEngine` interface. Order: Windows.Media.Ocr, then a sparse package (only after release signing exists), then an optional Tesseract module.
- Windows.Media.Ocr is used without a package. Microsoft lists it among APIs that need package identity, but it works unpackaged in practice (measured: no package identity, Polish text with diacritics read exactly). It is tolerated, not guaranteed, so a start-up self-test writes its result to Diagnostics.
- The real failure is a missing language pack: `TryCreateFromUserProfileLanguages()` returns null when no profile language has an OCR pack, and a computer may have only one language (the reference computer has only Polish, no English). The program lists `AvailableRecognizerLanguages`, lets the user choose the language per action, treats a null engine as a normal state and shows the exact `Add-WindowsCapability -Online -Name Language.OCR~~~<tag>~0.0.1.0` command (administrator) to add a pack.
- Tesseract is NOT part of the first release. It becomes an optional module after it, shipped with the installer, only if tests on a clean Windows 11 or on game screenshots show that Windows OCR is not enough. Cost: two unsigned native DLLs (tesseract, leptonica), local MSVC runtime files (Visual Studio redistribution terms), Microsoft.Extensions 11.x dependencies and the tessdata files.
- Windows AI TextRecognizer is not used (NPU devices only, needs package identity).

## Expression language
- Our own Pratt parser and tree evaluator with a fixed function registry, no access to host objects, files, processes or network, and limits on size, depth and steps. No third-party script engine in the core.

## Files and storage
- Macros, settings and modules live under the non-elevated user's profile.
- Controlled Folder Access may block saving to Documents for an unknown program: the access error is detected, the recording is first saved to LocalAppData, and the user gets the steps to allow the app or pick another folder. Never a crash, never a lost recording.
- Opening a macro file never plays it.
