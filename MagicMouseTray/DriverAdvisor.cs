// SPDX-License-Identifier: MIT
namespace MagicMouseTray;

// What each driver choice is EXPECTED to deliver for one device, plus which
// choice this app recommends and one line of advice for the state the device is
// in right now.
//
// This file is a pure decision layer. It reads no registry, starts no process,
// opens no HID handle and writes no log, so every cell below is testable off
// device. The live facts (is the filter bound, is it running, is it in the
// stack, did multitouch advance) belong to DriverHealthChecker and
// DeviceCapability: those describe the PRESENT. This file describes what a
// choice WOULD give you, which is the only way the menu can recommend anything.
//
// Honesty rules this file obeys, same as the rest of the app:
//   - CapabilityExpectation.Unknown means "cannot be predicted", never "broken".
//   - A driver that does not apply to a device gets NotApplicable, never Dead.
//     A keyboard has no wheel; saying its scroll is dead would be a lie.
//   - An unreadable or unrecognised DriverStatus never claims the device is on
//     the recommended driver, and never predicts what works from it.
// All text is plain ASCII (hyphens only, no em dashes, no smart quotes): this
// repo has been bitten by mojibake in tray strings.
//
// Every non-obvious cell cites the documentation line it came from. Quoted
// source lines are from README.md and docs/v3.html at the time of writing.
// Where the driver repo (magic-mouse-v3-windows-fix) has since moved past this
// repo's README, the driver repo wins and the cell cites it: its PR #19
// (docs/two-drivers) is the current capability matrix, and its issue #22 is
// the open question behind the v1/v2 battery cell below. A cell may never be
// upgraded from Unknown by a sentence in this repo's README that was written
// before the hardware was measured.
internal enum CapabilityExpectation
{
    Works,         // this choice is expected to deliver the capability
    Dead,          // this choice is expected NOT to deliver it
    EitherOrOnly,  // deliverable, but not at the same time as its rival
    NotApplicable, // the device has no such capability to deliver
    Unknown,       // no documented expectation either way
}

// One driver the user can be on, with the expectation for each capability.
// Label matches the shipped radio copy in TrayMenu so the advice line and the
// radios cannot drift apart.
internal sealed record DriverOption(
    string Id,
    string Label,
    CapabilityExpectation Pointer,
    CapabilityExpectation Scroll,
    CapabilityExpectation Battery,
    bool Recommended,
    string Why);

internal static class DriverAdvisor
{
    internal const string IdKmdf = "kmdf";
    internal const string IdPatchedApple = "patched-apple";
    internal const string IdStockWindows = "stock-windows";
    internal const string IdBootCamp = "boot-camp";

    // --- Magic Mouse v3 / 2024 / PID 0323: three choices -------------------
    //
    // README.md:99-103 "The three driver choices for this mouse":
    //   "KMDF - the recommended one. Scroll and battery together. Self-signed,
    //    so it needs Test Mode."
    //   "Patched Apple - an old experiment, kept only for the record. Scroll or
    //    battery, never both at the same time."
    //   "Stock Windows - Windows' own Bluetooth mouse driver. Pointer only: no
    //    scroll. Battery percent usually still reads. No Test Mode."
    //
    // README.md:165-167, the "what to pick" table (Wheel / Battery columns):
    //   KMDF           -> "Yes" / "Yes"
    //   Patched Apple  -> "Yes, but only in its scroll mode" /
    //                     "Yes, but only in its battery mode"
    //   Stock Windows  -> "No" / "Often yes"
    static readonly DriverOption[] V3Options =
    [
        new(IdKmdf,
            TrayMenu.V3RadioKmdf,
            // README.md:156 recommended driver row for 0x0323: Scroll "Yes,
            // with Test Mode", Battery "Yes". README.md:263 "Magic Tray's
            // recommended path is KMDF from that repo: scroll and battery
            // (Input 0x90 on COL02)."
            Pointer: CapabilityExpectation.Works,
            Scroll: CapabilityExpectation.Works,
            Battery: CapabilityExpectation.Works,
            Recommended: true,
            Why: "The only choice that gives scroll and battery together. "
               + "It is self-signed, so it needs Test Mode on and Memory integrity off."),
        new(IdPatchedApple,
            TrayMenu.V3RadioPatchedApple,
            // Capabilities: README.md:166 "Wheel and battery are mutually
            // exclusive - one or the other, never both." README.md:217 "on it
            // scroll and battery are mutually exclusive - you get one or the
            // other, never both." docs/v3.html:239 "A patched Apple driver can
            // hold scrolling but lose the battery percent." That pair of cells
            // is what EitherOrOnly exists for: neither is Dead, and neither is
            // Works.
            //
            // Test Mode is deliberately NOT asserted on this option, in either
            // direction. The driver repo's PR #19 (docs/two-drivers) capability
            // matrix gives this route "Test Mode | not needed": the recommended
            // v1-binary-patch route now installs Apple's unmodified,
            // Microsoft-countersigned binary, bound by service name plus
            // LowerFilters because Apple's INF carries no 0323 entry, so it
            // "patches nothing" - no Test Mode, no cert import, and Secure Boot
            // and memory integrity may stay ON. Only the legacy byte-patched,
            // re-signed variant (thumbprint 16940C0F, CN=MagicMouseFix) needs
            // test signing. Both binaries bind under the SAME
            // applewirelessmouse service name, so a Test Mode requirement is a
            // property of the FILE on disk, never of this option - which is
            // also why the README.md:172 "Required" cell and README.md:229
            // "self-signed too" line are stale here and must not be copied back
            // in. This layer is pure and cannot look at the file; the reading
            // that settles it already exists as
            // SystemConfigChecker.ConfigReadings.BoundDriverSelfSigned, taken
            // from the bound .sys Authenticode signers, so the Why sends the
            // user to that check instead of guessing on their behalf.
            Pointer: CapabilityExpectation.Works,
            Scroll: CapabilityExpectation.EitherOrOnly,
            Battery: CapabilityExpectation.EitherOrOnly,
            Recommended: false,
            Why: "Apple's own filter driver, bound by service name and LowerFilters because "
               + "Apple's INF has no entry for this mouse. Scroll and battery are mutually "
               + "exclusive here: one or the other, never both. Test Mode is not a property "
               + "of this choice: it depends on which binary is bound under that service "
               + "name, and this app reads that off the driver file's signatures."),
        new(IdStockWindows,
            TrayMenu.V3RadioStockWindows,
            // README.md:103 / :167 "Pointer only: no scroll." -> Scroll Dead is
            // a documented expectation, not an absence of evidence.
            // Battery: README.md:89 "Battery percent appears as soon as the
            // mouse is paired - no driver, no reboot, no admin", and
            // docs/v3.html:239 "The stock setup can keep the battery percent
            // but lose scrolling." The table hedge "Often yes" (README.md:167)
            // and "Battery percent usually still reads" (README.md:215) are
            // carried in Why rather than downgrading the cell.
            Pointer: CapabilityExpectation.Works,
            Scroll: CapabilityExpectation.Dead,
            Battery: CapabilityExpectation.Works,
            Recommended: false,
            Why: "Windows' own Bluetooth mouse driver: the pointer works and the battery "
               + "percent usually reads, but the wheel does nothing. No Test Mode needed."),
    ];

