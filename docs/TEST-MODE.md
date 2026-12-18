# Windows Test Mode runbook

For maintainers testing a **test-signed** Magic Tray kernel driver on an authorized Windows 10/11 test PC. [Test Mode](https://learn.microsoft.com/en-us/windows-hardware/drivers/install/the-testsigning-boot-configuration-option) is not a production signing waiver: a completely unsigned driver image still does not qualify.

## Decide from the running Windows session

In **native Windows PowerShell 7** (`pwsh.exe`), read the live boot options and check Secure Boot (`Confirm-SecureBootUEFI` needs elevation):

```powershell
(Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Control' -Name SystemStartOptions -ErrorAction Stop).SystemStartOptions
Confirm-SecureBootUEFI
```

`TESTSIGNING` in `SystemStartOptions` means Test Mode is active for this boot; if it is present, don't enable it again. If absent and Secure Boot is **off** (`False`), go straight to the Windows setting: **no firmware trip**. If Secure Boot is **on** (`True`), use the firmware step first. If the check fails, use `msinfo32` → **BIOS Mode** and **Secure Boot State** to resolve it; don't treat an error or unknown state as Off.

## Enable and verify

1. **Prepare before changing anything.** Save work and agree on the restart with the person using the PC. For a firmware trip, have a local display that can show UEFI and a wired keyboard; don't rely on a remote session or navigate a blank screen. Check BitLocker on the Windows system drive and have its recovery key available separately before changing boot settings. Don't put the key in the request or logs.
2. **Only if Secure Boot is on:** with consent, `shutdown.exe /r /fw` restarts into UEFI setup; it does **not** change Secure Boot. The earlier manual route on the MSI PRO B550M-VC WIFI was to restart and press **Del** during startup. In setup, press **F7** for Advanced Mode, then open **Settings → Advanced → Windows OS Configuration → Secure Boot**. Set it to **Disabled**, then save and exit (**F10**). See the [board manual](https://download-2.msi.com/archive/mnu_exe/mb/PROB550M-VCWIFI.pdf#page=46) and [MSI's AM4 blog](https://www.msi.com/blog/how-to-enable-secure-boot-and-tpm-2-0-on-msi-am4-motherboards) (B550 TOMAHAWK example). For other firmware, consult the vendor's instructions; don't change UEFI/CSM mode, TPM, or Secure Boot keys as part of this runbook. Back in Windows, verify Secure Boot is off before proceeding.
3. **Save the Windows setting.** Run `bcdedit.exe /set testsigning on` from elevated native Windows PowerShell 7 or through the approved maintainer route below. If the tray's **Fix driver signing** is the action under test instead, its one confirmation lists every change it will make: test signing, Memory integrity (HVCI) off, one-reboot BitLocker suspension for a protected Windows system drive, restart, and relaunch to finish, as applicable. There is one UAC prompt per elevated pass; after a firmware trip the tray asks once before running the remaining changes. If a required BitLocker suspension fails, stop. The manual Test Mode command is not consent to make other changes.
4. **Restart Windows normally, once, after the write succeeds.** For the manual route, use Windows **Restart**, not another `/fw` restart. If the tray is handling the confirmed restart, don't initiate a second one. A successful BCDEdit exit means only that the next-boot setting was saved. If the write failed, or the result couldn't be confirmed, don't restart. Do not put a restart in the maintainer task request.
5. **Verify the new session.** Rerun the live checks above: `SystemStartOptions` must now contain `TESTSIGNING` and Secure Boot must still be off. If BitLocker was suspended for the restart, verify protection is active again. If testing the tray fix, also verify the approved Memory integrity change and the driver's actual load; neither the BCD write nor the desktop watermark proves the driver loaded.

## Approved `MM-Dev-Cycle` route

Use this only if the maintainer PC already has the authorized task and you are approved to use it for this Test Mode operation. All operator commands, including task and file operations, run in **Windows PowerShell 7 on Windows**, not WSL PowerShell or Windows PowerShell 5. The installed task action may itself invoke Windows PowerShell 5; leave its definition alone.

- Verify the exact installed task name `MM-Dev-Cycle` and its Task Scheduler path. Confirm it is idle, no `running.lock` is present, and any prior `request.txt` is complete: its nonce must match the nonce in `result.txt` (`EXITCODE|NONCE`). Do not overwrite an outstanding request or clear a lock to make it look idle.
- Access the existing request file natively from Windows PowerShell 7 (an existing file can be writeable through .NET `File.Open` even if WSL reports otherwise). WSL mode bits or inability to create a temporary file don't establish Windows access. If native access is denied, stop; don't change permissions or recreate the task or queue.
- Use the installed request format for the approved Test Mode setting only, with a fresh nonce. Start only the verified task. Wait for it to finish and accept only a result with the new matching nonce and exit code `0`. If it fails, times out, or the nonce doesn't match, stop without restarting or overwriting the request. A matching success still requires the separately agreed Windows restart and live verification above.

When finished, turn Test Mode off with `bcdedit.exe /set testsigning off`, restart with approval, and verify `TESTSIGNING` is absent. Restore any other settings changed for the test with approval; Secure Boot can only be restored in firmware.
