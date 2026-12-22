# Code signing policy

Current stage: **0/1 - releases are UNSIGNED.** Every release says so in its notes.

## Plan
| Stage | What ships | Moves on when |
|---|---|---|
| 0. Preparation | CI builds the installer and the ZIP in a repeatable way; static inventory of unsigned PE files with an allow-list; clean Windows 11 VM test with Smart App Control (Evaluation, then Enforcement) | the unsigned pipeline is repeatable and the VM result is recorded |
| 1. 0.x unsigned | installer + portable ZIP, SHA256SUMS, build attestation; README section "Windows warnings and Smart App Control" | several public releases and independent mentions |
| 2. Application | free code signing from SignPath Foundation is requested for the executables, DLLs, input helper and installer | a decision exists |
| 2b. Reserves | Microsoft Store (MSIX) pilot; a paid certificate only if needed | stage 2 refused or too slow |
| 3. winget | the manifest is ready in `packaging/winget`; submitted after a signature and a clean Defender and VirusTotal scan | |

## After approval
Free code signing provided by SignPath.io, certificate by SignPath Foundation. Releases are signed only from tags `v*` on the protected `main` branch, built on GitHub-hosted runners, and every signing request needs manual approval.

## Team roles
| Role | Members |
|---|---|
| Authors (commit access) | the project owner (@golab5234) |
| Reviewers | the project owner (@golab5234) |
| Approvers (approve each signature) | the project owner (@golab5234), with multi-factor authentication |

Contributors submit pull requests; they cannot approve a signature.

## Rules the project follows
- No feature that circumvents protections: no anti-cheat or UAC bypass, no kernel driver, no hidden input injection. The elevated helper starts only with consent at every start.
- No undeclared system changes: HKCU only, with warnings in the installer; the uninstaller removes everything it created ([PRIVACY.md](PRIVACY.md)).
- Only our own code is signed; third-party files are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
- Product name and version in the file metadata are the same in every build of a version.

## Known risk
The SignPath Foundation certificate is shared by all projects the foundation signs; a signature identifies the build service, not this project alone. Check the release attestation as well (`gh attestation verify`).