    // --- Magic Mouse v1 and v2 / Apple Wireless Mouse: two choices each -----
    //
    // README.md:157-159 recommended driver for 0x030D, 0x0269 and 0x0310 is
    // the Apple driver - the shipped radio label for it is still "Boot Camp"
    // (TrayMenu.V1V2RadioBootCamp) - with Scroll "Yes".
    // README.md:205 "Catalog-signed. Test Mode is not required."
    // README.md:211 "Two routes put the same Apple-signed
    // applewirelessmouse.sys on these mice ... neither needs Test Mode", and
    // the reference PC's live 030D confirms it: its .sys carries a WDKTestCert
    // self-signed signature PLUS two valid Microsoft Windows Hardware
    // Compatibility Publisher signatures, and it loads with Test Mode off.
    //
    // WHY THESE Why STRINGS DENY THE BOOT CAMP INSTALLER
    // --------------------------------------------------
    // "Boot Camp" names two different things, and only one of them works on a
    // PC that is not a Mac:
    //   - the Boot Camp DRIVER: Apple's applewirelessmouse.sys, shipped inside
    //     Apple's Windows support package. This is what makes the wheel
    //     scroll, and the reference PC proves it on ordinary PC hardware.
    //   - Apple's Boot Camp INSTALLER, which refuses to run when the machine
    //     is not a Mac. Nobody needs it for scroll, so no user-facing string
    //     here may read as "run the Boot Camp installer".
    // The driver repo sbagirici/apple-magic-mouse-scroll-fix-windows states
    // the whole problem in three steps, and the third is exactly that trap:
    //   1. "Driver doesn't exist on Windows" -> extract it from Apple's Boot
    //      Camp package.
    //   2. "Apple's INF doesn't list Magic Mouse 2's Bluetooth PID (0323)" ->
    //      register the driver as a LowerFilter manually.
    //   3. "Boot Camp installer checks for Mac hardware" -> "Skip the
    //      installer entirely - install only the driver".
    // Same repo, on signing and on system state: "It is digitally signed by
    // Apple and countersigned by Microsoft (WHQL)", "Secure Boot | Compatible
    // (driver is Microsoft-signed)" and "Does not modify system boot
    // configuration". That is the basis for the Why's promise that Test Mode
    // is not required and no security setting has to change.
    //
    // SAME BINARY, TWO ROUTES, ONE END STATE
    // --------------------------------------
    // The driver file is byte-identical across both routes, so neither route
    // ships a modified driver and neither is second-class:
    //   the repo's bundled driver/applewirelessmouse.sys is SHA256
    //   08F33D7E3ECE2C73..., 78,424 bytes - the same hash and the same byte
    //   count as the file installed on the reference PC, and the same hash the
    //   repo's PR #19 classifies as "Apple unmodified -> AppleSigned accepted".
    // The two routes:
    //   - INF package route. Declarative; the reference PC's
    //     C:\Windows\INF\oem8.inf does it:
    //       [Apple.NTamd64]
    //       ...=AppleWirelessMouse, BTHENUM\{00001124-...}_VID&000205ac_PID&030d
    //       ...=AppleWirelessMouse, BTHENUM\{00001124-...}_VID&0001004c_PID&0323
    //       [AppleWirelessMouse.NT.HW.AddReg]
    //       HKR,,"LowerFilters",0x00010000,"applewirelessmouse"
    //     (the 0323 line there is a LOCAL addition: Apple's shipped INF lists
    //     only 030D, 0310 and 0269.)
    //   - manual service route (install.ps1 in the driver repo). No INF at
    //     all: it matches the device by BTHENUM\{00001124-...} plus VID
    //     004C|05AC, runs sc.exe create applewirelessmouse, writes
    //     LowerFilters as a MultiString on
    //     HKLM\SYSTEM\CurrentControlSet\Enum\<instanceId>, then
    //     Disable-PnpDevice / Enable-PnpDevice.
    // HKR inside a .NT.HW section writes the device's HARDWARE key - the
    // instance key - which is the very location install.ps1 sets by hand. Both
    // routes therefore converge on the same registry value naming the same
    // Apple binary as a lower filter on the same device, so the resulting
    // capabilities are identical and the Why must not rank one above the
    // other.
    //
    // WHAT THIS APP DOES, WHICH IS LESS THAN EITHER ROUTE
    // ---------------------------------------------------
    // For v1/v2 this app only opens the documented download page
    // (DriverInstaller.OfferV1V2ScrollFix -> V1V2BootCampPageUrl ->
    // DriverPackageCatalog.TealtadpolePageUrl). It runs no installer, no
    // script, no pnputil, and binds nothing. The Why says that plainly so the
    // copy cannot be read as a one-click fix.
    //
    // BATTERY: keyed on the PID, because the PID is the only thing the
    // evidence is keyed on. The 030D is MEASURED on this project's own
    // hardware; the 0269 has two field reports plus a public report-descriptor
    // dump and no reading of its own (#124, #164); the 0310 has never been
    // seen at all - three different grades of knowledge, so three tables,
    // split by PID rather than by DeviceKind (#137 - see HasMeasuredBattery
    // and
    // HasFieldReportedBattery below).
    // Driver repo issue #22 asked whether the battery percent can be read on
    // these pre-0323 models at all, because the percent this app reads on the
    // v3 is HID input report 0x90 on the COL02 vendor collection and these
    // models pre-date that collection. Measured on the reference PC's paired
    // 030D, tray running with enabled_030d=true (2026-09-15 20:39:26):
    //
    //   MOUSE_BATTERY_OK device=Magic Mouse v1 pct=97% (unified Feature 0x47)
    //   REPAIR_SNAPSHOT pid=030d bt=2 usb=0 bound=applewirelessmouse
    //                   svc=true pkg=true ... batt=97
    //
    // (the capture predates the tri-state log format and read svc=running on
    // the day; svc=true pkg=true is the same reading in today's vocabulary)
    //
    // So issue #22 is answered for v1, but not the way it was framed. The v1
    // has NO COL02 and no Input 0x90: one collection-less HID node,
    // HID\{00001124-0000-1000-8000-00805F9B34FB}_VID&000205AC_PID&030D\A&137E1BF2&9&0000,
    // with no &Col01 / &Col02 sibling under Enum\HID where the v3 has parent
    // plus &Col01 plus &Col02. Its descriptor declares the battery on that one
    // unified mouse collection instead - read-only HidP_GetValueCaps gives one
    // feature value cap, report id 0x47, usage page 0x0006 usage 0x0020,
    // 8 bits, logical 0..100, FeatureReportByteLength 2, and no 0xFF00 /
    // 0x0014 top level anywhere - which is exactly the declared Feature 0x47
    // attempt MouseBatteryDevice.AttemptOrder puts first on such a node. That
    // is the path the 97% came back on.
    //
    // The one limit on that measurement is the MODEL, and the model is the PID.
    // The percent is read by this app itself, off HID through
    // MouseBatteryDevice.ReadV1V2Feature's Feature 0x47 attempt, so it does not
    // depend on which scroll filter is bound - the 030D's channel is a FEATURE
    // report the device answers, not the v3's COL02 input collection that the
    // Apple filter's presence appears and disappears with. Both rows of the
    // measured table below therefore carry Works, and only a 030D reaches it.
    //
    // WHY THE SPLIT IS BY PID AND NOT BY DeviceKind (#137)
    // ----------------------------------------------------
    // 0310 is the Apple Wireless Mouse: a different, older device that has
    // never been paired to this PC, and MouseBatteryDevice.KnownMice
    // deliberately files it under DeviceKind.MagicMouseV1. That mapping is
    // kept, because Kind drives battery CHEMISTRY elsewhere in the app -
    // BatteryAlertPolicy.cs:31-33 reads MagicMouseV1 as "AA cells, tell the
    // user to replace them", which is right for an Apple Wireless Mouse and
    // would become a lie if the kind were remapped to MagicMouseV2, whose
    // owners are told to plug in a Lightning cable
    // (BatteryAlertPolicy.cs:166). So the kind stays where the chemistry is
    // right, and the battery CLAIM - the only cell the 030D measurement backs
    // - is keyed on the PID here instead.
    //
    // 0310 therefore gets the unconfirmed table below, and so does any PID in
    // this family this app does not recognise: no hardware, no report, no
    // descriptor, and one model's Feature 0x47 result may never be copied onto
    // another, so driver repo issue #22 stays open there. That Unknown is
    // untested hardware, never a missing capability - per the honesty rules at
    // the top of this file Unknown means "cannot be predicted" and never
    // "broken", so no option in the unconfirmed table claims a dead battery.
    // The 0269 gets a table of its own for the opposite reason: not an absence
    // of evidence but evidence that points two ways at once, which needs its
    // own cells and its own sentences.
    // README.md:56 "Mouse battery in the tray | Yes (Bluetooth + USB HID when
    // Windows exposes it)" is a statement about this app, hedged on Windows
    // exposing the report, and still cannot promote an unmeasured cell on its
    // own.
    //
    // The scroll story, the Test Mode answer and the two install routes are
    // identical for every PID in this family: only the battery cell and its one
    // sentence differ between the three tables.
    static readonly DriverOption[] MeasuredV1Options =
    [
        new(IdBootCamp,
            TrayMenu.V1V2RadioBootCamp,
            Pointer: CapabilityExpectation.Works,
            Scroll: CapabilityExpectation.Works,
            // Works: measured on this exact route, on a 030D - see the
            // MOUSE_BATTERY_OK line quoted above. Driver repo issue #22 is
            // answered for that model and for no other.
            Battery: CapabilityExpectation.Works,
            Recommended: true,
            // Wording: see the "WHY THESE Why STRINGS DENY THE BOOT CAMP
            // INSTALLER" and "SAME BINARY, TWO ROUTES" notes above. The
            // registry mechanics stay in the comments - a user reading a tray
            // menu gets "the same Apple driver file doing the same job", not a
            // filter-stack lecture.
            Why: "Apple's own mouse driver - the one Apple ships for Windows - and the only "
               + "choice here that makes the wheel scroll. Apple signed it and Microsoft "
               + "countersigned it, so Test Mode is not required and no security setting has "
               + "to change. You do not run Apple's Boot Camp installer to get it: that "
               + "installer refuses to run on a PC that is not a Mac. You install just the "
               + "driver, either from the INF package or with a script that registers the "
               + "driver directly - both end with the same Apple driver file doing the same "
               + "job, so the result is the same either way. This app only opens the download "
               + "page for the INF package; it installs nothing itself. The battery percent "
               + "reads too, measured on a paired Magic Mouse v1 (030D) through its unified "
               + "Feature 0x47 report."),
        new(IdStockWindows,
            TrayMenu.V1V2RadioStockWindows,
            // README.md:201 "Scroll needs an Apple mouse filter driver
            // installed and bound on Windows 10 or Windows 11." Stock Windows
            // is exactly the state where that filter is absent, so the wheel is
            // dead by documentation, not by guess.
            Pointer: CapabilityExpectation.Works,
            Scroll: CapabilityExpectation.Dead,
            // Works on BOTH rows of this table, and the reason is a
            // measurement of THIS model: the percent is read off HID by this
            // app itself (Feature 0x47 on the 030D's one unified collection),
            // a feature report the device answers whether or not the Apple
            // scroll filter is bound. That sentence is scoped to the 030D and
            // does NOT generalise across the family: the 0269's own descriptor
            // dump (quoted below) has no Generic Device Controls
            // battery-strength Feature at all, so it cannot answer on this
            // channel, and issues #124 and #164 report two whose percent
            // appeared only on Stock Windows. "The read does not depend on
            // the filter" is true of the mouse that was measured and of no
            // other.
            Battery: CapabilityExpectation.Works,
            Recommended: false,
            Why: "Windows' own driver. The pointer works and the battery percent still reads "
               + "- this app reads it off the mouse itself, through the same unified Feature "
               + "0x47 report - but the wheel does nothing."),
    ];

