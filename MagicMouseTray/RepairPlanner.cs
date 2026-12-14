// SPDX-License-Identifier: MIT
namespace MagicMouseTray;

// What is wrong with one device, in priority order. First match wins in PlanOne.
internal enum RepairProblem
{
    None,
    FilterStoppedButBound,
    NoInstances,
    UsbPhantomsOnly,
    ConfigDisabledButLive,
    FilterPackageMissing,
    ConflictingFilters,
    FilterNotInStack,
    PointerChildMissing,
    BatteryReadBlocked,
}

// What the user (or the app) has to do about it.
internal enum RepairAction
{
    None,
    RestartBtHidParent,
    PairInWindows,
    EnableInApp,
    InstallDriver,
    RemoveStaleFilter,
    // Guidance only. The Apple multi-touch enable FEATURE report {F1,02,01} is
    // owned by the driver package's own scripts (mm-f1-once.ps1, and the
    // MmAutoF1Watcher scheduled task around it); docs/ENABLE-DISABLE.md,
    // "Magic Tray does not send F1, and must not start", names a second
    // implementation in Magic Tray an explicit NON-GOAL. So this
    // action never sends F1, never elevates and never runs a script: it tells
    // the user which component switches multitouch back on.
    RecommendMultitouchWatcher,
}

// One device as observed on the live machine. Built by DeviceSnapshotReader;
// this record itself is plain data so the planner can be tested off-Windows.
internal sealed record DeviceSnapshot(
    string Pid,
    int BthenumLiveCount,
    int UsbPhantomCount,
    bool Col01Present,
    bool Col02Present,
    string? BoundFilterName,
    // Is the scroll driver package on this PC at all? Evidence: the service key
    // plus the .sys file its ImagePath names
    // (DeviceSnapshotReader.InterpretServicePackage).
    //   true  - the key is there and so is the driver file.
    //   false - the probe answered and the package is not usable: no service
    //           key, or a leftover key whose .sys was deleted.
    //   null  - the registry read threw, or ImagePath could not be resolved so
    //           the file was never looked for. No evidence, never a finding.
    bool? FilterPackagePresent,
    // Does the SCM report the bound filter service as RUNNING? Evidence: the
    // STATE line of sc.exe query (DriverHealthChecker.InterpretServiceQuery).
    //   true  - a filter service on this stack answered RUNNING.
    //   false - every name on this stack was queried, every query answered,
    //           and none of them is running. This is the USB-C charge incident.
    //   null  - no name to ask about, or a query that did not answer (the 2 s
    //           timeout, a kill, Process.Start failing). No evidence, never a
    //           finding: "the scroll driver stopped" offers an elevated stack
    //           restart, which no failed read may buy.
    bool? FilterServiceRunning,
    bool? ConfigEnabled,
    // Every filter-family service named anywhere on this device's live stack,
    // in the reader's precedence order and with the registry's own casing.
    // Two or more entries mean Windows is told to load two rival builds of the
    // same vendor filter; BoundFilterName is the one that is actually running.
    string[] FilterCandidates,
    // DEVPKEY_Device_Stack evidence for this device: is the bound filter
    // actually in the live kernel stack Windows built for THIS mouse?
    //   true  - the bound filter name is in the stack, it really is attached.
    //   false - the stack was readable and the filter is NOT in it.
    //   null  - no evidence (nothing readable). Never a finding, ever.
    // This field exists because FilterServiceRunning cannot answer the
    // question: it is the word "RUNNING" in sc query output
    // (DriverHealthChecker.cs:340-345), which proves only that the driver
    // IMAGE is loaded on this PC, never that the filter attached to this
    // mouse's stack. After a Windows restart PnP can rebuild the BTHENUM
    // stack without the filter while LowerFilters still names it and the
    // SCM still reports it RUNNING.
    bool? FilterInStack,
    // Is there a live pointer device for this mouse at all? Evidence:
    // CM_Locate_DevNodeW(CM_LOCATE_DEVNODE_NORMAL) on the Bluetooth-transport
    // COL01 HID child devnode of this PID (DeviceDiagReader.PointerChildLive).
    //   true  - the COL01 child resolves as present, the pointer exists.
    //   false - a Bluetooth COL01 child key exists and does NOT resolve, so
    //           Windows has no working pointer for a mouse that is connected.
    //   null  - no such key at all, or the lookup failed. Never a finding.
    // USB / HID\VID_05AC charge-cable phantom COL01 keys are excluded by the
    // reader: a phantom COL01 exists on the reference PC, which is exactly why
    // the older substring flags (Col01Present/Col02Present) cannot answer this.
    bool? PointerChildLive,
    // Is the multitouch stream the scroll filter needs PROVABLY flowing right
    // now? Evidence: movement of the filter's own counter Diag\AclTranslateCount
    // (Rid12Count as fallback) under
    // HKLM\SYSTEM\CurrentControlSet\Services\<BoundFilterName>\Diag, sampled
    // between two reads by DeviceDiagReader.MultitouchAdvancing.
    //   true  - the counter advanced between samples, so ACL frames are being
    //           translated: scrolling really is working at this moment.
    //   null  - no evidence. First sample, counter unchanged, missing
    //           key/value, nothing bound, or any failure.
    //   false - never occurs, on purpose.
    // Two signals were measured and REJECTED for this field, and neither may
    // come back:
    //   Diag\LastAclReceived. Sampled 4x at 2.5 s on the reference PC while
    //   scrolling WORKED: 23, 23, 9, 23 (AclTranslateCount advancing 142271 ->
    //   142827 throughout). The "compact" 9 only means the last ACL frame was
    //   short, so reading 9 as "multitouch off" would raise a false finding
    //   whenever a sample landed on one. It is also last-seen, untimestamped
    //   and registry-persisted across reboot, which is why the driver repo's
    //   own watcher refuses to gate on it (mm-auto-f1-watcher.ps1:140-146).
    //   A usermode GET_REPORT(Input, 0x90) pull on COL02, which returned
    //   [90 00 00] 10/10 with a dead wheel AND with multitouch confirmed
    //   flowing.
    // A counter that is NOT advancing is equally worthless as a fault signal:
    // an idle mouse nobody is touching and a mouse that stopped sending touch
    // data look identical. Hence null, and hence no automatic scroll finding
    // anywhere in PlanOne - scroll help is user-initiated in the tray instead.
    bool? MultitouchAdvancing,
    // Does the driver package's multitouch watcher look alive on this PC?
    // Evidence: C:\ProgramData\MagicMouseDriver\auto-f1-watcher.log plus the
    // presence of the installed mm-auto-f1-watcher.ps1 beside it
    // (DeviceDiagReader.WatcherState). Machine-wide, not per device.
    //   true  - installed and its 5-minute heartbeat is recent.
    //   false - installed but the newest heartbeat is stale, so it is not
    //           running (or the scheduled task never started).
    //   null  - not installed, or nothing readable. Never a finding on its
    //           own, and never a finding at all: it only sharpens the wording
    //           of the tray's user-initiated "Scroll is not working" help.
    bool? ScrollWatcherHealthy,
    // The battery reading the tray's poller last got for this PID, with the
    // existing MouseBatteryDevice / KeyboardBatteryDevice sentinels:
    //   0..100 - a real percentage.
    //   -1     - no reading (nothing arrived, or the HID open failed).
    //   -2     - present but blocked, e.g. the keyboard's pairing record is
    //            missing the SDP Feature 0x47 cap Windows needs.
    //   -3     - AdaptivePoller collapsed three consecutive -1s.
    //   null   - not measured (no poll has run for this PID). Never a finding.
    int? LastBatteryPct);

