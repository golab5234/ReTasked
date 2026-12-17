# Antivirus and Windows warnings

Macro recorders install keyboard and mouse hooks and send input, which is also what some malware does, so heuristic scanners sometimes flag them. ReTasked is open source, unpacked, not obfuscated, and built by GitHub Actions; every release has SHA256SUMS and a build attestation.

## Check a download
```powershell
Get-FileHash .\ReTasked-<version>-setup-x64.exe -Algorithm SHA256
gh attestation verify .\ReTasked-<version>-setup-x64.exe --repo golab5234/ReTasked
```

## If Microsoft Defender flags it
1. Do not turn Defender off and do not add exclusions for the program.
2. Check the hash as above. If it matches the release, it is the file we built.
3. Report the false positive to Microsoft as a software developer or user: https://www.microsoft.com/wdsi/filesubmission, with the exact detection name shown by Defender. Open an issue here with the detection name and the version so the report can be tracked.

## SmartScreen and Smart App Control
See the README section "Windows warnings and Smart App Control" and [CODE_SIGNING.md](../CODE_SIGNING.md). Releases are unsigned until a signature exists. Smart App Control cannot be bypassed per app and we never ask you to turn it off.

## Other scanners
Single detections from lesser-known engines on VirusTotal are common for this kind of tool. Report them to the vendor; they are not a reason to disable protection.
