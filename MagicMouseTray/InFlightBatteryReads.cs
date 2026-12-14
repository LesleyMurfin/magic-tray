// SPDX-License-Identifier: MIT
using System.Diagnostics;

namespace MagicMouseTray;

// How one bounded candidate read ended. The distinction the sentinels cannot carry: -1 and -2
// are things the DEVICE said, and three of the four outcomes below are things the device never
// got the chance to say.
internal enum CandidateOutcome
{
    // The read completed. Pct is what the device answered - a percentage or a sentinel - and it
    // is the only outcome that is evidence of anything.
    Answered,
    // The read overran its budget and was abandoned. The native call is still running on a
    // parked thread and may still answer, to nobody. NOTHING was measured.
    Abandoned,
    // No read was launched at all: an earlier read of this path is still inside HID.
    AlreadyRunning,
    // The read threw. Nothing was measured either.
    Faulted,
}

// One candidate read's outcome, what it answered, and what it cost. Took is what the walk's
// wall-clock budget is spent against.
internal readonly record struct CandidateRead(int Pct, CandidateOutcome Outcome, TimeSpan Took)
{
    // True only when the device actually answered. Every caller that is about to make a claim
    // about the device - a sentinel, a failure strike, a collapse to "battery unavailable" -
    // must ask this first: an abandoned read measured nothing, which is neither "the mouse is
    // absent" nor "the mouse answered".
    internal bool Measured => Outcome == CandidateOutcome.Answered;
}

// The parked-read registry for the battery walk, keyed by HID interface path.
//
// MouseBatteryDevice.ReadCandidate ends in HidD_GetInputReport / HidD_GetFeature: a synchronous,
// uncancellable native call that a wedged interface never returns from. The only honest way to
// bound it is to run it on another thread, wait the budget and ABANDON it - that thread stays
// parked until the driver releases it, which on a permanently wedged interface is never. That is
// the cost, it is paid knowingly, and this type exists to pay it at most once per path: without
// the registry every poll would launch a fresh read of the same wedged path and leak one more
// thread, forever.
//
// A DEDICATED background thread, not Task.Run. The thread pool is the wrong place to park a call
// that may never return: the pool is also what runs AdaptivePoller's poll loop, its per-device
// guard and every continuation the tray marshals, and the pool only injects replacement workers
// at about one or two a second. Two wedged interfaces on a two-core machine are enough for the
// NEXT read's body never to be scheduled at all before its own budget runs out - which does not
// just slow the tray down, it makes a read that was never attempted indistinguishable from one
// the device refused. A parked dedicated thread costs its stack and nothing else, so it is
// bounded in the one resource that cannot starve anything. The stack reserve is cut to 256 KB
// because the body is one P/Invoke, and the thread is a background thread so a parked read can
// never hold the process open at tray shutdown.
//
// Static, for the same reason BatteryChannelMemory is: DeviceRegistry.Discover rebuilds every
// MouseBatteryDevice on every poll cycle, so a registry held in an instance field would be empty
// again by the next tick and would never see the read it is supposed to remember. Keyed by path
// rather than by device, because a wedge belongs to one HID interface and the other collections
// of the same mouse are exactly what the walk is trying to reach.
//
// What this does NOT do: repair the HID failure, cancel the native call, or free the worker. It
// bounds outstanding work per path, not across an unbounded sequence of different paths.
// WedgeTracker is what stops the same path being retried every tick.
internal static class InFlightBatteryReads
{
    static readonly object _gate = new();
    static readonly Dictionary<string, Task<int>> _pending = new(StringComparer.OrdinalIgnoreCase);
    // Scratch for the reap, refilled rather than reallocated; only ever touched under _gate.
    static readonly List<string> _completed = new();

