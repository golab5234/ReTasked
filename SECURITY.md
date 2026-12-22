# Security policy

## Reporting a vulnerability
Please report privately: on the repository page open **Security > Report a vulnerability** (GitHub private vulnerability reporting). Do not open a public issue for a vulnerability. You get an answer within about 7 days; fixes for confirmed problems are released as soon as they are tested.

## Supported versions
Only the latest release receives fixes while the project is below version 1.0.

## What counts
Anything that lets a normal program or user gain more than they should: the elevated input helper (its pipe, secret and consent), the installer and uninstaller, the file formats (`.retask`, imported `.rec` files are treated as untrusted input), and the update check. Matters of game rules and anti-cheat are not vulnerabilities (see the README FAQ).

## Known limits
- The input helper is started from the install folder, which belongs to the current user. Until the program is signed, a program running as the same user can replace the helper before you consent, and Windows shows "unknown publisher" in the UAC prompt: only click Yes when you started the helper yourself. After signing, the UAC prompt shows the publisher.
- Password fields are recognised through UI Automation; on a very slow system the first characters typed right after clicking into a password field can reach the recording before the answer arrives. Use the Pause key before typing a password.

## Design rules that protect you
- The main program never runs elevated. The input helper starts only after consent, at every start.
- No kernel drivers and no hidden mode, ever.
- Foreign macros are never played automatically. A shortcut opens the preview first, and an approval belongs to the exact content of the file.
- The emergency stop works in every mode, and every key and button the program pressed is released when playback ends.
- A macro recorded inside a window never falls back to screen positions: without the right window it stops and does not click or type.
- Optional update checks request public release metadata once a day. Unsigned builds never fetch installers. See [Privacy](PRIVACY.md).
- Releases are built by GitHub Actions on GitHub-hosted runners and carry a build attestation (`gh attestation verify`) and SHA256SUMS.