    // --- Magic Mouse v2 / PID 0269: two field reports, no reading ----------
    //
    // NOTHING BELOW IS A READING TAKEN BY THIS PROJECT. No 0269 has ever been
    // paired to the PC this app is developed against, under either driver.
    // The outside evidence is two independent field reports plus one public
    // report descriptor, and it still does not settle the cause.
    //
    // 1. FIELD REPORTS. Two testers, two PCs, the same shape both times, and
    //    both taken on builds that predate the fix in this version.
    //    Issue #124, @centralcaetite, 2026-09-07:
    //      "Scroll works through bootcamp, however magicmousetray cannot find
    //       battery, if I change to Stock Windows magicmousetray finds battery
    //       but scroll is not working at all."
    //    Issue #164, @AlecMakarov, 2026-10-12 - Magic Tray 1.1.0 on Windows 11
    //    Pro 26H2 (26300.9550), model A1657, with a tray screenshot of each
    //    route: the row reads "Battery unavailable" beside the Boot Camp
    //    badge, and "83%" beside "Not bound", where scrolling does nothing.
    //    Two things #124 did not carry and #164 does: the Magic Tray version
    //    and the Windows version. Both reports do carry a percentage: #124
    //    reported 73% on stock Windows (comment 6266748000, 2026-10-19) and
    //    #164 reports 83%, and neither is a reading taken by this project.
    //    What #164 does NOT state in so many words is the
    //    wheel on Boot Camp; that is implied by its contrast ("However, if the
    //    stock Windows driver is selected ... scrolling does not work") and
    //    stated outright only by #124, so the Scroll cell below still rests on
    //    #124 alone.
    //
    // 2. PUBLIC REPORT DESCRIPTOR of a Magic Mouse 2, re-parsed byte by byte
    //    from the dump at
    //    https://github.com/svartalf/hid-magicmouse2/blob/master/dumps/debugfs-rdesc.log
    //    Two top-level collections:
    //      - 05 01 09 02 (Generic Desktop / Mouse): Input report 0x12, plus a
    //        vendor Feature report 0x55 on usage page 0xFF02.
    //      - 06 00 ff 09 14 a1 01 85 90 (usage page 0xFF00, usage 0x0014):
    //        Input report 0x90 - three single-bit battery/charging flags, then
    //        an 8-bit value (logical max 255) at bit offset 8, which is buf[2]
    //        after the report-id byte.
    //    There is NO Generic Device Controls (0x0006) battery-strength
    //    (0x0020) Feature anywhere in that descriptor. So the 030D's unified
    //    Feature 0x47 channel DOES NOT EXIST on this model: the Feature 0x47
    //    attempt can never ANSWER on a 0269. MouseBatteryDevice.AttemptOrder
    //    builds both attempts every time, so it is still made - the expected
    //    outcome is a logged MOUSE_CHANNEL_FAIL - and only the Input 0x90
    //    attempt can produce a percent, and only when the node this app opened
    //    IS the FF00/0014 collection - which Windows exposes as the &Col02
    //    interface.
    //
    // 3. LIVE SHAPE COMPARISON, measured on this project's own PC 2026-09-21,
    //    over Bluetooth, with the mm-hid survey:
    //      - 030D: ONE HID interface, no &col0x suffix, top-level usage
    //        0x0001/0x0002, battery Feature cap 0x0006/0x0020 rid 0x47 on that
    //        same interface. Read 91%.
    //      - 0323: TWO interfaces - &col01 (0x0001/0x0002, no battery cap) and
    //        &col02 (0xFF00/0x0014, Input 0x90). The percent exists only on
    //        col02. Read 73%.
    //    The dumped 0269 descriptor has the 0323's two-collection shape, not
    //    the 030D's single-collection shape. That is why the 030D's
    //    filter-independence cannot be carried over: the 030D keeps its
    //    percent on the mouse interface itself, where no collection can go
    //    missing, while a 0269 keeps it on a separate vendor collection - the
    //    kind of thing the 0323 has been measured losing when the Apple filter
    //    binds. Shape evidence, not a reading of a v2: it says the v2 is built
    //    like the model whose driver choice decides the percent, and it still
    //    does not say what a v2 does.
    //
    // WHY THE BOOT CAMP BATTERY CELL IS Unknown AND NOT Dead
    // -------------------------------------------------------
    // The missing percent has TWO candidate causes, and nothing in the
    // evidence distinguishes them:
    //   a. Apple's filter hiding or merging that vendor collection. This is a
    //      real mechanism on the 0323, where it IS measured - but it has never
    //      been observed on a 0269, and a mechanism measured on one model is
    //      not evidence about another, exactly as with Feature 0x47.
    //   b. THIS APP'S OWN DEFECT. Before the discovery fix on this branch,
    //      DeviceRegistry kept exactly one interface per PID, so a 0269 whose
    //      &Col01 enumerated first collapsed to &Col01 and the tray never
    //      opened the battery collection at all - returning -1 with no log
    //      line, which is precisely "cannot find battery". That is reproduced
    //      on the pre-fix build, and it is fixed in this version.
    // A SECOND REPORT DOES NOT PICK BETWEEN THEM. #164 agrees with #124 line
    // for line, and that is exactly what cause b predicts: 1.1.0 is the
    // shipped release, 1.1.0 carries the collapse, so both testers ran the
    // defect. Two machines reproducing this app's own bug is still this app's
    // own bug. What would separate a from b is one report from a build that
    // has the fix, and no such report exists yet.
    // Publishing Dead here would bake this app's own bug into a capability
    // claim about Apple's driver, and it would survive the bug. Unknown is the
    // honest cell, and it is Unknown in its exact defined sense: per the
    // honesty rules at the top of this file it means "cannot be predicted" and
    // never "broken". The percent has not been seen on Apple's driver, and it
    // has not been shown to be impossible there either.
    //
    // The Stock Windows row is a different claim with different backing: both
    // testers SAW a percent there - 73% in #124, 83% in #164 - and the
    // descriptor shows a channel that can deliver it (the Input 0x90 attempt
    // on the vendor collection). Two independent observations plus a mechanism
    // are enough for Works; it is still not a reading of this project's own,
    // and the copy says who saw it.
    //
    // Never copied here, in any form: the 030D's Feature 0x47 measurement - a
    // different model's descriptor, and this dump shows that channel is absent
    // on a 0269 - and the 0323's scroll-or-battery mode story, a different
    // device. The tray strings below stay non-technical: no report ids, no
    // collections, no branch names. The mechanics live in this comment.
    //
    // Boot Camp stays recommended. The wheel is the reason that driver exists
    // and #124 confirmed the wheel works on it; the battery sentence names the
    // rival route and names this app's own past fault, so the user weighs the
    // trade instead of being steered.
    static readonly DriverOption[] FieldReportedV2Options =
    [
        new(IdBootCamp,
            TrayMenu.V1V2RadioBootCamp,
            Pointer: CapabilityExpectation.Works,
            // Works: the half of #124 that is good news, and the half the whole
            // driver exists for. #124 only - #164 implies the wheel by
            // contrast and never states it.
            Scroll: CapabilityExpectation.Works,
            // Unknown, NOT Dead - see the two candidate causes above. One of
            // them is this app's own pre-fix discovery defect, so a Dead cell
            // would publish our bug as Apple's behaviour and would outlive the
            // fix. Unknown here is the defined "cannot be predicted", not
            // "broken" and not "untested hardware".
            Battery: CapabilityExpectation.Unknown,
            // Still recommended: scroll is why this driver exists, and the
            // battery sentence names the other route in the same breath.
            Recommended: true,
            // Preamble verbatim from the tables above - same driver, same two
            // install routes, same denial of Apple's installer, same admission
            // that this app only opens a download page. Only the battery
            // sentence differs, and it reports what was seen and what this app
            // got wrong, without claiming to know which mattered.
            Why: "Apple's own mouse driver - the one Apple ships for Windows - and the only "
               + "choice here that makes the wheel scroll. Apple signed it and Microsoft "
               + "countersigned it, so Test Mode is not required and no security setting has "
               + "to change. You do not run Apple's Boot Camp installer to get it: that "
               + "installer refuses to run on a PC that is not a Mac. You install just the "
               + "driver, either from the INF package or with a script that registers the "
               + "driver directly - both end with the same Apple driver file doing the same "
               + "job, so the result is the same either way. This app only opens the download "
               + "page for the INF package; it installs nothing itself. Two testers with a "
               + "Magic Mouse v2 have reported that the wheel scrolls on this driver but no "
               + "battery percent appears (issues #124 and #164); both read a percent on "
               + "Stock Windows instead, where the wheel is dead - 73% for one of them and "
               + "83% for the other. Both were running a version of this app that had a "
               + "fault of its own that could hide the percent by reading the wrong part of "
               + "the mouse, and that fault is fixed in this version, so which of the two "
               + "was to blame is still not known: the percent has not been seen on "
               + "Apple's driver, and it has not been shown to be impossible there either. "
               // The cost of changing your mind, from the tester who filed #124: the
               // trade above is laid out side by side, so the one direction of it known
               // to cost something has to say so. His words tie the re-pairing to
               // getting scroll back, not to a driver switch, so this says scroll - the
               // two are the same move in this menu, but that equivalence is ours. A
               // single report, not a reproduction here - and worded without the phrase
               // "one tester", which the v2 cells reserve for the two-report battery
               // grade pinned in DriverAdvisorTests.
               + "The tester in issue #124 also reports that getting scroll back "
               + "after Stock Windows meant pairing the mouse again, and that the new "
               + "pairing stopped this app working for them - a single report, so treat "
               + "this as a choice to make once rather than one to flip back and forth."),
        new(IdStockWindows,
            TrayMenu.V1V2RadioStockWindows,
            // README.md:201, as for every mouse in this family: no Apple
            // filter, no wheel - and #124 and #164 both say the same from the
            // field.
            Pointer: CapabilityExpectation.Works,
            Scroll: CapabilityExpectation.Dead,
            // Works: the percent both testers actually read, on this route -
            // 73% in #124 and 83% in #164 - and the descriptor above shows the
            // channel it can have arrived on - Input 0x90 on the FF00/0014
            // vendor collection, never the 030D's Feature 0x47, which this
            // model does not have.
            Battery: CapabilityExpectation.Works,
            Recommended: false,
            Why: "Windows' own driver. The pointer works and the battery percent reads - two "
               + "testers with a Magic Mouse v2 have both read one, 73% and 83% (issues #124 "
               + "and #164) - but the wheel does nothing."),
    ];