internal sealed record RepairFinding(
    string Pid,
    RepairProblem Problem,
    RepairAction Action,
    string Title,
    string Detail,
    bool AutoFixable);

// Pure decision layer. No registry, no processes, no logging, no Windows types:
// everything it needs is already in the DeviceSnapshot handed to it.
//
// Three real field incidents drive the priority order:
//   0323 after a USB-C charge: pointer + battery fine, wheel dead, because the
//   filter service actually named in LowerFilters is not running.
//   030D after tray-disable + "Remove device": no PnP nodes at all, so nothing
//   can be enabled or restarted; the user has to pair it again first.
//   0323 after a Windows restart: the filter is still registered and its
//   service still reports RUNNING, but PnP rebuilt the stack without it, so
//   the wheel is dead while every service-level check looks healthy.
//
// BoundFilterName is the service name as found on the live stack (for example
// "MagicMouseDriver204Scroll"), not a catalog constant, so this file compares
// service names with the family predicates below and never by equality.
//
// Ownership rule: the catalog covers every Apple device this app knows about,
// not the two or three the user actually has. A PID with no live BTHENUM
// instance and no explicit enabled_<pid> config entry (ConfigEnabled null) has
// never been seen on this PC, so it is not a problem and produces no finding.
// An explicit entry is proof the device was here once - only then is "Windows
// has no record of it" news.
//
// Capability coverage: of the three things a user notices (pointer, scroll,
// battery) only pointer loss and the keyboard's blocked battery read have a
// signal that can tell "broken" from "idle", so only those two get automatic
// rules. A dead scroll wheel with a bound, running, attached filter has no
// such signal - every candidate was measured false-positive-prone (see
// DeviceSnapshot.MultitouchAdvancing) - so the tray offers scroll help on the
// user's own assertion instead of accusing a healthy mouse.
//
// All user-facing text is plain ASCII on purpose (this repo has been bitten by
// mojibake): hyphens only, no em dashes, no smart quotes.
internal static class RepairPlanner
{
    internal static RepairFinding? PlanOne(DeviceSnapshot snapshot)
    {
        // 1. Filter driver is still named on the live stack but its service is dead.
        if (snapshot.BthenumLiveCount > 0
            && snapshot.BoundFilterName is not null
            && snapshot.FilterPackagePresent == true
            && snapshot.FilterServiceRunning == false)
        {
            return new RepairFinding(
                snapshot.Pid,
                RepairProblem.FilterStoppedButBound,
                RepairAction.RestartBtHidParent,
                "Scroll wheel is dead - the scroll driver stopped",
                "Pointer movement, clicking and the battery reading all still work, so the mouse "
                + "itself is fine. The scroll driver service ("
                + FilterServiceFor(snapshot)
                + ") is not running, which usually happens after the mouse has been charged over a "
                + "USB-C cable. The mouse is still paired with this PC, so nothing has to be "
                + "removed and nothing has to be paired again. A scroll driver of this kind is "
                + "loaded by Windows while it builds the mouse's Bluetooth connection, so it "
                + "cannot be started by hand. The fix restarts the Bluetooth mouse connection on "
                + "this PC, so Windows loads the scroll driver again. It takes a few seconds and "
                + "the pointer may freeze briefly while it happens.",
                AutoFixable: true);
        }

        // 2. Two rival builds of the same vendor filter are registered on one
        // stack. Measured on the reference 0323: the BTHENUM device key still
        // carries "MagicMouseDriver" (stopped, left over from an older install)
        // while the instance key carries the running "MagicMouseDriver204Scroll".
        // Windows applies both LowerFilters values to the same stack, which is
        // what killed the wheel and zeroed the COL02 battery report. Ranked
        // below rule 1 because a stack whose chosen filter is dead needs the
        // restart first; this rule only fires while the chosen filter runs.
        if (snapshot.BthenumLiveCount > 0
            && snapshot.FilterCandidates.Length > 1
            && snapshot.FilterServiceRunning == true)
        {
            var stale = StaleFilters(snapshot);
            // Nothing to strip (every candidate is the bound one) is not a
            // conflict, and a finding naming no leftover would be unactionable.
            if (stale.Length > 0)
            {
                var working = FilterServiceFor(snapshot);
                var leftovers = string.Join(", ", stale);
                bool one = stale.Length == 1;
                var detail =
                    "Windows is set up to load more than one scroll driver for this single mouse. "
                    + "The working one (" + working + ") is running, and "
                    + (one ? "a leftover entry (" : "leftover entries (")
                    + leftovers + ") from an older install of the same driver "
                    + (one ? "is" : "are")
                    + " still registered on the same Bluetooth mouse. Two scroll drivers on one "
                    + "mouse get in each other's way: this can kill the scroll wheel and make the "
                    + "battery level read as unavailable. The fix removes ONLY the leftover "
                    + (one ? "entry (" : "entries (") + leftovers
                    + ") and then restarts the mouse connection, so Windows builds it again with "
                    + "a single scroll driver. The working driver (" + working + ") is kept, "
                    + "nothing is uninstalled, and the mouse is never unpaired. It needs "
                    + "administrator approval and takes a few seconds, and the pointer may freeze "
                    + "briefly while it happens.";
                return new RepairFinding(
                    snapshot.Pid,
                    RepairProblem.ConflictingFilters,
                    RepairAction.RemoveStaleFilter,
                    "Two scroll drivers are fighting over this mouse",
                    detail,
                    AutoFixable: true);
            }
        }

        // 2b. The reboot shape. The filter is registered on this stack, its
        // service was not read as stopped, and the filter is still not in the
        // live device stack. Field report after a Windows restart: the tray said
        // the mouse was on the right driver, the wheel was dead anyway, and
        // the repair menu said "No problems found" because every other input
        // was byte-identical to a healthy mouse.
        //
        // FilterServiceRunning cannot see this. It is the word "RUNNING" in
        // sc query output (DriverHealthChecker.cs:340-345): proof that the
        // driver image is loaded on this PC, never proof that the filter
        // attached to THIS mouse. The discriminator is DEVPKEY_Device_Stack -
        // the property this repo's own capture script reads on the live
        // BTHENUM instance, noting there that LowerFilters and sc query only
        // prove registration (scripts/capture-state.ps1, the
        // `$state.filterInStack` assignment, with the name match against the
        // returned string list in Test-StackHasFilter), and the one the
        // recovery script names the discriminator for this exact post-reboot
        // case (scripts/diagnose-and-recover.ps1, the header comment over
        // Get-DeviceStackEntry). FilterInStack carries it
        // into the planner. The A5/A6 pass rule in
        // docs/TEST-PLAN.md had already named this exact shape - wheel dead
        // while the BOUND filter service reports RUNNING - as a failure with
        // no diagnosis attached.
        //
        // Ranked below rule 2 because when two rival filter names are
        // registered, stripping the leftover is the better-evidenced repair
        // and it restarts the stack anyway, so it already covers this fix.
        // Numbered 2b, not 3, to keep the later rule numbers (and the docs
        // and tests that cite them) stable.
        //
        // FilterInStack null means the property could not be read: no
        // evidence, no finding. Nagging every PC whose stack read fails is
        // worse than missing the diagnosis on it.
        //
        // The service clause is != false, not == true: FilterInStack == false
        // is a MEASURED absence from the live stack, and an sc.exe query that
        // failed or timed out must not take that diagnosis away. == false is
        // not reachable here - with a bound name and the package present it
        // was already answered by rule 1 above, which offers the same
        // RestartBtHidParent repair - so this cannot double-fire, and the
        // detail text below asserts only what was read.
        if (snapshot.BthenumLiveCount > 0
            && snapshot.BoundFilterName is not null
            && snapshot.FilterPackagePresent == true
            && snapshot.FilterServiceRunning != false
            && snapshot.FilterInStack == false)
        {
            return new RepairFinding(
                snapshot.Pid,
                RepairProblem.FilterNotInStack,
                RepairAction.RestartBtHidParent,
                "Scroll wheel is dead - the driver is not attached to this mouse",
                // Only what was measured on THIS device. PointerChildLive sits
                // on the same snapshot and can be false or unread, and nothing
                // in this rule reads the battery at all, so the old opening -
                // "pointer movement, clicking and the battery reading all still
                // work" - claimed two capabilities the rule never looked at.
                (snapshot.PointerChildLive == true
                    ? "Pointer movement and clicking still work, but the scroll wheel "
                    : "The scroll wheel ")
                + "does nothing. The scroll driver ("
                + FilterServiceFor(snapshot)
                + ") is installed, and yet Windows built this "
                + "mouse's Bluetooth connection without it - which is what a restart of Windows "
                + "can leave behind. The mouse is still paired with this PC: nothing is "
                + "unpaired, and nothing is installed or removed. The fix restarts this mouse's "
                + "Bluetooth connection, so Windows builds the connection again with the scroll "
                + "driver in place. It needs administrator approval, takes a few seconds, and "
                + "the pointer may pause while it happens. If the rebuilt connection still "
                + "comes up without the scroll driver, pairing the mouse again is the next "
                + "step, and this menu will say so the next time it checks.",
                AutoFixable: true);
        }

        // 2c. The mouse is connected over Bluetooth and yet Windows has no
        // working pointer device for it: the cursor does not move at all. That
        // is the most severe loss of the three capabilities this planner can
        // see (pointer, scroll, battery), so it is ranked above everything
        // that only costs the wheel or the battery reading.
        //
        // The discriminator is a devnode presence lookup on the Bluetooth
        // COL01 HID child (DeviceDiagReader.PointerChildLive), NOT the old
        // Col01Present substring flag: on the reference PC a charge-cable
        // phantom HID\VID_05AC&PID_0323&MI_01&COL01 key exists, so the
        // substring flag reads true even when the Bluetooth pointer child is
        // gone. Phantom keys are excluded there and must never be acted on.
        //
        // null is "no COL01 child key at all, or the lookup failed": no
        // evidence, no finding. Only an existing-but-not-present child is a
        // fault, and the repair for it is the same stack rebuild rules 1 and
        // 2b use, which is why it is auto-fixable.
        if (snapshot.BthenumLiveCount > 0 && snapshot.PointerChildLive == false)
        {
            return new RepairFinding(
                snapshot.Pid,
                RepairProblem.PointerChildMissing,
                RepairAction.RestartBtHidParent,
                "Pointer is dead - Windows has no mouse device for it",
                "The mouse is connected to this PC, but Windows has no working pointer device "
                + "for it, so the cursor does not move. The mouse itself is still paired: "
                + "nothing is unpaired, and nothing is installed or removed. The fix rebuilds "
                + "this mouse's Bluetooth connection so Windows creates the pointer device "
                + "again. It needs administrator approval and takes a few seconds.",
                AutoFixable: true);
        }

        // 2d. Battery. Only ONE battery shape has a specific, actionable cause
        // measured behind it: a keyboard reporting -2 ("present but blocked"),
        // which is what KeyboardBatteryDevice returns when the pairing record
        // is missing the SDP Feature 0x47 cap Windows needs before it will
        // read the battery level. The existing guided SDP patch is exactly the
        // fix, so this reuses the InstallDriver offer path.
        //
        // Deliberately NOT fired for a mouse -2 or for any -3: on a mouse the
        // vendor battery report simply stops arriving whenever the multitouch
        // stream stops, and -3 is only AdaptivePoller collapsing three missed
        // reads - which an idle mouse produces all day. A rule that fires on
        // every idle mouse is precisely the nag this planner exists to avoid,
        // and that symptom has no automatic diagnosis anyway (see
        // MultitouchAdvancing: counter movement proves scroll works, its
        // absence proves nothing). -1 and null are likewise no evidence.
        if (snapshot.BthenumLiveCount > 0
            && snapshot.LastBatteryPct == -2
            && DriverHealthChecker.IsKeyboardPid(snapshot.Pid))
        {
            return new RepairFinding(
                snapshot.Pid,
                RepairProblem.BatteryReadBlocked,
                RepairAction.InstallDriver,
                "Battery level cannot be read for this keyboard",
                "The keyboard is connected and typing works, but Windows is not allowed to read "
                + "its battery level: the pairing record this PC holds for it is missing the "
                + "entry Windows needs before it will ask for the battery percentage. This app "
                + "can walk you through patching that pairing record. The keyboard stays paired "
                + "- nothing is unpaired and nothing about typing changes.",
                AutoFixable: false);
        }

        // Ownership gate: nothing live, nothing in the config for it, so this
        // PC has never had this catalog device. Reporting it as missing turned
        // a 2-device PC into 22 "problems". Placed after rules 1, 2, 2b, 2c
        // and 2d, which all need live instances and are therefore untouched
        // by it.
        if (snapshot.BthenumLiveCount == 0 && snapshot.ConfigEnabled is null)
            return null;

        // 3. Windows has no record of the device at all - nothing to enable or restart.
        if (snapshot.BthenumLiveCount == 0 && snapshot.UsbPhantomCount == 0)
        {
            var detail =
                "Windows no longer has any record of this mouse, so there is nothing on this PC to "
                + "switch back on and no driver to restart. Turn the mouse over and slide the power "
                + "switch off and then on again, until the light blinks. Then open Windows Settings, "
                + "go to Bluetooth and devices, choose Add device, pick Bluetooth, and select the "
                + "mouse when it appears in the list.";
            if (snapshot.ConfigEnabled == false)
            {
                detail += " Once it is paired again, come back to this menu and turn "
                    + "\"Show in Magic Tray\" back on for this mouse.";
            }

            return new RepairFinding(
                snapshot.Pid,
                RepairProblem.NoInstances,
                RepairAction.PairInWindows,
                "Mouse is not paired with this PC any more",
                detail,
                AutoFixable: false);
        }

        // 4. Only charge-cable leftovers are present. They are not a working connection.
        if (snapshot.BthenumLiveCount == 0 && snapshot.UsbPhantomCount > 0)
        {
            return new RepairFinding(
                snapshot.Pid,
                RepairProblem.UsbPhantomsOnly,
                RepairAction.PairInWindows,
                "Mouse is not connected over Bluetooth",
                "The only entries Windows still has for this mouse are leftovers from when it was "
                + "plugged in with a charging cable. They are not a working connection, they do "
                + "nothing on their own, and they must be left alone - this app will never enable, "
                + "restart or remove them. Over Bluetooth the mouse is not connected right now. "
                + "Turn the mouse over and slide the power switch off and then on again, until the "
                + "light blinks. Then open Windows Settings, go to Bluetooth and devices, choose "
                + "Add device, pick Bluetooth, and select the mouse when it appears.",
                AutoFixable: false);
        }

        // 5. Connected, but the user (or an earlier disable) switched it off in the app.
        if (snapshot.ConfigEnabled == false && snapshot.BthenumLiveCount > 0)
        {
            return new RepairFinding(
                snapshot.Pid,
                RepairProblem.ConfigDisabledButLive,
                RepairAction.EnableInApp,
                "Mouse is switched off in this app",
                "The mouse is connected to this PC, but it is switched off in Magic Tray, so the "
                + "tray hides it and stops reading its battery level. The fix simply turns "
                + "\"Show in Magic Tray\" back on for this mouse. Nothing is installed, nothing is "
                + "removed, and the mouse stays paired.",
                AutoFixable: true);
        }

        // 6. Connected, but the scroll driver package was never installed (or was removed).
        //
        // Only a device with a wheel may be told to install a scroll driver.
        // DeviceSnapshotReader.CatalogPids sweeps every Apple PID this app
        // knows - all three trackpads through MouseBatteryDevice.KnownMice and
        // the whole of KeyboardBatteryDevice.KnownKeyboards - so without this
        // guard a PC whose owner has a Magic Keyboard and no Magic Mouse (the
        // normal state of a PC with no Apple mouse filter package) got a
        // "Scroll driver is not installed" row per paired keyboard and
        // trackpad, offering a driver for a wheel the device does not have.
        // The same devices' own advice already says "Scroll: n/a" (DriverAdvisor
        // KeyboardOptions / TrackpadOptions) and DeviceCapability.ScrollDriverApplies
        // keeps the scroll row off their tray rows; the PID table is the only
        // thing a catalog sweep has to ask, so it reuses
        // DriverHealthChecker.IsNonScrollPid - the table that already keeps
        // those devices out of mouse driver status.
        //
        // false only: a package probe that could not be read says nothing about
        // whether the driver is installed, and sending that user to install a
        // driver they may already have is the nag this planner exists to avoid.
        if (snapshot.BthenumLiveCount > 0
            && snapshot.FilterPackagePresent == false
            && !DriverHealthChecker.IsNonScrollPid(snapshot.Pid))
        {
            return new RepairFinding(
                snapshot.Pid,
                RepairProblem.FilterPackageMissing,
                RepairAction.InstallDriver,
                "Scroll driver is not installed",
                "The mouse is connected, but the driver that makes the scroll wheel work is not "
                + "installed on this PC. On its own Windows only gives you pointer movement and "
                + "clicks for this mouse. Use the driver option in this menu to install the scroll "
                + "driver, then run this check again. Installing it needs administrator approval "
                + "and does not remove or re-pair the mouse.",
                AutoFixable: false);
        }

        return null;
    }

