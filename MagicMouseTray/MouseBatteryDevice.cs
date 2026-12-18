// IBatteryDevice implementation for Apple Magic Mouse (all generations).
//
// Battery read strategy (read-only HID - the tray never binds or flips filters).
// Never WMI / Hands-Free / iPhone as a mouse percent, on any model.
//
//   0323 / v3: HID Input RID 0x90 on COL02, buf[2]=pct. Never Feature 0x47
//   (live 2026-09-01: Input 0x90 COL02 43%/46%, bytes=[90 04 2E]; Feature 0x90 FAIL.
//   live 2026-09-21: two interfaces, &col01 0x0001/0x0002 with no battery cap and
//   &col02 0xFF00/0x0014 Input 0x90 = 73%, bytes=[90 04 49]).
//
//   v1/v2 (030D / 0269 / 0310) and every trackpad (030E / 0265 / 0324) share ONE entry
//   point, ReadV1V2Feature, which tries BOTH channels on the node it opened (see PROBE,
//   LEARN, RELEARN below) because the channel that answers is NOT the same on every model
//   and the descriptor only suggests which to try first:
//     030D: the unified Generic Device (0x0006) battery-strength (0x0020) FEATURE
//       report, RID 0x47. Measured by this project on its own hardware (97%; again
//       2026-09-21, 91%, bytes=[47 5B]). That mouse enumerates as ONE interface with
//       no &col0x suffix and carries the Feature on the mouse collection itself, which
//       is why nothing about collections can take its percent away - a 030D fact only.
//     0269: its public descriptor declares no Generic Device battery-strength Feature at
//       all, so feature47 on it is a blind try that is expected to fail. The channel it
//       does declare is the second top-level collection - usage page 0xFF00, usage 0x0014,
//       Input RID 0x90, percent byte at buf[2] - the same shape the 0323 uses and which
//       Windows exposes as the &Col02 interface. Source: public HID descriptor dump of a
//       Magic Mouse 2 at
//       https://github.com/svartalf/hid-magicmouse2/blob/master/dumps/debugfs-rdesc.log
//       Numeric facts re-parsed from that byte string only: the repo is kernel-derived,
//       so no prose, code or comments are copied from it (same rule as hid-ids.h).
//       This project has never read a 0269 itself - two testers, independently, reported
//       that Magic Tray finds no battery on the Boot Camp route and does find one on
//       Stock Windows, the second of them 83% (issues #124 and #164, both on 1.1.0, which
//       predates this fix). The descriptor is also why discovery must keep EVERY
//       collection of a mouse as a read candidate: collapse a 0269 onto its pointer
//       collection and neither channel has anywhere to answer from.
//     0310 (Apple Wireless Mouse): never read here, no descriptor ever seen, unknown.
//   BLE v2 is VID 0001004C PID&0269 (#73).
//   Of this family only the 030D has ever been measured here (97%, unified Feature 0x47),
//   so DriverAdvisor keys its battery CLAIM on the PID and not on Kind (#137), and the
//   trackpad prose describes this probe rather than the v3's fixed 0x90 (#134).
//
// PROBE, LEARN, RELEARN (issues #124 / #164 follow-up). The descriptor is no longer allowed
// to VETO a channel, only to order the attempts: ReadV1V2Feature tries the declared channel
// first because it is the cheapest likely hit, then tries the other one anyway. An Apple
// device answering a report it never declared is ordinary behaviour, and this project
// cannot predict per-model channels - the three shapes it knows disagree (030D unified
// Feature on one interface and 0323 Input 0x90 on col02, both measured here; 0269 Input
// 0x90 on col02, from its public descriptor, never read by this project). Apple's driver
// choice changes the shape again (measured on the 0323: filter bound = one unified node
// with no readable battery, filter removed = &col02 appears and reads). So the app stops
// guessing: it probes, logs EVERY attempt with its outcome, remembers the pair that worked
// in config.ini (BatteryChannelMemory, one battery call per poll from then on), and throws
// that memory away after THREE consecutive failed reads of it - which is what makes a Boot
// Camp to Stock driver switch self-healing without the user doing anything. One failed read
// is an idle Bluetooth mouse far more often than it is a driver change, and forgetting on it
// would make an idle mouse thrash learn - forget - relearn every poll. The exception is the
// structural one: when the remembered COLLECTION is no longer among the mouse's interfaces
// the memory is dropped at once, because that is a reshaped device rather than a failed read
// (the battery_channel_<pid> paragraph of docs/ENABLE-DISABLE.md states both rules to the
// user).
//
// LOG VOLUME on the learned path (review nit N4). That read costs exactly ONE HID call and
// writes THREE lines - MOUSE_CHANNEL_TRY, MOUSE_CHANNEL_OK, MOUSE_BATTERY_OK - for an outcome
// identical to the last few thousand. Logger rotates at 1 MB keeping ONE generation
// (Logger.cs:22,51-59) and has no level or dedup of its own, so a steady mouse evicts exactly
// the history a bug reporter needs: the probe walk, the learn, the driver change. So the
// learned path BUFFERS its attempt lines and flushes them only when they differ word-for-word
// from the lines that PID last wrote (BatteryChannelMemory.RepeatsLastLearnedLog). Measured on
// the real Logger: 30 lines over 10 steady polls down to 3.
//
// Word-for-word rather than "same percent", because MOUSE_CHANNEL_OK carries bytes=[...]: a
// report head that moves while the percent holds still prints, and only a genuinely identical
// outcome goes quiet. A FAILING read prints every single time and clears the remembered set,
// so the success after it prints too. The full probe walk (ReadV1V2Feature - unlearned devices
// and the third-strike re-probe) passes NO sink and logs every attempt exactly as before: that
// walk is the diagnosis, it is not repetitive, and nothing about it may be dropped.
//
// A well-formed 0x90 report whose percent byte is 0 now answers -2 where the pre-fix code
// answered -1. That is user-visible: DeviceCapability renders -1 as "No reading" and -2 as
// "Battery unavailable (Windows sends no report)". The device DID answer, so -1 - "nothing
// came back" - is the one claim the tray may not make about it; -2 says what actually
// happened. The case this reaches is the just-charged cable phantom of DeviceRegistry.cs:27-30,
// which answers HidD_GetInputReport with a zero percent byte.
using System.Runtime.InteropServices;
using System.Threading;

namespace MagicMouseTray;

internal sealed class MouseBatteryDevice : IBatteryDevice
{
    internal record struct VidPidEntry(string VidPattern, string PidPattern, string DisplayName, DeviceKind Kind);

    internal static readonly VidPidEntry[] KnownMice =
    [
        // DESIGN: USB HID is VID_05AC&PID_xxxx for every numeric PID already in this table
        // (hid-ids.h: 030D Magic Mouse v1, 030E Magic Trackpad v1). Do not invent BLE 0001004C PIDs.
        new("0001004C", "PID&0323", "Magic Mouse 2024", DeviceKind.MagicMouseV3), // BT v3
        new("VID_05AC",  "PID_0323", "Magic Mouse 2024", DeviceKind.MagicMouseV3), // USB v3
        new("000205AC", "PID&030D", "Magic Mouse v1",   DeviceKind.MagicMouseV1), // BT v1
        new("VID_05AC",  "PID_030D", "Magic Mouse v1",   DeviceKind.MagicMouseV1), // USB v1
        new("000205AC", "PID&0269", "Magic Mouse v2",   DeviceKind.MagicMouseV2), // BT-classic v2
        new("0001004C", "PID&0269", "Magic Mouse v2",   DeviceKind.MagicMouseV2), // BLE v2 (#73)
        // 0310 is the Apple Wireless Mouse: a DIFFERENT, older device from the 030D Magic
        // Mouse v1, and nothing on it has ever been measured here. The Kind stays
        // MagicMouseV1 because Kind carries battery CHEMISTRY in this app -
        // BatteryAlertPolicy.cs:31-33 treats MagicMouseV1 as AA cells ("replace the
        // batteries"), which is right for an AWM, while MagicMouseV2 is told to plug in a
        // Lightning cable (BatteryAlertPolicy.cs:166), which would be a lie here. The
        // never-measured battery CLAIM is applied by PID in DriverAdvisor.OptionsFor via
        // HasMeasuredBattery instead (#137, driver repo #22). DisplayName is the user's
        // truth: this is not a Magic Mouse v1.
        new("000205AC", "PID&0310", "Apple Wireless Mouse", DeviceKind.MagicMouseV1), // BT AWM
        new("VID_05AC",  "PID_0310", "Apple Wireless Mouse", DeviceKind.MagicMouseV1), // USB AWM
        // PIDs below: numeric facts only from hid-ids.h (GPL) — no kernel code/comments copied.
        new("000205AC", "PID&0265", "Magic Trackpad 2",   DeviceKind.MagicTrackpadV2), // BT v2
        new("VID_05AC",  "PID_0265", "Magic Trackpad 2",   DeviceKind.MagicTrackpadV2), // USB v2
        new("000205AC", "PID&030E", "Magic Trackpad",     DeviceKind.MagicTrackpadV1), // BT v1
        new("VID_05AC",  "PID_030E", "Magic Trackpad",     DeviceKind.MagicTrackpadV1), // USB v1
        new("0001004C", "PID&0324", "Magic Trackpad 2024", DeviceKind.MagicTrackpadV3), // BLE v3
        new("VID_05AC",  "PID_0324", "Magic Trackpad 2024", DeviceKind.MagicTrackpadV3), // USB v3
        new("VID_05AC",  "PID_0269", "Magic Mouse v2",     DeviceKind.MagicMouseV2),    // USB v2
    ];