    // The table for a v1/v2-family PID this project has NO evidence about at
    // all: today that is the 0310 (the Apple Wireless Mouse) and any PID in the
    // family this app does not recognise. Same two choices as the tables above,
    // same scroll story, same Test Mode answer. The battery cells differ for
    // one reason only: nobody has ever run this app against one of these, and
    // nobody has reported doing so, so driver repo issue #22 stays open for
    // them. That is a gap in TESTING, not a known failure - they may well read
    // exactly like the 030D. Neither the 030D's Feature 0x47 measurement nor
    // the 0269's field report is copied here: a different report descriptor on
    // a different mouse, and an observation on a different model, are both
    // somebody else's evidence. The sentences below name no model, because the
    // honest claim is the same for every PID that reaches them: this one has
    // not been measured.
    static readonly DriverOption[] UnconfirmedBatteryOptions =
    [
        new(IdBootCamp,
            TrayMenu.V1V2RadioBootCamp,
            Pointer: CapabilityExpectation.Works,
            Scroll: CapabilityExpectation.Works,
            // Unknown: driver repo issue #22, no v2 hardware measured.
            Battery: CapabilityExpectation.Unknown,
            Recommended: true,
            // Same wording as the v1 row and for the same reasons, down to the
            // two named routes; only the battery sentence differs, because only
            // the battery has not been measured here.
            Why: "Apple's own mouse driver - the one Apple ships for Windows - and the only "
               + "choice here that makes the wheel scroll. Apple signed it and Microsoft "
               + "countersigned it, so Test Mode is not required and no security setting has "
               + "to change. You do not run Apple's Boot Camp installer to get it: that "
               + "installer refuses to run on a PC that is not a Mac. You install just the "
               + "driver, either from the INF package or with a script that registers the "
               + "driver directly - both end with the same Apple driver file doing the same "
               + "job, so the result is the same either way. This app only opens the download "
               + "page for the INF package; it installs nothing itself. Whether the battery "
               + "percent reads on this model is not confirmed: this app has never been run "
               + "against one."),
        new(IdStockWindows,
            TrayMenu.V1V2RadioStockWindows,
            // README.md:201, as for the v1: no Apple filter, no wheel.
            Pointer: CapabilityExpectation.Works,
            Scroll: CapabilityExpectation.Dead,
            // Unknown: driver repo issue #22, no v2 hardware measured.
            Battery: CapabilityExpectation.Unknown,
            Recommended: false,
            Why: "Windows' own driver. The pointer works and the wheel does not. Whether the "
               + "battery percent reads is not confirmed on this model: this app has never "
               + "been run against one."),
    ];

