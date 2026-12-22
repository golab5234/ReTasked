## What and why


## How it was checked
- [ ] `tools/verify.ps1` passes
- [ ] `tools/smoke.ps1 -Require` passes (for UI changes: I looked at the images it leaves)
- [ ] Logic changes have tests

## Changed tests or expected values
None, or the reason for each one.

## Rules
- [ ] No silenced warnings, no skipped tests, no new binary files outside the allow-list
- [ ] Nothing that circumvents protections or hides input injection
- [ ] Commits are signed off (`git commit -s`)