    internal static bool TryKnownMouse(string pid, out string displayName, out DeviceKind kind)
    {
        foreach (var m in KnownMice)
        {
            if (m.PidPattern.EndsWith(pid, StringComparison.OrdinalIgnoreCase))
            {
                displayName = m.DisplayName;
                kind = m.Kind;
                return true;
            }
        }
        displayName = "";
        kind = default;
        return false;
    }


    const ushort UP_VENDOR_BATTERY     = 0xFF00;
    const ushort USG_VENDOR_BATTERY    = 0x0014;
    const ushort UP_GENDEV_BATTERY     = 0x0006;
    const ushort USG_GENDEV_BATTSTRENG = 0x0020;
    internal const byte BatteryReportId = 0x90;
    // Apple firmware reports 1..100; 0 is only ever seen from a dead/phantom interface.
    internal const int MinValidPercent = 1;
    // The report id to try for feature47 when the opened node declares NONE. A declared id is
    // a fact read out of this device; 0x47 is a fallback GUESS - it is the id every Apple
    // device measured by this project has carried (030D live 2026-09-21: 91%, bytes=[47 5B]),
    // which makes it the best blind try and nothing more.
    internal const byte FallbackFeatureReportId = 0x47;

    // Ordered read candidates for ONE physical mouse, primary first. A mouse usually has a
    // single interface, but a v1/v2 can expose several collections (pointer plus vendor) and
    // discovery hands all of them over: nothing in the PATH says which collection carries
    // the battery report, only opening the node and reading its descriptor can (issues #124
    // and #164, two testers whose Magic Mouse v2 reported no battery at all on the Boot
    // Camp route).
    readonly IReadOnlyList<string> _candidates;

    // Index into _candidates of the interface that last produced a real percent. Sticky, so
    // a working mouse is not re-walked on every 30s poll. Only ever written as a whole int
    // by a poll read, so overlapping polls cannot tear it.
    int _preferred;

    public string DeviceName { get; }
    public string Pid { get; }
    public DeviceKind Kind { get; }

    // The HID interface this instance currently reads. Lets discovery tests assert which
    // transport survived de-duplication.
    internal string DevicePath => _candidates[_preferred];

    // Every interface this instance may read, in discovery order, primary first.
    internal IReadOnlyList<string> CandidatePaths => _candidates;

    // Wall-clock budget for ONE candidate read.
    //
    // The read ends in HidD_GetInputReport / HidD_GetFeature, which is synchronous and cannot be
    // cancelled, so "bounded" here means the WALK is bounded: the read runs on a thread of its
    // own, the walk waits this long, and an overrun is abandoned with that thread left parked
    // (InFlightBatteryReads). 1.5 s is chosen against what an honest read costs rather than
    // against a round number: the slowest one this file performs is a v1/v2 node where both
    // channels are tried - TryInput90's three IOCTLs with two 50 ms sleeps between them, then
    // one HidD_GetFeature - so ~100 ms of deliberate sleep plus four IOCTLs, and the live reads
    // recorded in this file's header returned in milliseconds. 1.5 s therefore cannot cut off a
    // mouse that is merely slow to wake, and it is small enough that two of them fit inside the
    // walk budget below, which is what keeps the rotation's bound true.
    internal static readonly TimeSpan CandidateReadBudget = TimeSpan.FromSeconds(1.5);

    // Wall-clock budget for the WHOLE read - the learned-channel call and the candidate walk
    // together - checked BEFORE each candidate is launched and never after. Checking after would
    // be strictly worse: the check that matters is the one that stops the NEXT read, and a
    // candidate launched just under the deadline can still overrun by CandidateReadBudget, so
    // the honest bound is this budget plus at most one per-read overrun.
    //
    //   worst case = WalkBudget + CandidateReadBudget = 3 s + 1.5 s = 4.5 s
    //
    // which is deliberately under AdaptivePoller.DeviceReadTimeout (5 s): the poller's own guard
    // abandons the whole device read and publishes -1, so a walk that outran it would throw away
    // the sentinel it had already measured and park a second worker. MouseBatteryDeviceTests
    // .ReadBudgets_FitInsideThePollersOwnGuard pins that relationship rather than leaving it to
    // whoever edits one of the three numbers next.
    //
    // Two per-read budgets for a whole walk means a single slow interface can spend the lot and
    // the rest of the group waits for the next tick - which rotation makes safe, because the next
    // tick starts the non-preferred part of the walk one position further on.
    internal static readonly TimeSpan WalkBudget = TimeSpan.FromSeconds(3);

    // Whether this read measured NOTHING: every candidate was abandoned at its budget, already
    // parked inside HID, or skipped for being wedged, so the -1 it returned is the absence of a
    // measurement and not a fact about the mouse. AdaptivePoller reads it to keep an unmeasured
    // tick out of its three-strike collapse to -3, which renders as "Battery unavailable (Windows
    // sends no report)" - a claim about Windows that an abandoned read is no evidence for.
    //
    // An instance property, like LastProbe, and sound for the same reason: DeviceRegistry.Discover
    // builds these objects fresh per poll and the poller reads this immediately after the read it
    // belongs to, so it can never carry an earlier cycle's outcome.
    internal bool LastReadMeasuredNothing { get; private set; }

    internal MouseBatteryDevice(string path, string displayName, DeviceKind kind)
        : this(new[] { path }, displayName, kind) { }

    internal MouseBatteryDevice(IReadOnlyList<string> candidatePaths, string displayName, DeviceKind kind)
    {
        _candidates = candidatePaths;
        DeviceName = displayName;
        Kind = kind;
        Pid = DeviceRegistry.ExtractPid(candidatePaths[0]);
    }

    public int GetBatteryPercent() => GetBatteryPercent(CandidateReadBudget, WalkBudget);