    // --- Magic Keyboard: one choice ----------------------------------------
    //
    // README.md:177-181 keyboard table: the Driver column is the "SDP patch
    // (not a kernel driver)", the Scroll column is "n/a" and Battery is "Yes
    // after patch". README.md:269 "A one-time registry patch of the Bluetooth
    // SDP cache ... No kernel driver."
    // So there is exactly one driver story (Windows' own), scroll is
    // NotApplicable - a keyboard has no wheel to be dead - and the pointer is
    // NotApplicable too, matching DeviceCapability.PointerApplies, which
    // excludes MagicKeyboard.
    //
    // BATTERY: "Yes AFTER PATCH" is the whole of what was measured
    // (docs/DRIVER-MATRIX.md:58, live read [47 0E] at :162), and the percent
    // does not come from a driver at all - KeyboardBatteryDevice returns -2
    // until scripts/kbd-patch-cachedservices.ps1 has landed. So this cell is
    // the PATCH's state and never the driver's: a keyboard known to be patched
    // is the keyboard that was measured and keeps Works, while not-patched and
    // not-checked are Unknown - a patch that is not there yet is not a fault,
    // and per the honesty rules at the top of this file Unknown never means
    // broken. The row that offers to apply it ("Fix battery reads",
    // TrayApp.cs:1589-1593) is where that is said. The two tables differ in
    // that one cell: the driver story, and so the Why, is identical either way.
    static readonly DriverOption KeyboardStockOption =
        new(IdStockWindows,
            TrayMenu.V3RadioStockWindows,
            Pointer: CapabilityExpectation.NotApplicable,
            Scroll: CapabilityExpectation.NotApplicable,
            Battery: CapabilityExpectation.Unknown,
            Recommended: true,
            Why: "Windows' own keyboard driver is the only choice. There is no scroll "
               + "driver for a keyboard, and battery percent comes from the one-time "
               + "SDP cache patch rather than from any driver, so the percent reads only "
               + "once that patch is applied to this keyboard.");

    static readonly DriverOption[] KeyboardOptions = [KeyboardStockOption];

    // The patched table says what is true NOW. Reusing the unpatched Why here
    // would put "the percent reads only once that patch is applied" above a
    // battery cell that already reads Works - the driver story is identical
    // either way, so only the patch clause changes.
    static readonly DriverOption[] PatchedKeyboardOptions =
    [
        KeyboardStockOption with
        {
            Battery = CapabilityExpectation.Works,
            Why = "Windows' own keyboard driver is the only choice. There is no scroll "
                + "driver for a keyboard, and battery percent comes from the one-time "
                + "SDP cache patch rather than from any driver. That patch is applied "
                + "to this keyboard, so the percent reads.",
        },
    ];

    // --- Magic Trackpad: one choice ----------------------------------------
    //
    // README.md's "Trackpads it knows" section (:190) promises "Battery
    // percent, the enable switch, the warning level and the time warnings.
    // There's no scroll or gesture driver for a trackpad." - and its table
    // (:194-196) carries Battery "Yes" on all three trackpad PIDs.
    // A trackpad therefore gets one driver story and NotApplicable scroll. The
    // app can offer the Boot Camp trackpad INF for the v1 pad
    // (TrayMenu.ShowTrackpadV1BootCamp), but that is a separate device-row
    // offer and not a scroll choice this layer can predict scroll for, so it is
    // deliberately not a second option here.
    //
    // BATTERY: Unknown. The README "Yes" above is hedged - "though no tester
    // has confirmed it yet" - because no trackpad has ever been paired to the
    // PC this app is developed against: docs/DRIVER-MATRIX.md:59 records the
    // whole kind as "UNMEASURED here", :169-172 repeats that in prose, and
    // TrackpadBatterySentence below says of which report a trackpad answers
    // on that it "has never been confirmed here". The cell now says the same
    // thing the paragraph does. Unknown is untested
    // hardware, never a missing capability, and no patch state is evidence
    // about a trackpad: the SDP patch is keyboard-only.
    static readonly DriverOption[] TrackpadOptions =
    [
        new(IdStockWindows,
            TrayMenu.V3RadioStockWindows,
            Pointer: CapabilityExpectation.Works,
            Scroll: CapabilityExpectation.NotApplicable,
            Battery: CapabilityExpectation.Unknown,
            Recommended: true,
            Why: "Windows' own driver is the only choice. The pointer works and this app "
               + "ships no trackpad scroll or gesture driver. Whether the battery percent "
               + "reads is not confirmed: no trackpad has ever been paired to the PC this "
               + "app was built against, so nothing here is installed or applied for it."),
    ];

