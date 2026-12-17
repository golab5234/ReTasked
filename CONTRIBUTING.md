# Contributing

Thank you for helping. Small, focused pull requests are easiest to review.

## Build and test
```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/verify.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools/smoke.ps1 -Require
```
`verify.ps1` builds without warnings and runs all tests (errors on screen, full log in `artifacts/verify.log`). `smoke.ps1` starts the real built program and checks that its window, tray icon and hooks come up; read the PNG it leaves in `artifacts/smoke` for any UI change. Scripts run in Windows PowerShell 5.1 and in Constrained Language Mode: no `Add-Type`, no classes, no static .NET calls, ASCII only.

## Rules
- Warnings are never silenced (`#pragma warning disable`, `SuppressMessage`, `NoWarn`, skipped tests). Fix the cause.
- Logic changes come with tests; a test name starts with the feature id it proves (`M1_003_...`).
- Safety first: the emergency stop always works, and every key or button the program presses is released through the single exit path `ReleaseAll()`.
- Out of scope, will be declined: anti-cheat circumvention, "stealth" or hidden input injection, kernel drivers, features meant to defeat protections.
- Nothing is hard-coded to one computer: resolution, DPI, monitors and paths come from the system.
- Text in the repository is English. Polish UI strings live in `*.pl.resx`.
- Why did a test or snapshot change? Say so in the pull request template.

## Sign-off (DCO)
Add `Signed-off-by: Your Name <you@example.com>` to every commit (`git commit -s`). It certifies the [Developer Certificate of Origin](https://developercertificate.org/): you wrote the change or have the right to submit it under the MIT licence, and you are responsible for it, whatever tools helped you write it.

## Translations
UI strings are in `src/ReTasked/Localization` (`Strings.resx` for English, `Strings.pl.resx` for Polish). A new language needs both files and the same keys.

## Binary files
New binary files are accepted only under `docs/screenshots/`, `assets/`, `tests/data/` and `installer/`, and the owner reviews each one (CI fails otherwise).
