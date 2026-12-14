# Magic Tray

**Free Windows 10 and 11 app for Apple Magic Mouse, Magic Keyboard and Magic Trackpad.** It shows the battery percent next to your clock, and it helps you fix one-finger scrolling on a Magic Mouse. MIT licensed. No subscription, no trial.

Magic Tray is software you install on Windows. It is not a desk tray, stand, or cradle for Apple keyboards.

Released 2 September 2026 · [Download v1.1.0](https://github.com/LesleyMurfin/magic-tray/releases/tag/v1.1.0) · [magictray.app](https://magictray.app/)

The guides live on the website:

| I want to | Page |
|---|---|
| See my battery percent | [See my battery](https://magictray.app/battery.html) |
| Work out which device I own | [Which device?](https://magictray.app/devices.html) |
| Make my mouse scroll | [Make it scroll](https://magictray.app/drivers.html) |
| Get my keyboard battery to show up | [Keyboard battery](https://magictray.app/keyboard.html) |
| Know why the 2024 mouse is hard | [The 2024 mouse](https://magictray.app/v3.html) |
| Help pay for a driver Microsoft has checked | [Support](https://magictray.app/funding.html) |

![Windows 11 system tray with Magic Tray](docs/screenshot-tray.png)

![Magic Tray 1.1.0 menu: Magic Keyboard, Magic Mouse 2024, Magic Mouse v1](docs/screenshot-menu.png)

---

## Contents

- [What Magic Tray does about drivers](#what-magic-tray-does-about-drivers)
- [Magic Tray vs Magic Utilities](#magic-tray-vs-magic-utilities)
- [Install](#install)
- [Features](#features)
- [Tray menu (1.1.0)](#tray-menu-110)
- [Mice it knows](#mice-it-knows)
- [Keyboards it knows](#keyboards-it-knows)
- [Trackpads it knows](#trackpads-it-knows)
- [Keyboard battery](#keyboard-battery)
- [Help us test](#help-us-test)
- [Scrolling](#scrolling)
- [FAQ](#faq)
- [Building from source](#building-from-source)
- [Diagnostics](#diagnostics)
- [Enable / disable / recover](docs/ENABLE-DISABLE.md)
- [Test plan](docs/TEST-PLAN.md)
- [Releases](#releases)
- [Credits](#credits)
- [License](#license)
- [llms.txt](llms.txt) (for agents)

---

## What Magic Tray does about drivers

A driver is the software Windows uses to talk to your mouse. Magic Tray never changes one on its own. You pick the item in the tray menu, and a dialog asks you first.

What happens after you confirm depends on the device:

| Your device | Menu item | What the tray then does |
|---|---|---|
| Magic Mouse 2024, USB-C, `0323` | `KMDF` | Downloads the pinned package, asks for one administrator approval and runs its installer — which stops, because no signed driver binary has been published yet. Nothing is installed |
| Magic Mouse 2024, USB-C, `0323` | `Patched Apple driver` | Runs the patched-Apple route. You get scrolling **or** battery, never both. Unconfirmed |
| Magic Mouse 2024, USB-C, `0323` | `Stock Windows` | Puts the standard Windows driver back |
| Magic Mouse v1 `030D`, v2 `0269`, Apple Wireless Mouse `0310` | `Boot Camp` | Opens the download page. You run the file yourself |
| Magic Mouse v1 `030D`, v2 `0269`, Apple Wireless Mouse `0310` | `Stock Windows` | Puts the standard Windows driver back |
| Magic Trackpad, AA batteries, `030E` | `Boot Camp` | Opens the download page. You run the file yourself |
| Magic Trackpad `0265`, Magic Trackpad `0324` | none | Refuses any driver change. Battery percent only |
| Magic Keyboard family | `Fix battery reads` | Runs the one-time battery unlock |

The patched-Apple route needs a Windows startup setting that allows drivers Microsoft has not checked, and it needs Memory integrity turned off. Magic Tray can do that whole job for you, behind **one** confirmation. **Fix driver signing** opens a single dialog listing every step, and once you accept it the app suspends BitLocker for one reboot, turns Memory integrity (HVCI) off, runs `bcdedit /set testsigning on` and restarts the PC — one UAC prompt, no further questions. The one thing it cannot touch is **Secure Boot**, which is a firmware setting with no Windows API behind it: no program can switch it off, and `bcdedit` refuses while it is on. So when Secure Boot is on, the app restarts straight into your UEFI firmware setup screen (`shutdown /r /fw`), you turn it off there, and after that reboot the app offers — once — to finish the rest. The revert is offered whenever there is anything to undo: test signing off, Memory integrity back on, and BitLocker suspended for that one reboot the same way, because the undo rewrites the boot configuration too. What the whole thing costs you is on [Make it scroll](https://magictray.app/drivers.html#cost).

How the tray works out whether that setting matters to you: it reads the signatures on the driver file your device is bound to right now, not the model code and not the way you installed it. Windows loads a file when **any one** of its signatures is trusted, and Apple's `applewirelessmouse.sys` carries a test certificate of its own **plus** two valid Microsoft Windows Hardware Compatibility Publisher countersignatures, so wherever that file is the bound one, nothing has to be switched off. The setting is only real when the bound file is signed by nothing but itself — the community-built KMDF driver, or a binary somebody patched and re-signed. The same file name can read either way, so a 2024 mouse handed back to stock Windows, or running Apple's signed file, raises nothing here either. A file the tray can read no signature from at all — stock Windows drivers are signed in a catalogue, not inside the file — is reported as unknown, and unknown never claims a driver went unchecked (`MagicMouseTray/SystemConfigChecker.cs`).

The `KMDF` item is wired up and waiting, but the [pinned package](https://github.com/LesleyMurfin/magic-mouse-v3-windows-fix/tree/321164d1a4e15945d2dca52f096db41b763bd944/v2-kmdf-driver) carries the driver's source and its INF and no signed driver binary, so picking it asks for administrator approval, the vendor installer stops at its own signature gate, and the tray reports that failure — it never switches you to the patched-Apple route instead. Until a signed build ships, a 2024 mouse gets battery percent from the tray and no scrolling fix worth recommending. Helping that along is what [Support](https://magictray.app/funding.html) is for.

---

## Magic Tray vs Magic Utilities

| | Magic Tray (free, MIT) | Magic Utilities (paid) |
|---|---|---|
| Mouse battery in the tray | Yes | Yes |
| Keyboard battery | Yes, after a one-time unlock you run | Yes |
| Trackpad battery | Yes, though no tester has confirmed it yet. No scroll or gesture driver. | Yes, plus a paid trackpad suite |
| Battery warnings | Yes, at 10, 5 and 1 percent. See [docs/ALERTS.md](docs/ALERTS.md). | Customizable percent alerts |
| Help with mouse scrolling | Yes, after you pick it and confirm | Yes, with its own drivers |
| Has Microsoft checked the driver? | Depends on the bound file, not the model. Apple's driver still passes, however you installed it, and stock Windows drivers are Microsoft's own. The community KMDF build is signed only by itself, so that is the one needing the Windows startup setting. | Yes. Works with Secure Boot on. |
| Gestures, trackpad tap, media-key remaps | **Not shipped** | Yes |
| Subscription, or a trial that turns scrolling off | Never | Required after the trial |

If you want gestures or the trackpad suite, buy [Magic Utilities](https://magicutilities.net/). If you want battery percent and mouse scrolling without a subscription, use Magic Tray.

---

## Install

1. Download `MagicMouseTray.exe` from [Releases](https://github.com/LesleyMurfin/magic-tray/releases/latest).
2. Double-click it. There's no installer, and it doesn't need admin.
3. Pair your device in Windows Bluetooth settings. The icon shows the percent.

**You need:** 64-bit Windows 10 version 1809 (build 17763) or newer, or any Windows 11.

Windows may warn you on the first run, because nobody has paid for the check that stops that warning. Click **More info**, then **Run anyway**. You can also right-click the file, open **Properties**, and click **Unblock**.

Where the percent shows up, and what to do when it doesn't: [See my battery](https://magictray.app/battery.html#read).

---

## Features

- Battery percent in the tray for Magic mice, keyboards and trackpads
- Warnings at 10, 5 and 1 percent, plus time-to-empty warnings: [docs/ALERTS.md](docs/ALERTS.md)
- A persistent 0 to 1 percent warning, so you can swap the AA batteries or plug the cable in
- Start with Windows
- Help with mouse scrolling, after you pick it and confirm
- **Fix driver signing**: one confirmation, then the app suspends BitLocker for one reboot, turns Memory integrity off, turns Test Mode on and reboots. Secure Boot is firmware, so it reboots you into UEFI setup for that one step and offers to finish afterwards — for that one trip it adds a one-time Windows startup entry (RunOnce) so it can come back and ask, and Windows deletes that entry as it runs it. The revert is offered whenever there is anything to undo, and it suspends BitLocker for its own reboot the same way
- The one-time keyboard battery unlock, after you confirm
- A menu item that opens Windows Bluetooth settings
- Optional Logitech rows, off by default
- One self-contained `MagicMouseTray.exe`

---

## Tray menu (1.1.0)

Right-click the tray icon.

| Item | What it does |
|------|-------------|
| *N* devices | Each Magic device: battery %, driver badge, enable, per-device alert |
| Bluetooth | Opens Windows Bluetooth Settings |
| Low battery threshold | 10% / 5% / 1% (default 10%) |
| Start with Windows | Auto-start on login |
| Show Logitech devices [Off] | Experimental. Off by default. |
| Battery reads | Status only. Shown when a Magic Mouse 2024 (`0323`) is connected and bound to the community-built driver. |
| Refresh Now | Immediate battery read |
| Diagnostics | Logs, test notification, capture scripts |
| Help/Documentation | Alerts doc, this repo, report a bug (pre-filled diagnostics), request a feature |
| Show your support | **★ Star on GitHub** opens this repo so you can press Star there; the row then reads ★ Thanks for the support! and stays that way. No sign-in, no token, and the app never asks GitHub whether you starred it. **Website** opens [magictray.app](https://magictray.app/). |
| Quit | Exit |

Footer: **Magic Tray 1.1.0**.

---

## Mice it knows

All of these work on Windows 10 (1809+) and Windows 11. Not sure which one you have? [Turn it over and check](https://magictray.app/devices.html#identify).

Catalog: [`KnownMice`](MagicMouseTray/MouseBatteryDevice.cs) (CI: [`EveryKnownMousePid_HasUsbVid05acRow`](MagicMouseTray.Tests/MouseBatteryDeviceTests.cs)).

| Model | Code Windows shows | For scrolling | Battery | Confirmed by a tester? |
|---|---|---|---|---|
| Magic Mouse 2024 (USB-C) | `0323` | Nothing the tray can install today. The [community-built driver](https://github.com/LesleyMurfin/magic-mouse-v3-windows-fix/tree/321164d1a4e15945d2dca52f096db41b763bd944/v2-kmdf-driver) has no signed binary in the pinned package, so the `KMDF` item takes one administrator approval and then reports the installer's own failure. The fallback is the patched Apple driver: scrolling **or** battery percent, never both, and nobody has confirmed it | Yes | Yes |
| Magic Mouse v1 (AA batteries) | `030D` | [Apple's own driver](https://github.com/tealtadpole/MagicMouse2DriversWin11x64), which you download and run | Yes | Yes |
| Magic Mouse v2 (Lightning) | `0269` | [Apple's own driver](https://github.com/tealtadpole/MagicMouse2DriversWin11x64), which you download and run | Not settled. Two testers saw the percent on stock Windows - 73% and 83% - and none while Apple's driver was bound ([#124](https://github.com/LesleyMurfin/magic-tray/issues/124), [#164](https://github.com/LesleyMurfin/magic-tray/issues/164)). Both ran a Magic Tray with a battery-detection fault of its own, fixed in the next version, so nobody knows yet whether the driver had anything to do with it | Partly. One tester, who got scrolling from Apple's driver ([#124](https://github.com/LesleyMurfin/magic-tray/issues/124)) |
| Apple Wireless Mouse (AA batteries) | `0310` | [Apple's own driver](https://github.com/tealtadpole/MagicMouse2DriversWin11x64), which you download and run | Yes | Should work, nobody has confirmed it yet |

The 2024 mouse has three choices in the menu, and they aren't equal:

| Menu item | Scrolls | Battery | Needs the Windows startup setting |
|---|---|---|---|
| `KMDF`, the community-built driver | Nothing to install yet | Nothing to install yet | Yes, when it ships |
| `Patched Apple driver` | One or the other, never both | One or the other, never both | Yes |
| `Stock Windows` | No | Usually yes | No |

The first one is wired up and waiting. The pinned package carries that driver's installer but no signed build of the driver itself, so picking it takes one administrator approval, runs the installer and reports the failure it stops with; it never quietly runs the second one for you instead. That leaves the patched Apple driver as the only route to scrolling today, and it's a poor one: scrolling or battery percent, never both, it needs the Windows startup setting and Memory integrity off, and nobody has confirmed it works. Those two prerequisites the tray sets up itself from one **Fix driver signing** confirmation; Secure Boot is firmware, so that one step happens in your PC's UEFI setup screen, which the app reboots you into. Until the community-built driver ships, `Stock Windows` plus the tray's battery percent is the setup we'd recommend. Why this mouse is the awkward one: [The 2024 mouse](https://magictray.app/v3.html).

Where each of those answers comes from, model by model and driver by driver, with the measurement behind it and every untested cell labelled as untested: [docs/DRIVER-MATRIX.md](docs/DRIVER-MATRIX.md).

Your code isn't in the table? [Tell us about it](https://github.com/LesleyMurfin/magic-tray/issues/new?template=missing-device.md).

---

## Keyboards it knows

Your Magic Keyboard keeps the standard Windows Bluetooth driver. Nothing gets swapped. The battery percent needs the [one-time unlock](https://magictray.app/keyboard.html).

Catalog: [`KnownKeyboards`](MagicMouseTray/KeyboardBatteryDevice.cs) (CI: [`EveryKeyboardPid_HasUsbVid05acRow`](MagicMouseTray.Tests/KeyboardBatteryDeviceTests.cs)).

| Model | Code Windows shows | Battery | Confirmed by a tester? |
|---|---|---|---|
| Apple Wireless Keyboard (2011, A1314) ANSI / ISO / JIS | `0239` / `023A` / `023B` (`0255` / `0256` / `0257`) | Yes, after the unlock | Yes, `0239` |
| Magic Keyboard (A1644) / ISO | `024F` / `0250` | Yes, after the unlock | Should work, nobody has confirmed it yet |
| Magic Keyboard with Touch ID (A2449) / ISO | `0267` / `026C` | Yes, after the unlock | Should work, nobody has confirmed it yet |
| Magic Keyboard (2021) / Touch ID / Numeric Keypad | `029C` / `029A` / `029F` | Yes, after the unlock | Should work, nobody has confirmed it yet |
| Magic Keyboard (2024, USB-C) / Touch ID / Numeric Keypad | `0320` / `0321` / `0322` | Yes, after the unlock | Should work, nobody has confirmed it yet |

---

## Trackpads it knows

Battery percent, the enable switch, the warning level and the time warnings. There's no scroll or gesture driver for a trackpad.

| Model | Code Windows shows | Driver the tray offers | Battery | Confirmed by a tester? |
|---|---|---|---|---|
| Magic Trackpad (AA batteries) | `030E` | `Boot Camp` opens [the download page](https://github.com/tealtadpole/MagicMouse2DriversWin11x64/tree/master/AppleWirelessTrackpad). You run the file. | Yes | Should work, nobody has confirmed it yet |
| Magic Trackpad 2 (Lightning) | `0265` | None. The tray refuses any driver change. | Yes | Should work, nobody has confirmed it yet |
| Magic Trackpad (2024, USB-C) | `0324` | None. The tray refuses any driver change. | Yes | Should work, nobody has confirmed it yet |

Reports so far: [docs/TESTED.md](docs/TESTED.md). Which trackpad is yours: [Which device?](https://magictray.app/devices.html#kbtrackpad).

---

## Keyboard battery

Your keyboard keeps the standard Windows Bluetooth driver. There's no Apple software to install, and no Windows startup setting to change. One unlock turns the percent on.

- In the tray, open your keyboard and click **Fix battery reads**. Magic Tray finds the keyboard's Bluetooth address on its own, asks your permission, then runs the unlock.
- Prefer to run it yourself? Every release attaches `Install-KeyboardBattery.cmd` and `kbd-patch-cachedservices.ps1` as separate files, and the wrapper looks for the script next to itself - download **both** into the same folder, or take the `MagicTray-<tag>-win-x64.zip`, whose `scripts\` folder already holds the pair. The wrapper needs the keyboard's address, so right-clicking it and picking **Run as administrator** only prints its usage and stops: open an **administrator** Command Prompt in that folder and run `Install-KeyboardBattery.cmd -Mac aabbccddeeff`.
- **Turn Bluetooth off and on again.** This step is required: `hidbth` re-reads the keyboard's cached record only when the radio cycles, so until then the percent stays blocked even though the unlock is in the registry.
- Running **Fix battery reads** again is safe. A keyboard that already carries the unlock is reported as already done and nothing is written, so a second run can't break anything.
- Re-pairing the keyboard erases the unlock. Run **Fix battery reads** once more. Until you do, the tray lists the keyboard and shows the battery as blocked.
- A run that starts writes a log to `%APPDATA%\MagicMouseTray\kbd-patch-<stamp>.log` (`%TEMP%\MagicMouseTray\` instead, on the rare PC where `%APPDATA%` isn't set); if that file can't be written, the reason is printed in the Command Prompt window when you run the script by hand, and a run started from the tray reports that it left no readable log at that path. If the unlock won't apply, attach the log to your bug report - it holds the reason.
- Before a record is changed, its original bytes are saved in the same directory as the log, as `backup-<mac>-<subkey>-<value>-<stamp>.bin`. The address is in the name because every keyboard's backups land in that one directory, and two keyboards can easily use the same value name. Nothing outside that directory and the keyboard's own cached record is touched.
- Changed your mind? In the tray, open your keyboard and click **Undo battery fix**: Magic Tray puts the newest saved original back, so the record is exactly what Windows wrote before the unlock. Running it yourself is `Install-KeyboardBattery.cmd -Mac aabbccddeeff -Restore` from an administrator Command Prompt. Backups saved by earlier versions have no address in the name; those are found and used too, and the log says when one was, because such a file could have been written for another keyboard on this PC. Turn Bluetooth off and on again afterwards - the percent goes back to blocked only once the radio has cycled.

Full page, including what the unlock changes: [Keyboard battery](https://magictray.app/keyboard.html#unlock).

Running the script from a clone rather than a release:

```powershell
.\scripts\kbd-patch-cachedservices.ps1 -Mac aabbccddeeff
```

`-Mac` is required and has no default, for the script and for the wrapper alike. Device Manager → Bluetooth → your keyboard → Details → **Bluetooth device address** (12 hex digits; colons are optional). Add `-DryRun` to compute the patched bytes, save them beside the backups and write nothing to the registry.

---

## Help us test

Three devices have ever been confirmed by a tester: Magic Mouse 2024 `0323`, Magic Mouse v1 `030D`, and Apple Wireless Keyboard 2011 `0239`. Everything else in the app should work, and nobody has confirmed it yet. One part-way case: two testers have reported what a Magic Mouse v2 `0269` does on each driver ([#124](https://github.com/LesleyMurfin/magic-tray/issues/124), [#164](https://github.com/LesleyMurfin/magic-tray/issues/164)), which is two reports with the same open question behind them rather than a confirmation. Both ran versions that predate the battery fix, so a `0269` report on the next version would settle it.

These eight are the ones we need:

| Device | Code Windows shows |
|---|---|
| Magic Keyboard | `024F` / `0250` |
| Magic Keyboard with Touch ID | `0267` / `026C` |
| Magic Keyboard (2021) | `029C` |
| Magic Trackpad (AA batteries) | `030E` |
| Magic Trackpad 2 (Lightning) | `0265` |
| Magic Trackpad (2024, USB-C) | `0324` |

Bluetooth Magic Keyboards are what we're shortest of. Tell us your model and its code, your Windows version, and whether a percent showed up. For a keyboard, say what you saw before the unlock and after it.

[Send a test report](https://github.com/LesleyMurfin/magic-tray/issues/new?template=test-report.md). "It didn't work" is as useful as "it worked". Reports so far: [docs/TESTED.md](docs/TESTED.md).

Magic Tray shows **nothing at all** for your device? That's a different form: [tell us here](https://github.com/LesleyMurfin/magic-tray/issues/new?template=missing-device.md).

---

## Scrolling

Windows moves the pointer on a Magic Mouse without any help. One-finger scrolling needs a driver, and which one depends on your mouse.

- **Magic Mouse v1, v2 and the Apple Wireless Mouse.** Apple wrote a Windows driver for these years ago and it still works. Apple calls it Boot Camp. The tray's `Boot Camp` item opens [tealtadpole's download page](https://github.com/tealtadpole/MagicMouse2DriversWin11x64), and you install the file from there. Nothing about Windows changes. Eight steps, with pictures of each: [the easy path](https://magictray.app/drivers.html#v1v2).
- **Magic Mouse 2024 (USB-C).** Apple's old driver doesn't cover this one, so scrolling needs a different driver. The community-built one isn't finished yet: the pinned package carries its installer but no signed driver binary, so picking `KMDF` takes one administrator approval, runs that installer and reports the failure it stops with. One other route exists, a patched version of Apple's driver, and it makes you choose: scrolling or battery percent, never both. It also needs a Windows startup setting changed and Memory integrity off — the tray does both for you after one confirmation, and reboots you into UEFI setup for Secure Boot, which no Windows program can change — and nobody has confirmed it works yet. What's happening and why: [the hard path](https://magictray.app/drivers.html#v3).

There are two ways to put that older-mouse driver in place, and both end on the same Apple file with the same Microsoft countersignature, so **neither of them needs the Windows startup setting**. One is Apple's driver package: you install the `.inf` from [tealtadpole's download page](https://github.com/tealtadpole/MagicMouse2DriversWin11x64), which is what the tray's `Boot Camp` item opens. The other is [sbagirici's script](https://github.com/sbagirici/apple-magic-mouse-scroll-fix-windows), which copies the same `applewirelessmouse.sys` into place, registers the service by hand and names it as a filter on the device itself, so it never needs your mouse to be listed in Apple's `.inf`. Magic Tray does not run that second one for you; it just reads the result like any other bound driver. Neither way goes near Apple's Boot Camp *installer*, which is the piece that refuses to run when the PC is not a Mac - the driver inside it is fine on ordinary hardware. Both routes side by side: [docs/DRIVER-MATRIX.md](docs/DRIVER-MATRIX.md#the-two-install-routes-for-the-apple-filter).

Battery percent works on these mice with no driver at all. Whether Apple's driver changes that is settled only on the v1 `030D`, which keeps its percent either way. On a v2 `0269` two testers reported a percent on stock Windows - 83% in the second case - and none at all while Apple's driver was bound ([#124](https://github.com/LesleyMurfin/magic-tray/issues/124), [#164](https://github.com/LesleyMurfin/magic-tray/issues/164)) - but both ran a Magic Tray with a fault of its own, which could make it miss the part of a mouse that carries the battery and report none, and that is fixed in the next version. So the cause is not established, and nothing has shown the percent to be impossible on Apple's driver. **If you have a v2 on Apple's driver and see no percent, install the next version and look again before you conclude anything.** Scrolling is still the reason to install that driver.

Nothing scrolling after an install? [Work through this list](https://magictray.app/drivers.html#stuck).

Getting the 2024 driver checked by Microsoft would remove the startup setting for everyone. That costs money the project doesn't have: [#89](https://github.com/LesleyMurfin/magic-tray/issues/89) and [Support](https://magictray.app/funding.html).

---

## FAQ

**Does the Magic Mouse 2024 (USB-C) work on Windows 10 and Windows 11?**  
The battery percent does, with no driver at all. Scrolling doesn't yet. It needs the community-built driver, and the pinned package carries that driver's installer but no signed build of the driver itself, so the tray's `KMDF` item takes one administrator approval, runs the installer and reports the failure it stops with. Nothing is installed. The fallback is the patched Apple driver, which gives you scrolling **or** battery percent, never both, needs a Windows startup setting the tray can set up for you after one confirmation, and has never been confirmed by a tester. [The 2024 mouse](https://magictray.app/v3.html) explains why.

**Will Magic Tray change a driver on its own?**  
No. You pick the item, a dialog asks you, and only then does anything happen. For the older mice and the AA trackpad it opens a download page and installs nothing.

**Can Magic Tray turn that Windows startup setting on for me?**  
Yes, and Memory integrity off too. **Fix driver signing** is one dialog that lists every step; accept it and the app suspends BitLocker for one reboot, turns Memory integrity off, runs `bcdedit /set testsigning on` and reboots, without asking again. Secure Boot is the exception and always will be: it lives in your PC's firmware, no Windows program can change it, so the app restarts into the UEFI setup screen for you to switch it off there and offers to finish afterwards. Undoing it is offered whenever there is anything to undo, and that undo suspends BitLocker for its own reboot too. [What that costs you](https://magictray.app/drivers.html#cost).

**Is this Magic Utilities?**  
No. Free, MIT, no subscription. No Magic Utilities files, gestures, trackpad suite or key remaps.

**Will scrolling stop when a trial expires?**  
No. There's no trial.

**Do trackpads get scrolling or tap-to-click?**  
No. Battery percent and warnings only.

**My keyboard shows no percent.**  
Run the one-time unlock: [Keyboard battery](https://magictray.app/keyboard.html#unlock).

---

## Building from source

Requires the .NET 8 SDK (Windows).

```powershell
dotnet publish -c Release
# Output: bin\Release\net8.0-windows10.0.17763.0\win-x64\publish\MagicMouseTray.exe
```

The exe filename stays `MagicMouseTray.exe`. The product name is **Magic Tray**.

`main` takes no direct pushes: everything lands through a pull request, and nine checks have to pass first — build and tests, publish and packaging, PowerShell lint, workflow lint, CodeQL, site checks, version sync, winget manifest, DCO sign-off. All nine run on every PR. What each one does, and how to run it locally, is in [.github/workflows/README.md](.github/workflows/README.md).

KMDF sources live in [magic-mouse-v3-windows-fix](https://github.com/LesleyMurfin/magic-mouse-v3-windows-fix) (`v2-kmdf-driver/`). This repo does not vendor that driver. `DriverInstaller.OfferV3KmdfInstallAsync` downloads one immutable commit of that repo (`DriverPackageCatalog.V3RepoCommit`, cut from `main`), checks the downloaded zip against the pinned `DriverPackageCatalog.V3ZipSha256` before it is written into the driver cache, extracted or run, and runs `v2-kmdf-driver/Install-KMDF.cmd` elevated after the user's OK. Bytes that do not match the pin are refused as `InstallOutcome.IntegrityFailed` with nothing extracted and nothing executed (`DriverInstaller.DownloadV3PinnedPackageAsync`). That cmd **is** in the pinned commit, so the elevated branch is the one taken: the user gets a UAC prompt, `Install-KMDF.ps1` runs and writes `C:\ProgramData\MagicMouseDriver\install.log` and `RESULT.txt`, and it then stops at the vendor's own gate — that commit carries `MagicMouseDriver-kmdf-204-scroll.inf` but no signed `.sys`/`.cat`, so the script throws `Missing ... MagicMouseDriver-kmdf-204-scroll.sys - WDK build, then Freeze-KmdfArtifact.ps1.` and exits 1, which the tray reports as `InstallOutcome.Failed`. So the pinned package cannot install a working KMDF driver today; what it gives is an admin prompt and a stated failure, not a silent no-op. It never falls back to `v1-binary-patch/installer/Install-MagicMousePatch.ps1` and never patches `applewirelessmouse.sys`. Moving to a newer snapshot means updating both the commit and the digest in `DriverPackageCatalog.cs`; `scripts/check-driver-pin.ps1` re-downloads the pinned archive on every pull request and fails if the two stop agreeing.

The v1/v2 and `030E` paths never call `pnputil` to install: `OfferV1V2ScrollFix` and `OfferTrackpadV1BootCamp` open the documented GitHub page and stop. `OfferV1V2StockRestore` unbinds `applewirelessmouse` on that PID only, leaving `HidBth`.

The only `bcdedit` the app can ever run is `bcdedit /set testsigning on` or `bcdedit /set testsigning off`, and only from a menu click you confirm in a dialog that names every step, the reboot it needs, the security downgrade it is, and what it does about BitLocker — suspend it for that one restart, so the 48-digit recovery key is not asked for. That one confirmation also covers the rest of the sequence, which then runs without asking again: `manage-bde -protectors -disable <SystemDrive> -rebootcount 1` against the drive Windows booted from — which is not `C:` on every PC — and only when that drive really is protected, `HKLM\SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity\Enabled=0`, the `bcdedit` write, and the reboot — all in one elevated pass, so there is only ever one UAC prompt. If the drive is protected and the suspend fails, the app stops there and changes nothing rather than rewriting boot settings. Nothing runs from a poll, from a menu open or silently; the one thing that may begin at launch is the single "continue the pending fix?" question, and only because your own earlier confirmation wrote the marker that reaches it. The revert (test signing off, HVCI back on) is offered whenever there is anything to undo — test signing on, or Memory integrity configured off, which includes the half-applied state where it is the only way back — and it suspends BitLocker for its own one restart exactly as the fix does, because it rewrites the BCD too; protectors are active again when Windows comes back. Secure Boot the app cannot change and never tries to: it is a firmware setting with no OS API, and `bcdedit /set testsigning on` is refused outright while it is on ("The value is protected by Secure Boot policy"). With Secure Boot on the app's only move is `shutdown /r /fw`, which restarts the PC into UEFI firmware setup so you can turn it off there; it records that a fix is pending and, after that reboot, asks once whether to continue with the remaining steps.

---

## Diagnostics

Log file: `%APPDATA%\MagicMouseTray\debug.log`

| Line | Meaning |
|---|---|
| `OK battery=83%` | Successful read |
| `MOUSE_CHANNEL_TRY` / `MOUSE_CHANNEL_OK` / `MOUSE_BATTERY_OK` | The battery read on a remembered channel: what was attempted, what the device answered, what the tray showed. **Printed once, then not again until something changes** — see below |
| `MOUSE_CHANNEL_FAIL pid=… reason=…` | A battery read that did not answer. Never suppressed: every failed poll is in the log |
| `MOUSE_CHANNEL_LEARNED` / `MOUSE_RELEARN` / `MOUSE_CANDIDATE_SWITCH` | The remembered channel was found, forgotten after three consecutive failures, or moved to another interface. Never suppressed |
| `MOUSE_READ_ABANDONED` / `MOUSE_READ_PENDING` | A read that outran the 1.5 s the tray allows one interface and was abandoned, or one that was not started because the previous read of that interface is still running. **Neither is an answer**: nothing was measured, so nothing is claimed |
| `MOUSE_WEDGE_SKIP` / `MOUSE_WALK_CUT` | An interface skipped because its last read never answered (1, 2, 4, then 8 polls, then tried again), or a 3 s read that stopped early — the line names the interfaces it did not reach |
| `OPEN_FAILED err=5` | COL01 skipped (Windows holds that handle) |
| `DRIVER_CHECK status=... scm=running\|stopped` | Per-device driver health. `scm=stopped` means the filter .sys is not loaded even if the INF name still says KMDF. |
| `DEVICE_ENABLE pid=… sidecar=ok\|failed\|no-instances` | Tray enable/disable result |
| `TOAST_SENT` | Low-battery notification |
| `CRITICAL_ALERT_SHOWN` | 1% persistent window |

**A repeated `MOUSE_CHANNEL_OK` that is missing means "unchanged", not "stopped reading".** Once a mouse's battery channel is learned, each poll takes one HID call, and the `MOUSE_CHANNEL_TRY` / `MOUSE_CHANNEL_OK` / `MOUSE_BATTERY_OK` trio it produces is held back and written only when that line set differs word-for-word from the previous one for the same PID. A mouse sitting at the same percent therefore prints those three lines once and then nothing at all: measured, 30 lines over 10 polls before, 3 after. The first read after learning, any change of percent, any failure, and any relearn or interface switch always print. The full probe walk over every interface — an unlearned device, and the re-probe after a third consecutive failure — logs every attempt as before. The reason is this file: `Logger` rotates at 1 MB keeping one older generation (`debug.log.1`), so a healthy idle mouse used to evict the history a bug report needs.

After a dead wheel, a failed enable, or a charge/unplug: tray **Diagnostics → Run diagnose-and-recover.ps1**, or elevated `.\scripts\diagnose-and-recover.ps1 -Repair` to restart a stopped-but-bound Bluetooth filter. Do not unpair the v3 for that. Workflow: [docs/ENABLE-DISABLE.md](docs/ENABLE-DISABLE.md). Hardware checklist: [docs/TEST-PLAN.md](docs/TEST-PLAN.md).

`capture-state.ps1` is still a **0323-only** pre/post-reboot compare. Multi-device capture is `diagnose-and-recover.ps1`.

---

## Releases

CI builds on a `v*` tag: test, publish win-x64, optional Authenticode (`SIGN_PFX_*`), package, verify, then create the Release. `scripts/verify-release.ps1` must pass first, and it fails the build on a malformed archive rather than shipping one.

**Cutting one: [`docs/RELEASING.md`](docs/RELEASING.md).** It is the whole procedure — preconditions, what each of the five version strings means, which files to promote and in what order, how to tag, how to verify the release that actually got published, and what v1.1.0 got wrong.

**The primary asset is `MagicTray-<tag>-win-x64.zip`.** Download that, not the bare exe. Its layout exists to satisfy two script resolvers that disagree on order. `DriverInstaller.FindKeyboardPatchScript` tries `<exe folder>/scripts/<name>` first, then `<exe folder>/<name>`, then `scripts/<name>` in the exe folder and up to five folders above it. `DiagnosticScripts.Find` tries `<exe folder>/<name>` first and `<exe folder>/scripts/<name>` second, then walks the same six folders in that same root-before-`scripts` order. The ZIP puts every shipped script under `scripts/`, which both resolvers find — but because the diagnostic resolver looks beside the exe first, a same-named file dropped loose next to `MagicMouseTray.exe` wins over the shipped one:

```
MagicMouseTray.exe
scripts/kbd-patch-cachedservices.ps1
scripts/Install-KeyboardBattery.cmd
scripts/capture-state.ps1
scripts/diagnose-driver.ps1
scripts/diagnose-and-recover.ps1
scripts/mm-bt-stack-snapshot.ps1
scripts/mm-hid-report.ps1
README.txt
SHA256SUMS
```

Take the exe out of that folder on its own and the keyboard battery unlock and the whole Diagnostics menu stop resolving. The loose files are still attached for existing links, plus a `.sha256` sidecar for the archive.

`winget install MagicTray` installs the same archive as a portable package. Manifests and the submission flow are in [`packaging/winget/`](packaging/winget/README.md).

The shipped release is **v1.1.0**, and that is the version the app footer and the website state. `MagicMouseTray/MagicMouseTray.csproj` currently carries `1.1.2` / `1.1.2.0`, which is unreleased. Note `verify-release.ps1` gates the tag against that `<Version>`, so the next tag must be `v1.1.2` or the csproj must be changed to match whatever you tag.

### Why the app is unsigned, and what fixes it

Signing secrets are empty, so v1.1.0 shipped without the Microsoft check and Windows shows a SmartScreen warning on first run. The plain-language version of this is on [the funding page](https://magictray.app/funding.html); the mechanics are here because they are developer work, not user work.

| Level | What it takes | What it removes |
|---|---|---|
| Unsigned (today) | nothing | nothing. SmartScreen warns on the app; the 2024-mouse driver needs test signing on and HVCI off — the tray performs both after one confirmation — and Secure Boot off where it is on, which is firmware, so the tray can only reboot you into UEFI setup to do it there |
| Authenticode OV or EV | a code-signing certificate from a public CA in a verified name, renewed yearly | names the publisher in the warning, and nothing more on its own. Neither OV nor EV clears SmartScreen: a newly signed binary starts at neutral reputation and the warning persists until file or publisher reputation accumulates, and renewing the certificate changes its thumbprint, which can reset that reputation ([SmartScreen reputation](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/smartscreen-reputation)) |
| Driver attestation signing | an EV certificate plus a Microsoft Partner Center account. No Hardware Lab Kit run | removes the need for the fix altogether: the driver loads with no test signing, no HVCI change and no Secure Boot trip, so there is nothing to confirm and nothing to revert. Windows 10/11 desktop only — Windows Server blocks attestation-signed device and filter drivers. It does not confer "Certified" and is not eligible for retail Windows Update ([driver signing offerings](https://learn.microsoft.com/en-us/windows-hardware/drivers/dashboard/driver-signing-offerings)) |
| WHCP certification (historically "WHQL") | an EV certificate, Partner Center, and a passing Hardware Lab Kit test run. A separate offering, not a step above attestation | retail Windows Update distribution, which attestation cannot give ([driver signing offerings](https://learn.microsoft.com/en-us/windows-hardware/drivers/dashboard/driver-signing-offerings)) |

The pipeline is already wired: `scripts/sign-app.ps1` runs on `v*` tags when `SIGN_PFX_BASE64` and `SIGN_PFX_PASSWORD` exist. A self-signed PFX is not enough; it must be a real CA-issued certificate in a verified name, or Windows treats it as untrusted.

---

## Credits

The LowerFilter sandwich (app → Windows HID → **filter** → Bluetooth → mouse) is from [sbagirici/apple-magic-mouse-scroll-fix-windows](https://github.com/sbagirici/apple-magic-mouse-scroll-fix-windows). That diagram is why the v1/v2 scroll path is understandable. **Please star their repo.** We redraw it on [the 2024 mouse page](https://magictray.app/magic-mouse-2024.html#sbagirici). Their installer is for v1/v2 with Apple's signed `applewirelessmouse.sys`. The Magic Mouse 2024 (`0323`) needs a different driver, and the KMDF one in [magic-mouse-v3-windows-fix](https://github.com/LesleyMurfin/magic-mouse-v3-windows-fix) is [still being built](https://github.com/LesleyMurfin/magic-mouse-v3-windows-fix/tree/main/v2-kmdf-driver) — nothing to install there yet.

v1/v2 Boot Camp INF packaging: [tealtadpole/MagicMouse2DriversWin11x64](https://github.com/tealtadpole/MagicMouse2DriversWin11x64).

HID research behind the 2024 mouse: [HID research](https://github.com/LesleyMurfin/magic-mouse-v3-windows-fix/blob/main/v1-binary-patch/docs/hid-research.md), [bug analysis](https://github.com/LesleyMurfin/magic-mouse-v3-windows-fix/blob/main/v1-binary-patch/docs/bug-analysis.md), [Mode A/B diagram](https://github.com/LesleyMurfin/magic-mouse-v3-windows-fix/blob/main/v1-binary-patch/docs/diagrams/diagram-mode-ab.md).

Image credits and licences for the photographs on the website: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

If Magic Tray saved you a subscription, star [Magic Tray](https://github.com/LesleyMurfin/magic-tray) and the [2024 mouse driver](https://github.com/LesleyMurfin/magic-mouse-v3-windows-fix). Other ways to help: [Support](https://magictray.app/funding.html#help).

---

## License

[MIT](LICENSE) · Copyright (c) 2026 Lesley Murfin.