    // --- What a keyboard or a trackpad is ACTUALLY running -----------------
    //
    // These two kinds were the one family this layer could only speak about in
    // the negative. DriverHealthChecker never looks at them - it is called
    // with skipNonScroll: true (DriverHealthChecker.cs:449) and its gate at
    // :537 drops every PID in NonScrollApplePids - so their DriverStatus
    // arrives null, CurrentOptionId cannot name an option, and the advice fell
    // through to UnidentifiedStateClause: "The driver bound to this device has
    // not been read yet, so what works cannot be confirmed." On a Magic
    // Keyboard that sentence is false. The driver is perfectly readable, and
    // it is Microsoft's own from end to end. Measured on the reference PC
    // (2026-09-16), keyboard PID 0239, every node Status OK:
    //   BTHENUM parent : hidbth.inf, Microsoft, 10.0.26100.8737, stack
    //                    \Driver\HidBth, \Driver\BthEnum; Lower/UpperFilters
    //                    EMPTY
    //   ...&COL01      : Service kbdhid, keyboard.inf, Microsoft,
    //                    10.0.26100.8972, stack \Driver\kbdclass,
    //                    \Driver\kbdhid, \Driver\HidBth; filters EMPTY
    //   ...&COL02/03   : hidserv.inf, Microsoft, stack \Driver\HidBth; the
    //                    battery Feature cap lives on COL02
    //                    (DeviceRegistry.cs:138-140)
    // So the honest line for that row is affirmative and specific, and this is
    // where it is written.
    //
    // This stays a PURE function, like everything else in this file: the live
    // reads belong to StockDriverReader (the driver in use) and SdpPatchReader
    // (whether this repo's registry patch is applied), both non-elevated and
    // read-only. Their results arrive here as data.
    //
    // Why this is not a new DriverStatus member: that enum is mouse-shaped.
    // Classify (DriverHealthChecker.cs:277-280) would call a keyboard
    // UnknownAppleMouse, Aggregate (:387-413) would poison the global status,
    // AfterFilterServiceState (:316-325) would flip Ok to NotBound, and
    // BoundCandidates / PreferredBoundName (:82-146) are filtered to the
    // Apple/KMDF service-name families and can never return kbdhid or HidBth.
    // A keyboard therefore gets its own small notion - "here is the stock
    // driver that was read" - and nothing else changes.
    //
    // Battery is a SEPARATE story from the driver on both kinds, and the two
    // kinds do not share it:
    //   keyboard - the percent needs this repo's one-time patch of the
    //     Bluetooth SDP cache (scripts/kbd-patch-cachedservices.ps1:37-38,
    //     :129 insert 09 20 B1 02 where a stock record carries 81 02 C0 C0),
    //     NOT a driver. KeyboardBatteryDevice.GetBatteryPercent returns -2
    //     until it is applied. SdpPatchReader now reads back whether it
    //     landed, so applied / not applied / could not check are three
    //     different sentences below, and Unknown NEVER implies missing.
    //   trackpad - no patch at all; see TrackpadBatterySentence.
    internal static string? StockDriverLine(
        DeviceKind kind, string? pid, StockDriverInfo? info, SdpPatchState? sdp)
    {
        if (!HasStockDriverEvidence(kind, pid, info))
            return null;

        var battery = kind == DeviceKind.MagicKeyboard
            ? KeyboardBatterySentence(sdp)
            : TrackpadBatterySentence();
        return $"{DriverSentence(kind, info!)} {HealthSentence(info!)} {battery}";
    }

    // The four kinds this app binds no vendor driver for: Windows' own driver
    // is the only thing they can be on, so "which driver" is a reading rather
    // than a choice. Shared by CurrentOptionId and by the stock-driver line so
    // the set cannot drift between them.
    internal static bool IsStockOnlyKind(DeviceKind kind) =>
        kind is DeviceKind.MagicKeyboard or DeviceKind.MagicTrackpadV1
             or DeviceKind.MagicTrackpadV2 or DeviceKind.MagicTrackpadV3;

    // Whether there is anything to say. A null record means StockDriverReader
    // could not read the driver, and a record whose every field came back
    // empty says just as little: both leave the old "not read yet" clause in
    // place, because that clause is then TRUE. A 0323 that arrived with some
    // other kind keeps the v3 mouse story, exactly as OptionsFor does.
    internal static bool HasStockDriverEvidence(DeviceKind kind, string? pid, StockDriverInfo? info)
    {
        if (info is null || TrayMenu.IsV3(kind, pid) || !IsStockOnlyKind(kind))
            return false;

        return Clean(info.Service) is not null
            || Clean(info.InfPath) is not null
            || Clean(info.Provider) is not null
            || Clean(info.Version) is not null
            || StackNames(info.Stack).Count > 0;
    }

    // Plain words first, then the identifying facts, so a user who does not
    // know what an INF is still learns that Windows' own driver is in use.
    static string DriverSentence(DeviceKind kind, StockDriverInfo info)
    {
        var facts = new List<string>(4);
        var service = Clean(info.Service);
        var inf = Clean(info.InfPath);
        if (service is not null && inf is not null)
            facts.Add($"the {service} service from {inf}");
        else if (service is not null)
            facts.Add($"the {service} service");
        else if (inf is not null)
            facts.Add($"the driver package {inf}");
        if (Clean(info.Provider) is string provider)
            facts.Add($"provider {provider}");
        if (Clean(info.Version) is string version)
            facts.Add($"version {version}");
        var stack = StackNames(info.Stack);
        if (stack.Count > 0)
            facts.Add($"driver stack {string.Join(", ", stack)}");

        return $"{LongDriverName(kind)} is what this {KindNoun(kind)} is running on: "
             + $"{string.Join(", ", facts)}.";
    }

    // "Present and problem-free" is the whole claim because it is the whole of
    // what was measured. StockDriverReader.NodeOk is
    // problem == 0 && (status & DN_HAS_PROBLEM) == 0 and never reads DN_STARTED
    // (StockDriverReader.cs:442-472, where that omission is recorded as a
    // measured decision): the reference PC's BTHENUM {00001200} SDP parent
    // counts toward AllNodesOk=true on status word 0x01802000 with DN_STARTED
    // CLEAR, because that profile node carries no function driver to start
    // while the keyboard types perfectly. So neither branch may say "started" -
    // the affirmative one would assert it on a node where it is measured clear,
    // and the negative one would imply a started check was attempted.
    //
    // AllNodesOk = false means NOT CONFIRMED, never broken - it is also what an
    // unreadable status returns. Missing evidence is not a fault, so the false
    // branch still names the driver affirmatively and never asks the user to
    // repair anything.
    static string HealthSentence(StockDriverInfo info) =>
        info.AllNodesOk
            ? "Every device node it owns was read as present, and Windows reports no problem "
              + "with any of them, so it is working, and there is nothing for you to install: "
              + "Windows ships this driver itself."
            : "Not every device node it owns could be confirmed present and problem-free on "
              + "this read, which is missing evidence and not a fault. There is still nothing "
              + "for you to install: Windows ships this driver itself.";

    // Three states, three sentences, and the Unknown one is the reason this
    // function exists: it must not read as "the patch is missing". The offer
    // it points NotApplied at is the existing orange "Fix battery reads" item
    // on the device row (TrayApp.cs:1493-1496), which is still gated on the
    // -2 the keyboard reports until the patch lands.
    //
    // The Applied branch also has to cover one real, non-broken state that
    // looks like a failure: patch present in CachedServices but the HID read
    // still -2, because hidbth only re-reads the SDP cache when the radio
    // cycles - the patch script ends on exactly that instruction ("Toggle BT
    // off/on for hidbth to re-read CachedServices",
    // scripts/kbd-patch-cachedservices.ps1). So this branch names the cure and
    // never says "broken", and never tells the user to run the patch again.
    static string KeyboardBatterySentence(SdpPatchState? sdp) => (sdp ?? SdpPatchState.Unknown) switch
    {
        SdpPatchState.Applied =>
            "The battery percent does not come from a driver at all: it comes from this app's "
            + "one-time patch of the Bluetooth SDP cache in the registry, and that patch is "
            + "applied for this keyboard right now, which is what lets the percent read. If "
            + "the battery row is still blank, turn Bluetooth off and back on - Windows only "
            + "re-reads that cache when the radio cycles - and do not run the patch again.",
        SdpPatchState.NotApplied =>
            "The battery percent does not come from a driver at all: it comes from this app's "
            + "one-time patch of the Bluetooth SDP cache in the registry, and that patch is "
            + "absent for this keyboard right now, so the percent cannot read until it is "
            + "there. The \"Fix battery reads\" item on this device's row applies it, once, "
            + "with one administrator approval.",
        _ =>
            "The battery percent does not come from a driver at all: it comes from this app's "
            + "one-time patch of the Bluetooth SDP cache in the registry. Whether that patch "
            + "is in place could not be checked on this read, so this app is not claiming "
            + "either way - a percent on the battery row above means it is there.",
    };