    internal static IReadOnlyList<RepairFinding> Plan(IReadOnlyList<DeviceSnapshot> snapshots)
    {
        var findings = new List<RepairFinding>();
        for (int i = 0; i < snapshots.Count; i++)
        {
            var finding = PlanOne(snapshots[i]);
            if (finding is not null)
                findings.Add(finding);
        }
        return findings;
    }

    // Was every driver/connection signal the rules can fire on actually
    // resolved on this PC - and did every device the sweep attempted produce
    // a snapshot to resolve it on? Two of those signals are tri-states whose
    // null means "never measured": rule 2b fires only on
    // FilterInStack == false and rule 2c only on PointerChildLive == false
    // (both predicates are in PlanOne above), so on a PC where
    // DEVPKEY_Device_Stack is unreadable (TEST-PLAN D19) or no Bluetooth
    // COL01 child key exists (D26) both read null, no rule fires, and the
    // count of findings alone cannot tell "checked and clean" apart from
    // "never checked".
    //
    // The shape of the test deliberately mirrors the reader's own probe
    // gates, so a null that exists because nothing was probed ON PURPOSE is
    // never counted as a gap:
    //   "bool? filterInStack = bth.InstanceCount > 0 && bound is not null"
    //       (the filterInStack assignment in DeviceSnapshotReader.ReadPid)
    //   "bool? pointerChildLive = bth.InstanceCount > 0"
    //       (the pointerChildLive assignment in the same method)
    // A device with no live BTHENUM instance is never probed at all - the
    // "do not pay for devices this PC never had" discipline - and a catalog
    // device this PC never owned must not drag the row down to the weaker
    // claim. Likewise, nothing filter-like bound means there is no stack
    // membership to read: on a connected Magic Keyboard (TEST-PLAN D31) no
    // vendor scroll filter applies at all, so FilterInStack is null by
    // construction and forever, and treating that as a failed measurement
    // would pin the weaker wording permanently on every keyboard-only PC. A
    // bound filter whose stack read failed is the real gap.
    //
    // The second gap is a device with NO snapshot at all, which the loop
    // below cannot see however carefully it reads what it was given:
    // DeviceSnapshotReader.Read wraps every catalog PID in its own
    // try/catch, and a read that throws logs REPAIR_SNAPSHOT_FAILED and adds
    // nothing to the list. Nothing else can be missing - ReadPid returns a
    // snapshot even for a catalog device this PC never owned - so
    // "fewer snapshots than devices attempted" means exactly "at least one
    // read threw", and a device that could not be read AT ALL is the most
    // complete failure of the lot. attemptedDeviceCount carries the size of
    // the sweep that produced this list (DeviceSnapshotReader.AttemptedDeviceCount).
    //
    // The comparison is "<", never "!=": a caller with no sweep behind it has
    // no count to give, and an absent (0) count must not invent a gap. The
    // default parameter is exactly today's contract - the list IS the whole
    // sweep - which is what keeps every case written against it unchanged.
    //
    // The weakest evidence on the PC wins, because the row speaks for the
    // whole PC: one unread device among otherwise fully measured ones is
    // still a claim the checker cannot make, whether it was read and left a
    // tri-state unresolved or never came back from the reader at all.
    //
    // An EMPTY list is the third gap, and it is not a clean PC. A real sweep
    // cannot produce one: DeviceSnapshotReader.Read walks
    // DeviceSnapshotReader.CatalogPids and ReadPid returns a snapshot even for
    // a catalog device this PC never owned, so zero snapshots means no sweep
    // has run. The tray builds the repair row at construction from the
    // initialisers - MenuLabel([], [], 0) - and before this it read as the
    // unqualified all-clear from no evidence at all, which is exactly what it
    // still says if the first RefreshFindings throws and returns early.
    //
    // LastBatteryPct is a rule input like the rest: rule 2d fires on a
    // connected keyboard reading -2, and null means no poll has produced a
    // reading for that PID yet - the first menu open before the first poll
    // lands, or any live keyboard the poller is skipping. An unresolved
    // battery signal on a device whose battery these rules DO speak for is a
    // gap in exactly the sense the tri-states are. On a mouse it is not: rule
    // 2d is gated on DriverHealthChecker.IsKeyboardPid and a mouse sentinel is
    // deliberately silent here, so no rule could have fired on it either way.
    static bool EvidenceComplete(IReadOnlyList<DeviceSnapshot> snapshots, int attemptedDeviceCount)
    {
        if (snapshots.Count == 0)
            return false;
        if (snapshots.Count < attemptedDeviceCount)
            return false;
        for (int i = 0; i < snapshots.Count; i++)
        {
            var snapshot = snapshots[i];
            if (snapshot.BthenumLiveCount <= 0)
                continue;
            if (snapshot.PointerChildLive is null)
                return false;
            if (snapshot.BoundFilterName is not null && snapshot.FilterInStack is null)
                return false;
            if (snapshot.LastBatteryPct is null
                && DriverHealthChecker.IsKeyboardPid(snapshot.Pid))
                return false;
        }
        return true;
    }

