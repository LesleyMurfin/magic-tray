// SPDX-License-Identifier: MIT
namespace MagicMouseTray;

// Per-interface memory of reads that never answered, so the battery walk stops paying for a
// wedged interface on every poll.
//
// An abandoned read is not a free failure. Nothing can cancel a blocking HID IOCTL, so the
// abandoned call keeps the thread it was launched on until the driver releases it - on a
// permanently wedged interface, never (InFlightBatteryReads). Without this memory the walk would come back
// to that interface every tick: the in-flight registry would refuse the relaunch while the first
// call is parked, but the moment it ever returns the next tick parks another one, and the walk
// would spend its budget reaching an interface that has not answered in hours instead of the
// ones behind it.
//
// Backoff, not blacklist. A wedged interface is routinely one that was asleep or mid-reconnect,
// so a permanent skip would make a reboot the only way to read it again. The window grows with
// each consecutive outage - 1, 2, 4, then BackoffCeilingPolls polls - and stops growing there, so
// a permanently wedged path is still retried once every BackoffCeilingPolls + 1 polls for the
// life of the process. At DrainRateTracker's 30-minute floor for a device with no reading that is
// one retry - and so at most one newly parked thread - every 4.5 hours, which is the residual
// this cannot close: ending it needs a cancellable read, which the synchronous HID IOCTL does not
// offer.
//
// Keyed by device path, because that is what a wedge belongs to. Static for the same reason
// BatteryChannelMemory is: DeviceRegistry.Discover rebuilds every MouseBatteryDevice each poll,
// so an instance field would start every tick empty and skip nothing.
internal static class WedgeTracker
{
    // The longest backoff, in polls. Reached after four consecutive outages (1, 2, 4, 8) and
    // never exceeded, which is what makes "always retried eventually" true rather than hopeful.
    internal const int BackoffCeilingPolls = 8;

    sealed class PathState
    {
        internal string Pid = string.Empty;
        // Consecutive outages, capped where the backoff stops growing.
        internal int Outages;
        // The last poll of this PID that this path is skipped on. Inclusive: the abandon that
        // armed it also covers the poll it happened on, so a path cannot be relaunched later in
        // the same walk.
        internal long SkipThroughPoll;
    }

    static readonly object _gate = new();
    static readonly Dictionary<string, PathState> _paths = new(StringComparer.OrdinalIgnoreCase);
    // Poll counter per PID, not one global counter: two devices polled in the same cycle would
    // otherwise advance each other's backoff clock and halve the window for both.
    static readonly Dictionary<string, long> _polls = new(StringComparer.OrdinalIgnoreCase);
    static readonly List<string> _dropped = new();

    // One call per read of one device, at the top of its walk. Advances that PID's backoff clock
    // and drops the state of any path this device no longer has: discovery re-derives paths every
    // cycle and a USB-C reconnect re-mints them, so without the prune this grows for the life of
    // the process - and a path that comes back is a different physical state that has not earned
    // a skip.
    internal static void BeginPoll(string pid, IReadOnlyList<string> livePaths)
    {
        lock (_gate)
        {
            _polls.TryGetValue(pid, out long poll);
            _polls[pid] = poll + 1;

            if (_paths.Count == 0) return;
            _dropped.Clear();
            foreach (var entry in _paths)
            {
                if (!entry.Value.Pid.Equals(pid, StringComparison.OrdinalIgnoreCase)) continue;
                bool live = false;
                for (int i = 0; i < livePaths.Count; i++)
                {
                    if (!livePaths[i].Equals(entry.Key, StringComparison.OrdinalIgnoreCase)) continue;
                    live = true;
                    break;
                }
                if (!live) _dropped.Add(entry.Key);
            }
            foreach (var path in _dropped)
                _paths.Remove(path);
        }
    }

    // A read of this path was abandoned at its budget. Recorded by the walk itself, because a
    // tracker only the tests fill never skips anything in production.
    internal static void RecordAbandoned(string pid, string path)
    {
        lock (_gate)
        {
            if (!_paths.TryGetValue(path, out var state))
                _paths[path] = state = new PathState { Pid = pid };
            state.Pid = pid;
            // Capped where the window stops growing, so the shift below cannot overflow however
            // long a path stays wedged.
            if (state.Outages < 4) state.Outages++;
            _polls.TryGetValue(pid, out long poll);
            state.SkipThroughPoll = poll + Backoff(state.Outages);
        }
    }

    // The interface answered, whatever it did before: the outages count CONSECUTIVE abandons, so
    // one answer clears them and the path owes the full count again. Otherwise an interface that
    // times out once a week accumulates its way to an eight-poll skip while it is working.
    internal static void RecordAnswer(string path)
    {
        lock (_gate) _paths.Remove(path);
    }

    // True while this path is inside its backoff window. No BeginPoll is needed first: the window
    // is armed by the abandon itself, so the rest of the same walk already avoids the path.
    internal static bool ShouldSkip(string path)
    {
        lock (_gate)
        {
            if (!_paths.TryGetValue(path, out var state)) return false;
            _polls.TryGetValue(state.Pid, out long poll);
            return poll <= state.SkipThroughPoll;
        }
    }

    // How many more polls this path stays skipped, for the log line that says so. 0 = not skipped.
    internal static int PollsSkipped(string path)
    {
        lock (_gate)
        {
            if (!_paths.TryGetValue(path, out var state)) return 0;
            _polls.TryGetValue(state.Pid, out long poll);
            long left = state.SkipThroughPoll - poll + 1;
            return left > 0 ? (int)left : 0;
        }
    }

    // 1, 2, 4, then the ceiling. Doubling rather than a fixed window because the first abandon is
    // far more often an asleep Bluetooth mouse than a wedged driver, and the cheap retry is the
    // one that belongs soon.
    static int Backoff(int outages) =>
        outages >= 4 ? BackoffCeilingPolls : 1 << (outages - 1);
}