    // INFERENCE, not measurement, and reconciled AGAINST THE CODE (#134). No
    // trackpad has ever been paired to the PC this app is developed against, so
    // this sentence is read off the code path rather than off hardware - and
    // the code, not the older prose that used to stand here, is the ground
    // truth. MouseBatteryDevice.KnownMice carries 030E, 0265 and 0324, and
    // MouseBatteryDevice.GetBatteryPercent routes every trackpad kind to
    // ReadV1V2Feature; only MagicMouseV3 / 0323 takes ReadV3Rid90, which is the
    // fixed "Input 0x90 on COL02" path. So a trackpad gets BOTH channels tried
    // on whatever node this app opened - MouseBatteryDevice.AttemptOrder always
    // builds both - and its own descriptor only decides which goes first: the
    // Input report 0x90 attempt leads when the node is itself the 0xFF00 /
    // 0x0014 vendor collection, otherwise the Generic Device Controls
    // battery-strength FEATURE report HidP_GetValueCaps finds leads (report
    // 0x47 on the measured 030D). The undeclared one is still attempted, and
    // the expected outcome when it does not answer is a logged
    // MOUSE_CHANNEL_FAIL.
    //
    // The claim this comment used to make - "Input report 0x90 on the COL02
    // collection" - was the v3's path copied onto devices that never take it.
    // It was the PROSE that was corrected, not the read: with no trackpad to
    // measure there is no evidence the probe order is wrong, and
    // rewriting a read to match a sentence would be exactly the guess this file
    // exists to refuse. The SDP patch
    // (scripts/kbd-patch-cachedservices.ps1) is keyboard-only and never touches
    // a trackpad. The whole cell therefore stays explicitly UNVERIFIED in the
    // copy below: if a trackpad is ever measured, this is the line to correct.
    static string TrackpadBatterySentence() =>
        "The battery percent comes straight off the trackpad over HID, read by this app "
        + "itself: nothing is installed for it and no registry patch is involved, so there is "
        + "nothing to apply here. The read takes the same descriptor-driven path as the older "
        + "mice: whichever battery report the trackpad's own HID descriptor declares - a "
        + "vendor input report if the node this app opens carries that collection, otherwise "
        + "the feature report - rather than the fixed input report the 2024 mouse uses. That "
        + "is read off this app's own code and not off hardware: no trackpad has been paired "
        + "to the PC this app was built against, so which report a trackpad really answers on "
        + "has never been confirmed here.";

    static string LongDriverName(DeviceKind kind) =>
        kind == DeviceKind.MagicKeyboard ? "Windows' own keyboard driver" : "Windows' own driver";

    static string KindNoun(DeviceKind kind) =>
        kind == DeviceKind.MagicKeyboard ? "keyboard" : "trackpad";

    // Registry data, not authored copy: a provider, INF or version string can
    // hold anything, and every string this app shows is plain ASCII on purpose
    // (this repo has been bitten by mojibake in tray strings). So values are
    // filtered to printable ASCII, trimmed and clamped, and whatever is left
    // empty counts as not read rather than as a blank fact.
    const int MaxFactChars = 64;
    const int MaxStackNames = 8;

    static string? Clean(string? s)
    {
        if (string.IsNullOrWhiteSpace(s))
            return null;

        var kept = new System.Text.StringBuilder(s!.Length);
        foreach (var c in s)
        {
            if (c >= 0x20 && c < 0x7F)
                kept.Append(c);
        }

        var cleaned = kept.ToString().Trim();
        if (cleaned.Length == 0)
            return null;
        return cleaned.Length <= MaxFactChars
            ? cleaned
            : cleaned[..MaxFactChars].TrimEnd() + "...";
    }

    // StockDriverReader hands over LEAF driver names ("kbdclass", "kbdhid",
    // "HidBth"): it strips the "\Driver\" prefix once, in the reader, so this
    // layer can print them as they are.
    static List<string> StackNames(string[]? stack)
    {
        var names = new List<string>(stack is null ? 0 : stack.Length);
        if (stack is null)
            return names;

        foreach (var raw in stack)
        {
            if (names.Count >= MaxStackNames)
                break;
            if (Clean(raw) is string name)
                names.Add(name);
        }
        return names;
    }

    // The one PID whose battery read this app has actually observed: the
    // reference PC's 030D, 97% through its unified Feature 0x47 report. Keyed
    // on the PID and never on DeviceKind, because 0310 - the Apple Wireless
    // Mouse, a different device that has never been measured - is filed under
    // DeviceKind.MagicMouseV1 on purpose, so that its AA-cell battery alerts
    // stay right (see the "WHY THE SPLIT IS BY PID" note above, #137). A
    // measurement taken on one model is never evidence about another, so this
    // is the whole gate on the Works battery cell for this family.
    internal static bool HasMeasuredBattery(string? pid) =>
        pid is not null && pid.Equals("030d", StringComparison.OrdinalIgnoreCase);

    // The one PID this project has FIELD REPORTS about and no measurement: the
    // 0269 of issues #124 and #164. Deliberately a second gate rather than
    // another arm of HasMeasuredBattery, because the two are different grades
    // of evidence and must not be able to collapse into each other - the 030D
    // was read on this project's own desk, the 0269 was reported by two
    // testers on two PCs nobody here has seen, and only the former may ever
    // claim a measured channel. Reports do not accumulate into a measurement:
    // a third and a fourth would still land on this gate, not the other one.
    internal static bool HasFieldReportedBattery(string? pid) =>
        pid is not null && pid.Equals("0269", StringComparison.OrdinalIgnoreCase);

    // The same rule over every kind this app predicts for: an affirmative
    // battery cell requires a measurement of THIS device in THIS state, and a
    // PID alone cannot carry two of the three facts that decide it -
    //   kind, because a trackpad has no measurement at any PID
    //     (docs/DRIVER-MATRIX.md:59 "UNMEASURED here"), and
    //   the SDP patch state, because a keyboard's measurement is the PATCHED
    //     keyboard's (:58, :162) and nothing predicts a percent without it.
    // The mice are unchanged: 0323 is the measured 2024 mouse (Input 0x90 on
    // COL02, :55) and the v1/v2 family still asks the single-argument model
    // gate above, so 030D keeps its 97% and 0269 / 0310 stay unmeasured.
    // The first two arms are stated, not dispatched: OptionsFor returns the
    // mouse tables before it ever reaches them. They are here so the
    // invariant can be asserted over every kind in one place, rather than
    // once per table.
    internal static bool HasMeasuredBattery(DeviceKind kind, string? pid, SdpPatchState? sdp)
    {
        if (TrayMenu.IsV3(kind, pid))
            return true;
        if (TrayMenu.IsV1V2Mouse(kind))
            return HasMeasuredBattery(pid);
        if (kind == DeviceKind.MagicKeyboard)
            return sdp == SdpPatchState.Applied;
        // Trackpads, and anything this app binds no driver for.
        return false;
    }

    // IsV3 first so a 0323 that arrived with some other DeviceKind still gets
    // the v3 story, exactly as TrayMenu.IsV3 is used elsewhere.
    //
    // sdp is the SDP cache patch reading (SdpPatchReader), and it reaches only
    // the one kind whose battery prediction is the patch's state. It defaults
    // to null - no reading taken - which is NOT the patched keyboard, so a
    // caller that has not read the patch gets no affirmative battery claim.
    internal static IReadOnlyList<DriverOption> OptionsFor(
        DeviceKind kind, string? pid, SdpPatchState? sdp = null)
    {
        if (TrayMenu.IsV3(kind, pid))
            return V3Options;
        // Every PID in the v1/v2 family shares the same two choices and the
        // same scroll story; only the battery cell differs, and it differs by
        // MODEL, which is the PID - not by DeviceKind. 030D was measured here,
        // 0269 was reported twice from the field (#124, #164), and 0310 has
        // neither. An unrecognised or missing PID has been neither either, so
        // it falls to the unconfirmed table rather than inheriting another
        // model's evidence.
        if (TrayMenu.IsV1V2Mouse(kind))
        {
            if (HasMeasuredBattery(pid))
                return MeasuredV1Options;
            return HasFieldReportedBattery(pid) ? FieldReportedV2Options : UnconfirmedBatteryOptions;
        }
        if (kind == DeviceKind.MagicKeyboard)
        {
            return HasMeasuredBattery(kind, pid, sdp)
                ? PatchedKeyboardOptions
                : KeyboardOptions;
        }
        if (kind is DeviceKind.MagicTrackpadV1 or DeviceKind.MagicTrackpadV2
                 or DeviceKind.MagicTrackpadV3)
            return TrackpadOptions;
        // Logitech rows are battery-only and not an Apple driver story at all.
        // No options means no recommendation and no advice, rather than advice
        // invented for a device this app never binds a driver to.
        return [];
    }