    // The 0-findings arm says what PlanOne actually looked at, and no more -
    // and it only says it about signals that were really read.
    //
    // The rules above read driver state (is the bound filter's service
    // running, is a rival build registered beside it, is the filter in the
    // live device stack, is the package installed) and connection state (are
    // there live BTHENUM instances, are the only entries charge-cable
    // phantoms, does the Bluetooth pointer child resolve). What they never
    // decide is whether the MOUSE battery percent is arriving, or whether the
    // wheel really scrolls: a mouse -2, -3 or -1 is deliberately silent, while
    // a connected keyboard reading -2 IS reported, by rule 2d. That rule reads
    // the sentinel and the PID, never the pairing record itself, and the
    // sentinel now carries exactly one cause: KeyboardBatteryDevice answers -2
    // only where the battery report is not exposed - no Feature cap
    // (KB_BATTERY_BLOCKED) or a read that failed (KB_FEATURE_BLOCKED). A read
    // that answered something other than a level is -1 (KB_BATTERY_ZERO,
    // KB_BATTERY_BAD), so a live interface can no longer buy this finding.
    // DeviceSnapshot.MultitouchAdvancing is a tri-state that can raise no
    // problem row in any state: false never occurs and null means only "no
    // evidence", so a still counter is never a fault - nor is it necessarily
    // null, because DeviceDiagReader keeps a proven advance reading true for
    // DeviceDiagReader.AliveMemory (60 s) after the last movement (the
    // alive-memory arm of DeviceDiagReader.EvaluateCounterSample, pinned by
    // EvaluateCounterSample_UnchangedShortlyAfterMovement_StaysAdvancing).
    // Either way the wheel is not something this arm can speak for.
    //
    // Measured on the reference PC: one menu open wrote "REPAIR_FINDINGS
    // raw=0 confirmed=0 pending=0" beside "REPAIR_SNAPSHOT pid=0323 ...
    // batt=-2", so the old wording "No problems found" stood directly above a
    // device row reading "Battery unavailable". Both lines were true; only the
    // header's scope was wrong, because "no problems" is a claim about the
    // whole device made by a checker that never read that mouse's battery and
    // never proved its wheel. Naming the two areas the wording does claim
    // keeps the row reassuring where it is entitled to be and silent where it
    // measured nothing.
    //
    // Silence from the rules is not the same as a clean bill of health, so
    // the full sentence is EARNED, not default: it is spoken only when
    // EvidenceComplete holds, i.e. every signal a rule could have fired on was
    // actually resolved, on every device the sweep attempted. Where a signal
    // was not read - or a whole device never came back from the reader - the
    // row says so instead, otherwise a checker that could not read driver
    // attachment or the pointer child, or could not read a device at all,
    // would report that there are no driver or connection problems, which is
    // the same false reassurance, one level in, that narrowing "No problems
    // found" to this scope set out to remove.
    //
    // One gap, one sentence: a device that threw is not a new KIND of
    // ignorance, so it speaks the SAME degraded wording as an unread signal.
    // Ten docs/TEST-PLAN.md rows and docs/ENABLE-DISABLE.md are read off
    // these two literals on hardware, and a third variant would be a silent
    // contract break.
    //
    // attemptedDeviceCount defaults to 0 for callers with no sweep behind
    // them: the list is then taken as the whole sweep, which is the contract
    // this method has always had (see EvidenceComplete).
    //
    // Incomplete evidence only ever softens the ALL-CLEAR. Once there is
    // something to report, what was not measured is no longer the headline:
    // the one- and many-finding arms are unchanged, so a confirmed fault keeps
    // the bare fault voice the rest of the menu is ranked against (the
    // PRECEDENCE note in ConfigFactView).
    internal static string MenuLabel(
        IReadOnlyList<RepairFinding> findings,
        IReadOnlyList<DeviceSnapshot> snapshots,
        int attemptedDeviceCount = 0) =>
        findings.Count switch
        {
            0 => EvidenceComplete(snapshots, attemptedDeviceCount)
                ? "No driver or connection problems found"
                : "No driver or connection problems found - some checks could not run",
            1 => findings[0].Title,
            _ => $"{findings.Count} problems found",
        };