    // The read, with its two budgets as parameters rather than as reads of the fields above.
    //
    // Production has exactly one caller and it passes those fields. The parameters exist so the
    // tests can drive a wedge backoff over ten polls, a budget cut and a rotation in
    // milliseconds instead of minutes: at the shipped 1.5 s / 3 s a single one of those cases
    // would hold the `Build and test` check for most of a minute, and a suite that waits out
    // real budgets is a suite that goes flaky the first time CI is busy. Passed down rather than
    // set in a mutable static for the same reason ReadCandidateHook is [ThreadStatic]: nothing
    // one test sets can reach another.
    internal int GetBatteryPercent(TimeSpan perRead, TimeSpan walkBudget)
    {
        // The whole read's wall clock, started here so the learned-channel call and the walk
        // share ONE budget: they are both candidate reads, and a learned read that overruns must
        // not buy the walk behind it a fresh 3 s.
        var clock = System.Diagnostics.Stopwatch.StartNew();
        LastReadMeasuredNothing = false;
        // Advances this PID's backoff clock and drops the state of paths it no longer has. Once
        // per read, before anything consults ShouldSkip.
        WedgeTracker.BeginPoll(Pid, _candidates);

        // A remembered answer is read with exactly ONE battery call: the collection that
        // answered last time, over the channel that answered last time, and no probe walk.
        // This is the maintainer's "once it figures out which way is right, forget about
        // trying the other way".
        var learned = LearnedAnswer;
        bool measuredAnything = false;
        if (learned is { } answer)
        {
            int idx = IndexOfCollection(answer.Collection);
            if (idx < 0)
            {
                // The remembered collection is not among this mouse's interfaces any more. A
                // driver change reshapes them (the 0323 loses &col02 when Apple's filter is
                // bound), so this is a relearn, not an error.
                BatteryChannelMemory.Forget(Pid, answer, "collection_absent");
            }
            else if (WedgeTracker.ShouldSkip(_candidates[idx]))
            {
                // The remembered interface stopped answering and is inside its backoff. Falling
                // through to the walk is the point: the other collections of this mouse are the
                // only thing that can still measure something this tick, and the walk skips this
                // path too, so the skip costs no budget.
                LogWedgeSkip(_candidates[idx]);
            }
            else
            {
                var read = ReadBounded(_candidates[idx], answer, perRead);
                RecordWedgeOutcome(_candidates[idx], read);
                int pct = read.Pct;
                if (pct >= MinValidPercent)
                {
                    _preferred = idx;
                    BatteryChannelMemory.ClearFailedReads(Pid);
                    BatteryWalkMemory.Settle(Pid);
                    return pct;
                }
                // An abandoned read, or no read at all because an earlier one is still parked,
                // skips everything below: the device said nothing, so there is no failed read to
                // count. Spending a three-strike token there would forget a channel that may
                // still work on the evidence of a read that never happened. The walk below is
                // then the only thing that can still measure something, and it shares this
                // read's clock.
                if (read.Measured)
                {
                    measuredAnything = true;
                    // Three consecutive failures before the answer is dropped: one failed read is a
                    // Bluetooth mouse that has gone idle, not a driver change, and forgetting on it
                    // makes an idle mouse thrash learn - forget - relearn every poll. The count is a
                    // near-neighbour of AdaptivePoller's own three-failure collapse to -3 and not the
                    // same test - that one keys on DeviceName and only counts -1, so a -2 resets it
                    // (AdaptivePoller.CollapseFailures) - so do not reason about one from the other.
                    //
                    // The price, paid by exactly the case this is for: strikes one and two return the
                    // sentinel WITHOUT running the probe walk, where the pre-change code re-probed on
                    // the very first failure. So a genuine Boot Camp to Stock switch renders "No
                    // reading" (-1) or "Battery unavailable (Windows sends no report)" (-2) for two
                    // whole poll cycles before the third read probes and relearns - and this path is
                    // never the v3's, so those cycles are DrainRateTracker.FloorNonV3 (30 minutes)
                    // apart at the fastest and CeilingNormal (24h) apart on a healthy battery.
                    // AdaptivePoller's -3 collapse ("Disconnected") does not pile on, because the
                    // third cycle succeeds. Still judged cheaper than an idle mouse rewriting
                    // config.ini every poll: a stale sentinel is recoverable, a thrashing relearn is
                    // not.
                    if (!BatteryChannelMemory.CountFailedRead(Pid))
                        return pct;
                    // Third strike: forget and fall through to the full probe walk on THIS read, so
                    // one poll both notices the change and finds the new channel. The next success
                    // writes the new answer.
                    BatteryChannelMemory.Forget(Pid, answer,
                        pct == -2 ? "answered_unusable" : "read_failed");
                }
            }
        }

        // Read the interface that answered last time first, then the other candidates in
        // discovery order, ROTATED (see BatteryWalkMemory). The first one that yields a real
        // percent becomes the preferred interface for every later poll.
        int preferred = _preferred;
        int tail = _candidates.Count - 1;
        int offset = BatteryWalkMemory.Offset(Pid, tail);
        int best = -1;
        // The candidates this walk never examined, named in the cut line. Null until there is
        // something to name, so the one-candidate common case allocates nothing.
        List<string>? unexamined = null;
        for (int n = 0; n < _candidates.Count; n++)
        {
            int idx = CandidateAt(n, _candidates.Count, preferred, offset);
            string path = _candidates[idx];

            // Checked before the launch, and before the budget, so a wedged path costs this walk
            // nothing at all and the interface behind it is reached in the SAME tick.
            if (WedgeTracker.ShouldSkip(path))
            {
                LogWedgeSkip(path);
                (unexamined ??= new List<string>()).Add(path);
                continue;
            }

            // BEFORE the launch, never after. Everything from here on is unexamined: it is the
            // budget that left it unread, not the device, and the rotation below is what gets a
            // later poll to it.
            if (clock.Elapsed >= walkBudget)
            {
                for (int rest = n; rest < _candidates.Count; rest++)
                    (unexamined ??= new List<string>()).Add(_candidates[CandidateAt(rest, _candidates.Count, preferred, offset)]);
                Logger.Log($"MOUSE_WALK_CUT device={DeviceName} pid={Pid} budget={walkBudget} spent={clock.Elapsed} examined={n} unexamined={string.Join('|', unexamined!)} best={best} (returning the best sentinel actually measured)");
                break;
            }

            var read = ReadBounded(path, null, perRead);
            RecordWedgeOutcome(path, read);
            if (!read.Measured)
            {
                // Abandoned, parked or faulted. Nothing came back, so this candidate was not
                // examined either - and it must not contribute a sentinel.
                (unexamined ??= new List<string>()).Add(path);
                continue;
            }

            measuredAnything = true;
            if (read.Pct >= MinValidPercent)
            {
                if (idx != preferred)
                    Logger.Log($"MOUSE_CANDIDATE_SWITCH device={DeviceName} path={path} (battery answers on this collection)");
                _preferred = idx;
                BatteryWalkMemory.Settle(Pid);
                return read.Pct;
            }
            // No new sentinel may be invented here: AdaptivePoller.ReadingRank, the alert
            // policy and DeviceCapability all key on -1 / -2 / -3. Of the two a read can
            // produce, -2 ("answered but sent no usable battery report") is the more
            // informative, so it is the one that survives the walk.
            if (SentinelRank(read.Pct) > SentinelRank(best)) best = read.Pct;
        }

        // Nothing was read this tick: every candidate was abandoned, parked or skipped. The -1
        // below is the absence of a measurement, and LastReadMeasuredNothing is how the poller
        // is told not to turn a run of them into "Windows sends no report".
        LastReadMeasuredNothing = !measuredAnything;

        // Rotate only when something was left unexamined AND no percent was found: those
        // candidates are reachable by nothing else, and a walk that examined everything would
        // gain nothing from a different order while a settled -2 would lose its stability.
        if (unexamined is not null) BatteryWalkMemory.Advance(Pid, tail);
        return best;
    }

    // The index of the n-th candidate this walk visits: the preferred candidate first, then the
    // others in discovery order, rotated by offset.
    //
    // The preferred candidate keeps the first slot unconditionally - it is the one that answered
    // last time, and the common case has to stay one read. Everything else rotates, because the
    // walk otherwise always cuts at the same place and the tail is never read again.
    internal static int CandidateAt(int n, int count, int preferred, int offset)
    {
        if (n == 0 || count < 2) return preferred;
        int tail = count - 1;
        int k = (n - 1 + offset) % tail;      // rotated position within the non-preferred part
        return k < preferred ? k : k + 1;     // back to an index in discovery order
    }

    // One bounded candidate read.
    //
    // The hook is captured HERE, on the calling thread, and handed over as a closure: it is
    // [ThreadStatic] (see its own note) and the read below runs on a pool worker, where the field
    // is null. Capturing keeps the per-thread isolation the field exists for while letting a
    // test's canned read survive the hop - which is what makes the budget, the rotation and the
    // backoff testable without hardware.
    CandidateRead ReadBounded(string path, BatteryChannelAnswer? learned, TimeSpan budget)
    {
        var hook = ReadCandidateHook;
        Func<int> body = hook is null
            ? () => ReadCandidate(path, learned)
            : () => hook(path, learned);
        return InFlightBatteryReads.Read(DeviceName, path, body, budget);
    }