    // Runs one candidate read with a wall-clock budget.
    //
    // body is a delegate rather than the device method because MouseBatteryDevice.ReadCandidateHook
    // is [ThreadStatic]: the caller captures the hook on ITS thread and hands the closure over, so
    // a test's canned read survives the hop onto the pool worker. Nothing else about the hook's
    // isolation changes.
    internal static CandidateRead Read(string deviceName, string path, Func<int> body, TimeSpan budget)
    {
        Task<int> read;
        lock (_gate)
        {
            // Reap only COMPLETED tasks. A path that discovery has stopped returning, or whose
            // backoff has elapsed, must never evict a task that is still inside HID - that is
            // precisely the entry that stops a second worker being parked on it.
            ReapCompleted();
            if (_pending.ContainsKey(path))
            {
                // Logged outside the lock would need a flag and a second branch; this line is
                // written at most once per path per poll and Logger has its own lock.
                Logger.Log($"MOUSE_READ_PENDING device={deviceName} path={path} (an earlier read is still inside HID; nothing launched, nothing measured)");
                return new CandidateRead(-1, CandidateOutcome.AlreadyRunning, TimeSpan.Zero);
            }

            read = Launch(body);
            _pending[path] = read;
        }

        long started = Stopwatch.GetTimestamp();
        try
        {
            if (read.Wait(budget))
            {
                lock (_gate) _pending.Remove(path);
                return new CandidateRead(read.Result, CandidateOutcome.Answered, Stopwatch.GetElapsedTime(started));
            }
        }
        catch (Exception ex)
        {
            // Wait throws only once the task is faulted or cancelled, so the exception is already
            // observed here and the entry is finished with.
            lock (_gate) _pending.Remove(path);
            Logger.Log($"MOUSE_READ_FAILED device={deviceName} path={path} err={ex.GetBaseException().Message} (nothing measured)");
            return new CandidateRead(-1, CandidateOutcome.Faulted, Stopwatch.GetElapsedTime(started));
        }

        // Overran the budget. The entry STAYS so no second read of this path is launched, and a
        // fault that arrives after the tray has stopped polling is observed here rather than
        // reaching the finalizer. The continuation touches no state and publishes no result: a
        // percentage that arrives after it was abandoned is not this tick's reading.
        _ = read.ContinueWith(
            completed => { _ = completed.Exception; },
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
        // Its own token, because this is not a failed read and must never be read as one: the
        // device was not asked and did not refuse. A reporter grepping MOUSE_CHANNEL_FAIL must
        // not find this, and nothing downstream may turn it into a claim about the device.
        Logger.Log($"MOUSE_READ_ABANDONED device={deviceName} path={path} after={budget} (read still inside HID, thread parked; nothing measured - not an absent device, not an answer)");
        return new CandidateRead(-1, CandidateOutcome.Abandoned, Stopwatch.GetElapsedTime(started));
    }

    // One read, on a thread of its own. See the type comment for why this is not Task.Run.
    //
    // RunContinuationsAsynchronously so the fault-observing continuation above can never run on
    // the read's own thread - that thread may be the one still inside HID.
    static Task<int> Launch(Func<int> body)
    {
        var done = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(
            () =>
            {
                try { done.SetResult(body()); }
                catch (Exception ex) { done.SetException(ex); }
            },
            maxStackSize: 256 * 1024)
        {
            IsBackground = true,
            Name = "mt-battery-read",
        };
        thread.Start();
        return done.Task;
    }

    // True while a read of this path is still parked. Test-visible so the "no second read" rule
    // is assertable without timing.
    internal static bool IsPending(string path)
    {
        lock (_gate)
        {
            ReapCompleted();
            return _pending.ContainsKey(path);
        }
    }

    static void ReapCompleted()
    {
        if (_pending.Count == 0) return;
        _completed.Clear();
        foreach (var entry in _pending)
        {
            if (!entry.Value.IsCompleted) continue;
            // Observe a late fault; never publish a late percentage as a fresh reading.
            _ = entry.Value.Exception;
            _completed.Add(entry.Key);
        }
        foreach (var path in _completed)
            _pending.Remove(path);
    }
}
