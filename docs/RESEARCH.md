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