    // An abandoned read arms the backoff; an answer clears it. A read that was never launched
    // (an earlier one is still parked) is neither: it keeps whatever strikes the path had.
    void RecordWedgeOutcome(string path, CandidateRead read)
    {
        if (read.Outcome == CandidateOutcome.Abandoned) WedgeTracker.RecordAbandoned(Pid, path);
        else if (read.Measured) WedgeTracker.RecordAnswer(path);
    }

    void LogWedgeSkip(string path) =>
        Logger.Log($"MOUSE_WEDGE_SKIP device={DeviceName} path={path} skips_left={WedgeTracker.PollsSkipped(path)} (an earlier read of this interface never answered; nothing measured here)");

    // Same order AdaptivePoller.ReadingRank uses when collapsing a device's collections.
    static int SentinelRank(int pct) => pct == -2 ? 1 : 0;

    // The v3 has a MEASURED fixed channel and takes no part in probing or learning: Input 0x90
    // on col02, Feature measured failing (err 87, 2026-09-01). Nothing may be learned for it
    // and no stored answer may be applied to it, or a hand-edited config.ini could change a
    // read path this project has hardware evidence for.
    bool HasFixedV3Channel =>
        Kind == DeviceKind.MagicMouseV3 || Pid.Equals("0323", StringComparison.OrdinalIgnoreCase);

    BatteryChannelAnswer? LearnedAnswer => HasFixedV3Channel ? null : BatteryChannelMemory.Get(Pid);

    // Which candidate carries the remembered collection. -1 when none does.
    int IndexOfCollection(string token)
    {
        for (int i = 0; i < _candidates.Count; i++)
            if (string.Equals(CollectionToken(_candidates[i]), token, StringComparison.OrdinalIgnoreCase))
                return i;
        return -1;
    }

    // The &col0N fragment of an interface path, lowercased, or "none" when the path carries no
    // &col fragment at all (the 030D shape). Half of a learned answer's key: unlike the full
    // path it survives re-pairing, which re-mints the instance ids, and it never contains the
    // Bluetooth MAC.
    internal static string CollectionToken(string? path)
    {
        if (string.IsNullOrEmpty(path)) return BatteryChannelAnswer.NoCollection;
        int at = path.IndexOf("&col", StringComparison.OrdinalIgnoreCase);
        if (at < 0) return BatteryChannelAnswer.NoCollection;
        int start = at + 4;
        int end = start;
        while (end < path.Length && char.IsAsciiDigit(path[end])) end++;
        if (end == start) return BatteryChannelAnswer.NoCollection;
        return string.Concat("col", path.AsSpan(start, end - start));
    }

    // Test hook - stands in for one candidate read, no live HID call. Null in production.
    // The success branch of the learned read (ClearFailedReads above) is otherwise unreachable
    // off Windows: a real percent needs ReadCandidate to open a HID node through kernel32, and
    // the only kernel-free way into GetBatteryPercent is the hands-free rejection, which always
    // answers -1, so nothing but a failing read could ever be driven through it.
    //
    // [ThreadStatic] because xunit runs test classes in parallel and this suite declares no
    // collection fixture: a sibling class on another thread must never be served the canned read
    // one class installed for itself, however careful that class's try/finally is. Production
    // never assigns this field, so a per-thread slot costs nothing there.
    //
    // The cost of that isolation: a hook does NOT survive a thread hop. It is installed on the
    // thread that assigns it and is null everywhere else. ReadBounded is why a blocking hook can
    // still exercise the budget: it READS this field on the calling thread and hands the value
    // over as a closure, so the per-thread isolation holds and the pool worker still runs the
    // test's canned read. What is still not survivable is a hop BEFORE GetBatteryPercent - a test
    // that drives a read through AdaptivePoller.ReadBatteryGuarded (AdaptivePoller.cs runs it as
    // Task.Run(device.GetBatteryPercent)) finds no hook when ReadBounded looks, silently takes
    // the real HID path, and fails for a reason unrelated to what it set out to test. No test
    // does this today. One that wants to either installs the hook on whatever runs on the far
    // side of that hop, or calls GetBatteryPercent directly and leaves the poller out of it.
    [ThreadStatic]
    internal static Func<string, BatteryChannelAnswer?, int>? ReadCandidateHook;

    // The native read of one candidate. ALWAYS reached through ReadBounded, which is what gives
    // it its wall-clock budget and what substitutes the hook above - nothing calls this directly.
    int ReadCandidate(string path, BatteryChannelAnswer? learned = null)
    {
        if (DeviceRegistry.IsHandsFreeOrIphonePath(path))
        {
            Logger.Log($"MOUSE_REJECT_HANDSFREE device={DeviceName} path={path}");
            return -1;
        }

        using var handle = HidNative.CreateFile(
            path,
            0,  // zero access - avoids err=5 on mouhid-owned interfaces
            HidNative.FILE_SHARE_READ | HidNative.FILE_SHARE_WRITE,
            IntPtr.Zero,
            HidNative.OPEN_EXISTING,
            0,
            IntPtr.Zero);

        if (handle.IsInvalid)
        {
            Logger.Log($"MOUSE_OPEN_FAILED path={path} err={Marshal.GetLastWin32Error()}");
            return -1;
        }

        if (HasFixedV3Channel)
        {
            LogV3ChannelSkipOnce(path);
            return ReadV3Rid90(handle, path);
        }

        return learned is { } answer
            ? ReadLearnedChannel(handle, path, answer)
            : ReadV1V2Feature(handle, path);
    }

    // PIDs whose deliberate one-channel v3 behaviour has already been logged this run.
    static readonly HashSet<string> V3SkipLogged = new(StringComparer.OrdinalIgnoreCase);

    // Every other mouse in this file now tries both channels; the v3 deliberately does not,
    // because Feature was MEASURED failing on it. A silent exception to the file's own rule is
    // exactly what makes a remote debug.log unreadable, so say it - once per run, not once per
    // 30-second poll.
    void LogV3ChannelSkipOnce(string path)
    {
        lock (V3SkipLogged)
        {
            if (!V3SkipLogged.Add(Pid)) return;
        }
        Logger.Log($"MOUSE_CHANNEL_SKIP pid={Pid} col={CollectionToken(path)} channel={BatteryChannelAnswer.Feature47} reason=measured_err87 (v3 reads Input 0x90 on col02 only)");
    }

    // Live 0323: mm-hid-probe got 47% from Input 0x90 buf[2] on COL02.
    // Feature 0x47 is err 87/1 — do not use it, do not fall back to WMI.
    int ReadV3Rid90(Microsoft.Win32.SafeHandles.SafeFileHandle handle, string path)
    {
        // A silent -1 is undiagnosable in a remote reporter's debug.log - it cannot be told
        // apart from "this device exposes no battery". Every -1 below names its own cause.
        if (!HidNative.HidD_GetPreparsedData(handle, out var preparsed))
        {
            Logger.Log($"MOUSE_NO_PREPARSED device={DeviceName} err={Marshal.GetLastWin32Error()} path={path}");
            return -1;
        }
        int inLen = 64;
        try
        {
            var caps = new HidNative.HIDP_CAPS();
            if (HidNative.HidP_GetCaps(preparsed, ref caps) != HidNative.HIDP_STATUS_SUCCESS)
            {
                Logger.Log($"MOUSE_NO_CAPS device={DeviceName} err={Marshal.GetLastWin32Error()} path={path}");
                return -1;
            }
            inLen = Math.Max((int)caps.InputReportByteLength, 64);
        }
        finally
        {
            HidNative.HidD_FreePreparsedData(preparsed);
        }

        var buf = new byte[inLen];

        // The probe's touch evidence is a counter delta, and a delta is only
        // evidence about NOW if the interval it spans is short. This sample is
        // taken immediately BEFORE the request goes out, so the pair the
        // planner judges spans THIS read - the three attempts and their sleeps
        // included - instead of the 5 min .. 24 h gap back to the previous poll
        // cycle, which is what let a mouse last touched hours ago read as "in
        // use right now". The bound and what it costs in detection are recorded
        // at DeviceDiagReader.PairMaxSpan.
        //
        // One reader for both samples: it resolves the bound filter service
        // once, and the pair must come from the same service either way.
        var diag = new FilterDiagReader();
        var diagBefore = diag.Read();

        // The loop records ONE thing: whether the IOCTL ever answered. Every
        // terminal outcome below is then derived from that flag plus the
        // buffer, so a read is classified in exactly one place.
        //
        // It used to be four CaptureProbe calls, one per outcome, each with a
        // hand-written fact - and changing any single one of them was a
        // one-keystroke way to resurrect the restart loop with no test able to
        // see it, because this method needs a live 0323 and unmockable
        // hid.dll/kernel32.dll externs (HidNative.cs:24-25, :51-53) to run at
        // all. What survives that constraint is a single call whose argument is
        // a pure function of facts the loop measured: ZeroReportFact (:555-563)
        // is testable and pinned, and ioctlSucceeded cannot be edited to a
        // literal without also changing the control flow that reads it.
        bool ioctlSucceeded = false;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            Array.Clear(buf, 0, buf.Length);
            buf[0] = BatteryReportId;
            if (HidNative.HidD_GetInputReport(handle, buf, buf.Length))
            {
                ioctlSucceeded = true;
                break;
            }
            if (attempt < 2) Thread.Sleep(50);
        }

