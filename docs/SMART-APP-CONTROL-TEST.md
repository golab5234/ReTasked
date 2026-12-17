# Smart App Control test on a clean Windows 11 VM

Goal: prove that the installer and the program start on a clean Windows 11 with Smart App Control (SAC) in Evaluation mode, and see what happens in Enforcement mode. SAC can only be turned on in a clean Windows (it needs a fresh install or reset), so use a VM.

## Set up the VM (Hyper-V, Windows 11 Pro or Enterprise host)
1. Windows features > turn on "Hyper-V" (reboot). Open Hyper-V Manager > Quick Create > Windows 11 (developer edition image) or create a generation 2 VM from a Windows 11 ISO (4 GB RAM, 60 GB disk, TPM on, Secure Boot on).
2. Install Windows 11 with a local standard account. Do NOT install updates beyond what setup does yet, do not install any other software.
3. Check SAC: Windows Security > App & browser control > Smart App Control settings. On a fresh install it says "Evaluation" (or "On"). If it says "Off" it cannot be turned on without a reset: reinstall the VM.
4. Take a checkpoint "clean-sac" before testing anything.

## Test 1 - Evaluation mode
1. Copy `ReTasked-<version>-setup-x64.exe` and `SHA256SUMS` into the VM (drag and drop or a shared folder). Check the hash: `Get-FileHash .\ReTasked-<version>-setup-x64.exe`.
2. Run the installer as the standard user. Note any SmartScreen or SAC dialog (screenshot).
3. Start ReTasked from the Start Menu. Record and play a short macro (F10, F9, F12).
4. Open Event Viewer > Applications and Services Logs > Microsoft > Windows > CodeIntegrity > Operational. Save the events: 3076 = would have been blocked (audit, Evaluation), 3077 = blocked (Enforcement). Export the log (Save All Events As...).
5. Write down: installer started yes/no, program started yes/no, macro worked yes/no, the file names in every 3076/3077 event.

## Test 2 - Enforcement mode
SAC leaves Evaluation by itself after a learning period, or you can turn it on in Windows Security (not reversible without a reset: do this only in the VM, from the checkpoint). Repeat steps 1-5. An unsigned build is expected to be blocked ("Part of this app has been blocked") if the cloud does not know it; record exactly which file was named.

## Hand in
Send: a screenshot of every dialog, the exported CodeIntegrity log, and the answers to step 5 for both tests. The result goes into the project's compatibility notes. Never turn SAC off to make a test pass.
