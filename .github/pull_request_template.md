## What and why


## How it was checked
- [ ] `tools/verify.ps1` passes
- [ ] `tools/smoke.ps1 -Require` passes, and for UI changes I read the PNG it leaves
- [ ] Logic changes have tests whose names start with the feature id

## Why did a test, snapshot or expected value change?
Say "nothing changed" or explain each changed assertion. A changed expectation needs a reason a reviewer can check.

## Rules
- [ ] No silenced warnings, no skipped tests
- [ ] No new binary files outside the allow-list
- [ ] No feature that circumvents protections or hides input injection
- [ ] My commits are signed off (`git commit -s`)