        // The correlated probe for this read, captured before anything is
        // logged or returned. The -2 sentinel is left exactly as it was -
        // three of the outcomes below still return it and two other classes
        // emit it for unrelated reasons (KeyboardBatteryDevice's blocked SDP
        // cap, and :793, :820 below), so the fact is carried BESIDE the sentinel
        // and never instead of it. Redefining -2 would silently change the
        // keyboard rule at RepairPlanner.cs:425-427 and the script behind it.
        CaptureProbe(ZeroReportFact(ioctlSucceeded, buf), diag, diagBefore);

        if (!ioctlSucceeded)
        {
            // The IOCTL failed outright after three attempts. Measured live as
            // err=21 (ERROR_NOT_READY) while the device was re-enumerating
            // after a restart, in the same minute that Rid12Count collapsed
            // 2095323 -> 521. Folding that into the zero-report fact would
            // diagnose the truncation defect - whose repair is a device restart
            // - from the evidence of a restart in progress, i.e. a loop.
            //
            // buf is NOT innocent here: the last attempt left the id byte
            // written and everything else zeroed (:437-438), which is
            // byte-for-byte the fingerprint IsBogusZeroReport looks for. The
            // only thing between a re-enumerating mouse and a restart loop is
            // ioctlSucceeded, which is why ZeroReportFact tests it FIRST.
            Logger.Log($"MOUSE_RID90_FAILED device={DeviceName} err={Marshal.GetLastWin32Error()} (not Feature 0x47)");
            return -2;
        }

        var pct = ParseRid90Percent(buf);
        if (pct is >= 0)
        {
            Logger.Log($"MOUSE_BATTERY_OK device={DeviceName} pct={pct}% (Input 0x90 COL02)");
            return pct.Value;
        }

        if (IsBogusZeroReport(buf))
        {
            // THE truncation fingerprint: a well-formed report whose percent
            // byte is 0. The log text below predates the finding that the
            // filter's inbound diversion swallows the percentage on a 1-byte
            // control-channel read, so "no battery report sent yet" is one of
            // two causes now - the other being this defect. Which one it is is
            // not decidable here; it is decided by the planner from the probe's
            // correlation with a live touch stream.
            Logger.Log($"MOUSE_BATTERY_ZERO device={DeviceName} rid=0x{buf[0]:X2} bytes=[{FormatReportHead(buf, 3)}] (no battery report sent yet - idle mouse or a charge-cable phantom; not a real level)");
            return -2;
        }