    // Fallback only: what this PID is EXPECTED to ride when nothing is bound.
    // 0323 rides the patched KMDF filter; every other Apple mouse rides the Boot Camp filter.
    internal static string FilterServiceFor(string pid) =>
        DriverHealthChecker.IsV3Pid(pid)
            ? DriverPackageCatalog.PatchedKmdfServiceName
            : DriverPackageCatalog.AppleFilterServiceName;

    // What a repair must act on: the service actually bound on this machine,
    // falling back to the expected one only when nothing filter-like is bound.
    internal static string FilterServiceFor(DeviceSnapshot snapshot) =>
        snapshot.BoundFilterName ?? FilterServiceFor(snapshot.Pid);

    // The filter names a repair may strip: every candidate on the stack except
    // the one that is actually bound and running. Verbatim casing and stack
    // order are preserved because the repair writes these names straight back
    // into a LowerFilters value. Nothing bound means nothing may be removed -
    // the last family filter must always survive.
    internal static string[] StaleFilters(DeviceSnapshot snapshot)
    {
        var bound = snapshot.BoundFilterName;
        if (bound is null)
            return [];

        var candidates = snapshot.FilterCandidates;
        List<string>? stale = null;
        for (int i = 0; i < candidates.Length; i++)
        {
            if (string.Equals(candidates[i], bound, StringComparison.OrdinalIgnoreCase))
                continue;
            (stale ??= new List<string>(candidates.Length - 1)).Add(candidates[i]);
        }

        return stale is null ? [] : [.. stale];
    }

    // The KMDF package ships several build variants under one name stem
    // (MagicMouseDriver, MagicMouseDriver204Scroll, ...). Family membership is a
    // prefix test on the catalog constant: string-only, no registry, no process.
    internal static bool IsKmdfFamily(string? service) =>
        !string.IsNullOrEmpty(service)
        && service.StartsWith(
            DriverPackageCatalog.PatchedKmdfServiceName, StringComparison.OrdinalIgnoreCase);

    internal static bool IsAppleFamily(string? service) =>
        !string.IsNullOrEmpty(service)
        && service.StartsWith(
            DriverPackageCatalog.AppleFilterServiceName, StringComparison.OrdinalIgnoreCase);
}