    // sdp is passed straight to OptionsFor: on a Magic Keyboard the recommended
    // option is the same choice either way, but its Why is the patched or the
    // unpatched sentence, and a caller rendering that Why beside rows built
    // from the same patch state must get the matching one.
    internal static DriverOption? RecommendedFor(
        DeviceKind kind, string? pid, SdpPatchState? sdp = null)
    {
        foreach (var o in OptionsFor(kind, pid, sdp))
        {
            if (o.Recommended)
                return o;
        }
        return null;
    }

    // Which option the device is on right now, or null when the status does not
    // identify one. Mirrors TrayMenu's selected-radio mapping so the advice line
    // and the checked radio always agree:
    //   v3:    PatchedKmdf -> KMDF, PathAPatched -> Patched Apple,
    //          StockKmdf -> Stock Windows (TrayApp.cs:120-125)
    //   v1/v2: Ok -> Boot Camp, NotInstalled -> Stock Windows
    //          (TrayApp.cs:139-143)
    // Every other DriverStatus member is deliberately null: NotBound (package
    // present, nothing bound), Error (transient registry failure),
    // UnknownAppleMouse (PID outside the catalog), plus any status belonging to
    // the other device family. Null propagates to "cannot be confirmed" in
    // AdviceLine and to false in IsOnRecommended.
    internal static string? CurrentOptionId(DeviceKind kind, string? pid, DriverStatus? status)
    {
        if (status is null)
            return null;

        if (TrayMenu.IsV3(kind, pid))
        {
            return status switch
            {
                DriverStatus.PatchedKmdf => IdKmdf,
                DriverStatus.PathAPatched => IdPatchedApple,
                DriverStatus.StockKmdf => IdStockWindows,
                _ => null,
            };
        }

        if (TrayMenu.IsV1V2Mouse(kind))
        {
            return status switch
            {
                DriverStatus.Ok => IdBootCamp,
                DriverStatus.NotInstalled => IdStockWindows,
                _ => null,
            };
        }

        if (IsStockOnlyKind(kind))
        {
            // These devices bind no vendor filter, so the only driver they can
            // be on is Windows' own. DriverHealthChecker reports Ok both for
            // "healthy" and for "no Apple mouse paired", and NotInstalled when
            // no filter package exists - both are the stock state here.
            return status switch
            {
                DriverStatus.Ok => IdStockWindows,
                DriverStatus.NotInstalled => IdStockWindows,
                _ => null,
            };
        }

        return null;
    }

    internal static bool IsOnRecommended(DeviceKind kind, string? pid, DriverStatus? status)
    {
        var rec = RecommendedFor(kind, pid);
        if (rec is null)
            return false;
        return CurrentOptionId(kind, pid, status) == rec.Id;
    }

    // The line the menu shows in EVERY state, not only NotBound. Null only when
    // this app has no driver story for the device at all.
    //
    // stock / sdp are the readings for the kinds DriverHealthChecker skips: a
    // keyboard or trackpad whose driver has actually been read is described
    // from that reading instead of from a DriverStatus that was never taken.
    // Both default to null, which is exactly the old behaviour.
    internal static string? AdviceLine(
        DeviceKind kind, string? pid, DriverStatus? status,
        StockDriverInfo? stock = null, SdpPatchState? sdp = null)
    {
        var rec = RecommendedFor(kind, pid, sdp);
        if (rec is null)
            return null;

        // Read evidence outranks the mouse-shaped status on these kinds. Their
        // DriverStatus is null or a cross-family leftover no matter how healthy
        // they are, while the driver itself is sitting there readable - so once
        // it has been read, that reading is the line, and the "not read yet"
        // clause below is reserved for the case where it genuinely was not.
        if (StockDriverLine(kind, pid, stock, sdp) is string stockLine)
            return $"You are on the recommended driver for this device: {rec.Label}. {stockLine}";

        var options = OptionsFor(kind, pid, sdp);
        var currentId = CurrentOptionId(kind, pid, status);

        if (currentId is null)
            return $"{UnidentifiedStateClause(kind, pid, status)} {RecommendClause(rec)}";

        if (currentId == rec.Id)
            return $"You are on the recommended driver for this device: {rec.Label}. {rec.Why}";

        DriverOption? current = null;
        foreach (var o in options)
        {
            if (o.Id == currentId)
            {
                current = o;
                break;
            }
        }
        // CurrentOptionId only ever names an id from this device's own option
        // list, so this cannot be hit; keep it honest rather than throwing.
        if (current is null)
            return $"{UnidentifiedStateClause(kind, pid, status)} {RecommendClause(rec)}";

        return $"This device is on {current.Label}: {StayingCost(current)} {RecommendClause(rec)}";
    }

    static string RecommendClause(DriverOption rec) =>
        $"Recommended: {rec.Label} - {rec.Why}";

    // What it costs to stay on a non-recommended choice, in the user's terms,
    // read straight off that choice's own expectations so the sentence cannot
    // contradict the capability cells above it.
    static string StayingCost(DriverOption current) => (current.Scroll, current.Battery) switch
    {
        (CapabilityExpectation.EitherOrOnly, CapabilityExpectation.EitherOrOnly) =>
            "scroll and battery are mutually exclusive on it, so you can have one or "
            + "the other, never both.",
        (CapabilityExpectation.Dead, CapabilityExpectation.Works) =>
            "the pointer and the battery percent work, but the wheel stays dead.",
        (CapabilityExpectation.Dead, _) =>
            "the wheel stays dead on it.",
        // Boot Camp and KMDF are the recommended choice everywhere they are
        // offered, so no all-Works option reaches this switch today.
        _ => "it is not the driver this app recommends for this device.",
    };

    // Says what is unknown. Never predicts capabilities from a status it could
    // not match, and never reports the device as configured correctly.
    static string UnidentifiedStateClause(DeviceKind kind, string? pid, DriverStatus? status) =>
        status switch
        {
            null =>
                "The driver bound to this device has not been read yet, so what works "
                + "cannot be confirmed.",
            DriverStatus.NotBound =>
                TrayMenu.IsV3(kind, pid) || TrayMenu.IsV1V2Mouse(kind)
                    ? "A scroll driver is installed on this PC but nothing is bound to this "
                      + "mouse, so the wheel is dead."
                    : "No driver is bound to this device, so what works cannot be confirmed.",
            DriverStatus.NotInstalled =>
                "No scroll driver package for this device is installed on this PC, so the "
                + "wheel is dead.",
            DriverStatus.Error =>
                "The driver state could not be read on this PC, so what works cannot be "
                + "confirmed.",
            DriverStatus.UnknownAppleMouse =>
                "Windows reports an Apple mouse that is not in this app's catalog, so its "
                + "driver cannot be matched and what works cannot be confirmed.",
            // Cross-family leftovers: a v3 status seen on a v1/v2 row, or Ok on
            // a v3 row. Classify does not produce these pairings, but the menu
            // must still say something true if one ever arrives.
            _ =>
                "The driver bound to this device does not match any of the choices for it, "
                + "so what works cannot be confirmed.",
        };
}