        // Wrong report id: nothing judgeable came back, so the fact is unknown
        // and NOT false - claiming "a real percent arrived" would be as wrong
        // as claiming the zero.
        Logger.Log($"MOUSE_RID90_BAD device={DeviceName} rid=0x{buf[0]:X2}");
        return -2;
    }

    // The correlated probe for THIS collection's read (Ruling L): a v3 exposes
    // three HID collections under one DeviceName and the poller collapses their
    // readings to one, so the probe has to travel with the reading that wins
    // rather than being published from whichever path happened to run last.
    // AdaptivePoller carries it alongside `best` and publishes only the
    // winner's (AdaptivePoller.cs:140-174).
    //
    // Instances are created fresh per poll by DeviceRegistry.Discover, so this
    // can never hold a reading from an earlier cycle.
    internal BatteryProbe? LastProbe { get; private set; }

    // The after-sample is taken IMMEDIATELY after HidD_GetInputReport returned,
    // in the same code path, because that is the only moment the filter's
    // shared last-inbound slot can still hold the control-channel frame this
    // read caused (BatteryProbe.DiagAfter). before is the pre-read sample from
    // the same reader, so the pair is bounded by the read itself.
    void CaptureProbe(bool? zeroReport, IFilterDiagReader diag, FilterDiagSnapshot? before) =>
        LastProbe = DeviceDiagReader.TakeBatteryProbe(
            zeroReport, diag, before, DateTimeOffset.UtcNow);

    internal static int? ParseRid90Percent(byte[] buf)
    {
        if (buf is null || buf.Length < 3) return null;
        if (buf[0] != BatteryReportId) return null;
        int pct = buf[2];
        // Apple reports 1..100 on these devices. A read that SUCCEEDS and yields exactly 0
        // comes from a dead charge-cable/phantom interface, never from a connected mouse
        // (live: 30 of 63 reads pct=0 on a just-charged Magic Mouse 2024). A failed read
        // must stay a failed read so last-known-good and the poller handle it.
        if (pct is < MinValidPercent or > 100) return null;
        return pct;
    }

    // A well-formed 0x90 report whose percent byte is 0 - rejected, logged distinctly.
    internal static bool IsBogusZeroReport(byte[] buf) =>
        buf is not null && buf.Length >= 3 && buf[0] == BatteryReportId && buf[2] == 0;

    // The fact each terminal outcome of a 0x90 read carries, as a pure
    // function of the two things that decide it: did the IOCTL answer, and what
    // is in the buffer. Every terminal outcome of ReadV3Rid90 is classified
    // through this one call (:194), so the mapping lives in a testable place
    // instead of in four literals at four return paths.
    //   true  - a well-formed report whose percent byte is 0: THE truncation
    //           fingerprint, and the only outcome a consumer may read as one.
    //   false - a real percent arrived.
    //   null  - nothing judgeable came back: a wrong report id, or an IOCTL
    //           that never answered at all.
    //
    // ioctlSucceeded is tested FIRST and short-circuits, because a failed read
    // leaves a buffer that LOOKS like the fingerprint - ReadV3Rid90 zeroes it
    // and writes the report id before every attempt - and because the failure
    // measured here was err=21 on a mouse mid-re-enumeration. Reading that as
    // the truncation defect prescribes a device restart from the evidence of a
    // restart already in progress: the loop FindingGate.cs:8-21 exists to stop.
    internal static bool? ZeroReportFact(bool ioctlSucceeded, byte[] buf)
    {
        if (!ioctlSucceeded)
            return null;                      // the IOCTL never answered
        if (ParseRid90Percent(buf) is >= 0)
            return false;                     // a real percent arrived
        return IsBogusZeroReport(buf) ? true  // well-formed, percent byte 0
                                      : null; // wrong report id: not judgeable
    }

    static string FormatReportHead(byte[] buf, int count)
    {
        int n = Math.Min(buf.Length, count);
        var sb = new System.Text.StringBuilder(n * 3);
        for (int i = 0; i < n; i++)
        {
            if (i > 0) sb.Append(' ');
            sb.Append(buf[i].ToString("X2"));
        }
        return sb.ToString();
    }

    // What the descriptor of ONE opened node says. Copied out of the preparsed data before it
    // is freed: when every channel fails, these numbers ARE the diagnosis of the node that was
    // opened, and nothing else in the log identifies it.
    readonly record struct NodeCaps(
        byte? FeatureBatteryRid,
        bool VendorBatteryInput,
        int FeatureLen,
        ushort UsagePage,
        ushort Usage,
        ushort FeatureValueCaps,
        ushort InputLen);

    // One channel to try on an opened node. Declared records whether this node's own
    // descriptor announced the channel - worth logging on every line, because the point of the
    // probe is that an UNDECLARED channel is attempted anyway and sometimes answers.
    internal readonly record struct ChannelAttempt(string Channel, byte ReportId, bool Declared);

    // Attempt order for a v1/v2 node. BOTH channels are always attempted; the descriptor only
    // decides which goes first. A declared Generic Device battery-strength Feature cap leads
    // because it is the cheapest likely hit (030D), otherwise the vendor Input 0x90 leads
    // (0269, 0323 shape). A descriptor that declares neither is a reason to probe, never a
    // reason to report the device as having no battery - the bug in issues #124 and #164.
    internal static ChannelAttempt[] AttemptOrder(byte? declaredFeatureRid, bool declaredVendorInput)
    {
        var feature = new ChannelAttempt(
            BatteryChannelAnswer.Feature47,
            declaredFeatureRid ?? FallbackFeatureReportId,
            declaredFeatureRid.HasValue);
        var input = new ChannelAttempt(
            BatteryChannelAnswer.Input90, BatteryReportId, declaredVendorInput);
        return declaredFeatureRid.HasValue ? [feature, input] : [input, feature];
    }

    int ReadV1V2Feature(Microsoft.Win32.SafeHandles.SafeFileHandle handle, string path)
    {
        if (!TryInspect(handle, path, out var node)) return -1;

        string col = CollectionToken(path);
        int best = -1;
        foreach (var attempt in AttemptOrder(node.FeatureBatteryRid, node.VendorBatteryInput))
        {
            int pct = RunAttempt(handle, col, attempt, node.FeatureLen);
            if (pct >= MinValidPercent)
            {
                // Figured out: this PID answers on this collection over this channel. From the
                // next poll on it is read with one call and the other channel is not touched
                // again - until it fails, which is what Forget / MOUSE_RELEARN is for.
                BatteryChannelMemory.Learn(Pid, new BatteryChannelAnswer(col, attempt.Channel, attempt.ReportId));
                return pct;
            }
            if (SentinelRank(pct) > SentinelRank(best)) best = pct;
        }

        // Both channels were tried on this node and neither produced a percent. Name the node
        // completely AND name what was attempted: a remote reporter's log has to separate "the
        // wrong collection was opened" from "this device really has no battery report", and
        // since this build no longer trusts the descriptor, "no cap declared" alone would be a
        // claim the app did not observe (issues #124, #164).
        Logger.Log($"MOUSE_NO_BATTERY_CAP device={DeviceName} pid={Pid} col={col} tried={BatteryChannelAnswer.Input90},{BatteryChannelAnswer.Feature47} usage=0x{node.UsagePage:X4}/0x{node.Usage:X4} featcaps={node.FeatureValueCaps} featlen={node.FeatureLen} inlen={node.InputLen} path={path}");
        return best;
    }

    // The remembered channel, and only it. The descriptor is still read here, but it costs no
    // battery call: it sizes the Feature buffer and keeps the declared= field of the log line a
    // fact instead of a guess. Exactly one HidD_GetInputReport / HidD_GetFeature leaves this
    // method, which is the whole point of remembering.
    //
    // One call, three log lines, every poll forever - see LOG VOLUME in this file's header. The
    // attempt lines are buffered and written only when this PID's read says something it did not
    // say last time.
    int ReadLearnedChannel(Microsoft.Win32.SafeHandles.SafeFileHandle handle, string path, BatteryChannelAnswer answer)
    {
        if (!TryInspect(handle, path, out var node))
        {
            // TryInspect named its own cause straight to the log, unbuffered: a node that cannot
            // be inspected is not the steady state this dedup exists for. Drop the remembered
            // set with it, so the read that recovers prints instead of being taken for a repeat
            // of the last good one.
            BatteryChannelMemory.ForgetLearnedLog(Pid);
            return -1;
        }

        var attempt = answer.Channel == BatteryChannelAnswer.Input90
            ? new ChannelAttempt(BatteryChannelAnswer.Input90, answer.ReportId, node.VendorBatteryInput)
            : new ChannelAttempt(BatteryChannelAnswer.Feature47, answer.ReportId, node.FeatureBatteryRid == answer.ReportId);

        // Capacity 3: TRY plus either OK and BATTERY_OK, or one FAIL.
        var buffered = new List<string>(3);
        int pct = RunAttempt(handle, CollectionToken(path), attempt, node.FeatureLen, buffered);

        Flush(LearnedLogLines(Pid, buffered, pct >= MinValidPercent));
        return pct;
    }

    // Which of a learned read's buffered lines actually get written. Pure and internal so a
    // test can reach it: ReadCandidateHook intercepts one frame above ReadLearnedChannel, so
    // nothing routed through that hook can ever reach these branches in place.
    //
    // A failure prints EVERY time - it is the line a reporter and MOUSE_RELEARN are both read
    // off - and it takes the remembered set with it, so the success that follows is not
    // suppressed as a repeat of the last success three strikes ago.
    //
    // A success prints only when this PID's read says something it did not say last time.
    internal static List<string> LearnedLogLines(string pid, List<string> buffered, bool succeeded)
    {
        if (!succeeded)
        {
            BatteryChannelMemory.ForgetLearnedLog(pid);
            return buffered;
        }
        return BatteryChannelMemory.RepeatsLastLearnedLog(pid, buffered) ? new List<string>() : buffered;
    }

    static void Flush(List<string> lines)
    {
        foreach (var line in lines) Logger.Log(line);
    }

    // Reads the opened node's descriptor. False means the node could not be inspected at all,
    // and each such -1 names its own cause: a silent one is undiagnosable in a remote log.
    bool TryInspect(Microsoft.Win32.SafeHandles.SafeFileHandle handle, string path, out NodeCaps node)
    {
        node = default;
        if (!HidNative.HidD_GetPreparsedData(handle, out var preparsed))
        {
            Logger.Log($"MOUSE_NO_PREPARSED device={DeviceName} err={Marshal.GetLastWin32Error()} path={path}");
            return false;
        }

        try
        {
            var caps = new HidNative.HIDP_CAPS();
            if (HidNative.HidP_GetCaps(preparsed, ref caps) != HidNative.HIDP_STATUS_SUCCESS)
            {
                Logger.Log($"MOUSE_NO_CAPS device={DeviceName} err={Marshal.GetLastWin32Error()} path={path}");
                return false;
            }

            byte? featureRid = null;
            if (caps.NumberFeatureValueCaps > 0)
            {
                var fcaps = new HidNative.HIDP_VALUE_CAPS[caps.NumberFeatureValueCaps];
                ushort len = caps.NumberFeatureValueCaps;
                if (HidNative.HidP_GetValueCaps(2, fcaps, ref len, preparsed) == HidNative.HIDP_STATUS_SUCCESS)
                {
                    for (int i = 0; i < len; i++)
                    {
                        if (fcaps[i].UsagePage == UP_GENDEV_BATTERY && fcaps[i].Usage == USG_GENDEV_BATTSTRENG)
                        {
                            featureRid = fcaps[i].ReportID;
                            break;
                        }
                    }
                }
            }

            // The vendor collection: usage page 0xFF00, usage 0x0014, Input RID 0x90. The >= 3
            // guard fits that collection exactly rather than excluding it: InputReportByteLength
            // counts the report-ID byte, so report ID + flags + percent = 3, and buf[2] is the
            // percent. Declaring it only moves Input 0x90 to the front of the attempt order;
            // not declaring it no longer blocks the try.
            bool vendorInput = caps.UsagePage == UP_VENDOR_BATTERY && caps.Usage == USG_VENDOR_BATTERY
                && caps.InputReportByteLength >= 3;

            node = new NodeCaps(
                featureRid, vendorInput, caps.FeatureReportByteLength,
                caps.UsagePage, caps.Usage, caps.NumberFeatureValueCaps, caps.InputReportByteLength);
            return true;
        }
        finally
        {
            HidNative.HidD_FreePreparsedData(preparsed);
        }
    }

    // One channel attempt on an opened node: one TRY line in, one OK or one FAIL line out, so a
    // reporter's debug.log is a complete record of what the device answered.
    //
    // sink is the learned path's dedup buffer: non-null means "collect these lines, the caller
    // decides whether they say anything new". Null - the probe walk - writes straight through,
    // which is why nothing about that walk's logging changed.
    int RunAttempt(Microsoft.Win32.SafeHandles.SafeFileHandle handle, string col, ChannelAttempt attempt, int featureLen, List<string>? sink = null)
    {
        Emit(sink, $"MOUSE_CHANNEL_TRY pid={Pid} col={col} channel={attempt.Channel} rid=0x{attempt.ReportId:X2} declared={(attempt.Declared ? "true" : "false")}");
        return attempt.Channel == BatteryChannelAnswer.Input90
            ? TryInput90(handle, col, attempt, sink)
            : TryFeature(handle, col, attempt, featureLen, sink);
    }

    // The one place that decides between "write it" and "hold it": no caller below composes a
    // line without going through here, so no later line can forget the buffer exists.
    static void Emit(List<string>? sink, string line)
    {
        if (sink is null) Logger.Log(line);
        else sink.Add(line);
    }

    int TryInput90(Microsoft.Win32.SafeHandles.SafeFileHandle handle, string col, ChannelAttempt attempt, List<string>? sink)
    {
        var buf = new byte[64];
        // Three IOCTLs 50ms apart are ONE attempt of this channel: a Bluetooth mouse that has
        // just woken refuses the first call. One outcome line is logged either way.
        for (int n = 0; n < 3; n++)
        {
            Array.Clear(buf, 0, buf.Length);
            buf[0] = attempt.ReportId;
            if (HidNative.HidD_GetInputReport(handle, buf, buf.Length))
            {
                var pct = ParseRid90Percent(buf);
                if (pct is not null)
                {
                    LogChannelOk(col, attempt, pct.Value, buf, 3, sink);
                    return pct.Value;
                }
                LogChannelFail(col, attempt, 0, IsBogusZeroReport(buf) ? "zero_byte" : "out_of_range", buf, 3, sink);
                // The device answered and what it sent was not a usable level.
                return -2;
            }
            if (n < 2) Thread.Sleep(50);
        }
        LogChannelFail(col, attempt, Marshal.GetLastWin32Error(), "call_failed", null, 0, sink);
        return DeclaredFailureSentinel(attempt);
    }

    int TryFeature(Microsoft.Win32.SafeHandles.SafeFileHandle handle, string col, ChannelAttempt attempt, int featureLen, List<string>? sink)
    {
        // Sized from the descriptor when the node declares feature reports at all; 64 is the
        // blind-try buffer for a node that declares none, matching the input path.
        var buf = new byte[featureLen > 0 ? Math.Max(featureLen, 2) : 64];
        buf[0] = attempt.ReportId;
        if (!HidNative.HidD_GetFeature(handle, buf, buf.Length))
        {
            LogChannelFail(col, attempt, Marshal.GetLastWin32Error(), "call_failed", null, 0, sink);
            return DeclaredFailureSentinel(attempt);
        }

        int pct = buf[1];
        if (pct is >= MinValidPercent and <= 100)
        {
            LogChannelOk(col, attempt, pct, buf, 2, sink);
            return pct;
        }
        LogChannelFail(col, attempt, 0, pct == 0 ? "zero_byte" : "out_of_range", buf, 2, sink);
        return -2;
    }

    // A call that FAILS on a channel this node DECLARES is the old MOUSE_UNIFIED_BLOCKED case:
    // the device says it has a battery report and Windows will not hand it over (a bound filter
    // driver eats the IOCTL), which is -2, present but unreadable. A blind try that fails
    // observed nothing at all and may not claim anything, so it stays -1.
    static int DeclaredFailureSentinel(ChannelAttempt attempt) => attempt.Declared ? -2 : -1;

    void LogChannelOk(string col, ChannelAttempt attempt, int pct, byte[] buf, int bytes, List<string>? sink)
    {
        Emit(sink, $"MOUSE_CHANNEL_OK pid={Pid} col={col} channel={attempt.Channel} rid=0x{attempt.ReportId:X2} pct={pct} bytes=[{FormatReportHead(buf, bytes)}]");
        // The success line every existing consumer greps for, in the exact wording
        // DRIVER-MATRIX.md and DriverAdvisor quote: "(split)" for the vendor Input channel,
        // "(unified Feature 0xNN)" for the Generic Device Feature channel.
        string how = attempt.Channel == BatteryChannelAnswer.Input90
            ? "(split)"
            : $"(unified Feature 0x{attempt.ReportId:X2})";
        Emit(sink, $"MOUSE_BATTERY_OK device={DeviceName} pct={pct}% {how}");
    }

    void LogChannelFail(string col, ChannelAttempt attempt, int err, string reason, byte[]? buf, int bytes, List<string>? sink)
    {
        // Bytes only when there ARE bytes: a failed call read nothing, and printing an empty
        // buffer as if it were the device's answer would be a claim it never made.
        string tail = buf is null ? string.Empty : $" bytes=[{FormatReportHead(buf, bytes)}]";
        // Buffered like the rest, but ReadLearnedChannel flushes a failed read unconditionally:
        // this line never goes quiet.
        Emit(sink, $"MOUSE_CHANNEL_FAIL pid={Pid} col={col} channel={attempt.Channel} rid=0x{attempt.ReportId:X2} err={err} reason={reason}{tail}");
    }
}

// Where the candidate walk's rotation lives between polls.
//
// Kept here, beside the learned answer and for the same reason: DeviceRegistry.Discover rebuilds
// every MouseBatteryDevice each cycle, so a rotation held in an instance field would be 0 again
// on every tick and the walk would start at the same place forever. Keyed by PID like the
// channel store, and in memory only - this is scheduling, not a measured fact, and nothing about
// it belongs in config.ini.
//
// THE BOUND it buys. The walk always starts at the preferred candidate - that is the one that
// answered last time, and the common case must stay one read - so only the non-preferred part
// rotates. With C candidates that part holds C-1 of them, the offset advances by one on every
// walk that left a candidate unexamined, and the budgets guarantee at least TWO launches per
// walk (WalkBudget is 2 x CandidateReadBudget, and the check is made before each launch, so one
// overrunning read cannot consume the whole budget). Each non-preferred candidate therefore
// holds the first post-preferred slot at least once every C-1 polls and is examined there unless
// it is inside a wedge backoff:
//
//   every candidate is examined at least once every C-1 polls
//
// For the shapes this app actually sees - a v1/v2 with a pointer and a vendor collection plus a
// USB candidate (C=3), a v3 with its BT and USB col02 (C=2) - that is two polls and one poll.
internal static class BatteryWalkMemory
{
    static readonly object _gate = new();
    static readonly Dictionary<string, int> _offsets = new(StringComparer.OrdinalIgnoreCase);

    // The rotation of this PID's non-preferred candidates, reduced to the tail length. Reduced
    // on read as well as on write because a mouse's candidate count changes between polls when
    // a cable is plugged in or a collection disappears.
    internal static int Offset(string pid, int tail)
    {
        if (tail < 1) return 0;
        lock (_gate) return _offsets.TryGetValue(pid, out int offset) ? offset % tail : 0;
    }

    // The walk left a candidate unexamined - cut by the budget, skipped as wedged, or abandoned.
    // Move on one, so the next poll reaches what this one could not.
    internal static void Advance(string pid, int tail)
    {
        if (tail < 1) return;
        lock (_gate)
        {
            _offsets.TryGetValue(pid, out int offset);
            _offsets[pid] = (offset + 1) % tail;
        }
    }

    // A real percent arrived, so the walk is back to its one-read common case and owes rotation
    // nothing. Dropped rather than zeroed: an entry is only worth keeping while a walk is
    // failing, and this store must not grow for the life of the process.
    internal static void Settle(string pid)
    {
        lock (_gate) _offsets.Remove(pid);
    }
}

// Where a learned answer lives at run time.
//
// It cannot live in a MouseBatteryDevice: DeviceRegistry.Discover rebuilds every device object
// on every poll cycle, so an instance field (the sticky _preferred index) only shortcuts the
// walk WITHIN one read and is gone by the next tick. The answer therefore has to outlive the
// instances, and the process already owns exactly one Config - App.xaml.cs hands it to TrayApp,
// which hands it to AdaptivePoller. Threading that handle down through
// DeviceRegistry.Discover, which builds devices out of paths and has no business knowing about
// user settings, would be the uglier change; instead AdaptivePoller - the owner of both the
// Config and the poll loop the reads happen on - attaches that same instance here as this
// store's persistence sink. Config stays the single writer of config.ini, so no second
// instance can clobber a threshold with a stale snapshot.
//
// Unattached (unit tests, any code path that reads a battery without a poller) every call is a
// no-op and the reader simply probes, which is the correct degraded behaviour.
internal static class BatteryChannelMemory
{
    static Config? _sink;

    internal static void Attach(Config? config) => Volatile.Write(ref _sink, config);

    internal static BatteryChannelAnswer? Get(string pid) => Volatile.Read(ref _sink)?.GetBatteryChannel(pid);

    // Config only reports true when the stored answer actually changed, so a device that keeps
    // answering the same way writes config.ini once and logs once - not every 30 seconds.
    internal static void Learn(string pid, BatteryChannelAnswer answer)
    {
        if (Volatile.Read(ref _sink) is not { } config) return;
        if (config.SetBatteryChannel(pid, answer))
            Logger.Log($"MOUSE_CHANNEL_LEARNED pid={pid} col={answer.Collection} channel={answer.Channel} rid=0x{answer.ReportId:X2}");
    }

    // Three consecutive failures before a learned answer is dropped. AdaptivePoller.cs:156-165
    // happens to use three as well, but it is NOT the same test - it keys on DeviceName, counts
    // only -1 (a -2 resets it) and lives on the poller - so the two must not be changed as a
    // pair or reasoned about as one.
    internal const int ForgetAfterFailures = 3;

    // The streak lives beside the learned answer and not on a MouseBatteryDevice for the same
    // reason the answer does: DeviceRegistry.Discover rebuilds every device object each poll,
    // so an instance counter would read 1 forever and nothing would ever be forgotten. Keyed
    // the way Config._batteryChannel is (Config.cs:117) - DeviceRegistry.ExtractPid takes the
    // PID off whichever path discovery ordered first, and the USB and Bluetooth path forms
    // disagree on case. The read-modify-write needs the lock Config uses for _batteryChannel; a
    // Volatile read would not make it atomic.
    //
    // A strike is counted by the learned read's CALL SITE, and only when that read actually
    // MEASURED a failure. An abandoned read - the native call overran
    // MouseBatteryDevice.CandidateReadBudget and was left parked on its own thread - counts nothing:
    // its result is discarded wherever it eventually lands, and a read that never completed is
    // no evidence that the remembered channel stopped working. Before the walk was bounded the
    // abandoned task still ran to completion through this store and spent a strike nobody
    // watched, which is how three strikes could land inside two polls.
    static readonly object _failGate = new();
    static readonly Dictionary<string, int> _failedReads = new(StringComparer.OrdinalIgnoreCase);

    // Records ONE failed read of this PID's remembered channel; true means the caller must now
    // forget it. The count resets as it reports the limit, so the answer that replaces this one
    // starts with its own three strikes instead of inheriting a full count.
    internal static bool CountFailedRead(string pid)
    {
        lock (_failGate)
        {
            _failedReads.TryGetValue(pid, out int fails);
            if (++fails < ForgetAfterFailures)
            {
                _failedReads[pid] = fails;
                return false;
            }
            // Remove rather than zero: an entry is only worth keeping while a streak is running.
            //
            // LIMITATION, known and accepted, and now a narrow one: an entry is cleared on the
            // third strike (here), on a successful learned read (ClearFailedReads), in Forget,
            // and by the poller (AdaptivePoller.cs:202) for every product id discovery returned
            // last cycle and not this one. That last clear is what covers the unpaired mouse and
            // the pulled cable, which used to carry a partial streak into their own reconnect.
            // What survives is "Show in Magic Tray" unticked: the poller records a skipped
            // device into seenThisCycle BEFORE it skips it (AdaptivePoller.cs:145-147), so the
            // cycle counts it as seen and it never reaches the omitted-names set that clears.
            // A PID that fails once or twice and is then unticked keeps its partial streak for
            // the life of the process, and on being reticked its learned answer can be dropped
            // on the first or second failure instead of the third - the old one-strike
            // behaviour. This store cannot close that itself: it is called from reads and cannot
            // tell "did not fail" from "was not asked". The mis-firing direction is forgetting
            // too early, never too late, so the worst case is one extra probe walk - the same
            // cost the pre-change code paid on every first failure.
            _failedReads.Remove(pid);
            return true;
        }
    }

    // Consecutive, not cumulative: one good read drops the streak. A mouse that misses a read
    // every few hours must never accumulate its way to a relearn while the channel still works.
    internal static void ClearFailedReads(string pid)
    {
        lock (_failGate) _failedReads.Remove(pid);
    }

    // What the learned-path read of this PID last WROTE to the log, in order. Keyed by PID for
    // the same reason the answer and the strike count are: DeviceRegistry.Discover rebuilds
    // every MouseBatteryDevice each poll, so an instance field would have nothing to compare
    // against by the next tick. Guarded the way MouseBatteryDevice.V3SkipLogged is, and for the
    // same reason: the poll thread is the writer.
    //
    // Being process-wide and keyed on product id, an entry OUTLIVES the device disappearing, the
    // same way a failure streak does. A mouse unplugged and replugged inside one session whose
    // learned read then produces a byte-identical line set gets no MOUSE_CHANNEL_* line for the
    // reconnect, so the log does not mark the gap. Accepted, not overlooked: the percent itself
    // still reaches debug.log on every cycle through TrayApp's TRAY_UPDATE line, so nothing is
    // lost, only the restatement of a channel that did not change. Forget and ForgetLearnedLog
    // clear the entry whenever the ANSWER changes, which is the case this comparand exists for.
    static readonly object _learnedLogGate = new();
    static readonly Dictionary<string, List<string>> _lastLearnedLog = new(StringComparer.OrdinalIgnoreCase);

    // True when these lines repeat, word for word and in order, what this PID's learned read
    // last wrote - the caller then writes nothing at all. False takes ownership of the list as
    // the new comparand, so the caller must not reuse it afterwards.
    //
    // Word-for-word and not "same percent", because MOUSE_CHANNEL_OK carries bytes=[...]: a
    // report head that moves while the percent holds still prints, and only a genuinely
    // identical outcome goes quiet. A changed declared= or col= prints for the same reason.
    internal static bool RepeatsLastLearnedLog(string pid, List<string> lines)
    {
        lock (_learnedLogGate)
        {
            if (_lastLearnedLog.TryGetValue(pid, out var last) && last.Count == lines.Count)
            {
                bool same = true;
                for (int i = 0; i < last.Count; i++)
                {
                    if (!string.Equals(last[i], lines[i], StringComparison.Ordinal))
                    {
                        same = false;
                        break;
                    }
                }
                if (same) return true;
            }
            _lastLearnedLog[pid] = lines;
            return false;
        }
    }

    // Drops the comparand, so this PID's next learned read prints whatever it finds. Called on
    // every failed learned read, on a node that could not be inspected, and from Forget: the
    // first read of a REPLACEMENT answer has to appear under its MOUSE_RELEARN even when the
    // relearned channel and percent happen to match the answer that was dropped.
    internal static void ForgetLearnedLog(string pid)
    {
        lock (_learnedLogGate) _lastLearnedLog.Remove(pid);
    }

    // The remembered answer stopped working. Drop it and log what it was and why: the caller
    // re-probes on the same read and the next success stores the new answer, so a driver switch
    // shows up in the log as relearn then learn.
    internal static void Forget(string pid, BatteryChannelAnswer was, string reason)
    {
        // The expected answer is passed so a read abandoned by ReadBatteryGuarded cannot, on
        // finally arriving, delete an answer that was learned after it started. That refusal is
        // why the clear runs FIRST and the line is written only when it took: a MOUSE_RELEARN
        // over an answer still sitting in config.ini, with no val=cleared and no probe walk under
        // it, reads as a driver switch that never happened. The refusal gets no token of its own
        // because every MOUSE_* token is a documented contract (README.md, docs/DRIVER-MATRIX.md,
        // docs/ENABLE-DISABLE.md) and a late read losing a race is not an event a reporter needs
        // named. Unattached - no sink, so nothing was ever stored - is the same non-event.
        if (Volatile.Read(ref _sink)?.ClearBatteryChannel(pid, was) == true)
            Logger.Log($"MOUSE_RELEARN pid={pid} was={was.Collection}:{was.Channel} reason={reason}");
        // The strikes were counted against the answer being dropped, so they go with it: a
        // structural forget must not hand inherited strikes to the answer that replaces it.
        ClearFailedReads(pid);
        // And the log memory goes with it too, or the first read of the relearned answer is
        // mistaken for a repeat of the one that just failed.
        ForgetLearnedLog(pid);
    }
}
