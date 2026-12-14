// SPDX-License-Identifier: MIT
namespace MagicMouseTray;

// Polls all discovered Apple HID battery devices at adaptive intervals driven by
// DrainRateTracker. Records each reading into DrainRateTracker so subsequent
// intervals reflect the observed drain rate.
//
// BatteryChanged is raised from a thread-pool thread — callers must marshal
// to the UI thread before touching WPF/NotifyIcon objects (done in TrayApp).
//
// A v3 Magic Mouse that cannot expose Input 0x90 on COL02 returns pct=-2.
// Never Feature 0x47, never WMI Hands-Free. The tray never flips LowerFilters.
internal sealed class AdaptivePoller : IDisposable
{
    // Fired once per discovered device per poll cycle.
    // percent sentinel values: -1=not found/disconnected, -2=present but unreadable, -3=battery unavailable.
    internal event Action<int, string, DeviceKind, string>? BatteryChanged;

    // Last computed interval — readable by TrayApp for tooltip.
    internal TimeSpan LastInterval { get; private set; } = TimeSpan.FromMinutes(5);

    readonly Config _config;
    CancellationTokenSource _cts = new();
    Task? _pollTask;
    readonly Dictionary<string, int> _consecutiveFailures = new();
    readonly Dictionary<string, (DeviceKind Kind, string Pid)> _lastSeen = new(StringComparer.OrdinalIgnoreCase);


    // Per-device read budget. A synchronous HID IOCTL (HidD_GetFeature / HidD_GetInputReport)
    // can block indefinitely on a wedged device, and before this guard one stuck device froze
    // the whole poll loop so POLL_SCHEDULED never fired and no battery ever reached the tray.
    static readonly TimeSpan DeviceReadTimeout = TimeSpan.FromSeconds(5);
    // Cheap HID name-set probe while waiting a long battery interval (24h when
    // pct is above the attention floor). Pairing 030D during that wait must not
    // wait until the next battery cycle to appear.
    internal static readonly TimeSpan DeviceSetProbeInterval = TimeSpan.FromSeconds(15);


    internal AdaptivePoller(Config config)
    {
        _config = config;
        // The learned battery channel per PID is persisted in config.ini, but the objects that
        // read batteries (MouseBatteryDevice) are rebuilt by DeviceRegistry.Discover on every
        // cycle and never see a Config. This is the one place that owns both the process's
        // single Config instance and the thread the reads happen on, so it is where the
        // reader's learned-answer store is pointed at that instance. Config remains the only
        // writer of the file - nothing here loads a second copy.
        BatteryChannelMemory.Attach(config);
    }

    // Reads one device's battery with a hard timeout and exception guard so a single slow or
    // throwing device can't stall the poll loop. On timeout/throw the device is logged (so the
    // culprit is identifiable) and treated as unreadable (-1), matching the disconnected sentinel.
    static int ReadBatteryGuarded(IBatteryDevice device, TimeSpan timeout)
    {
        try
        {
            var read = Task.Run(device.GetBatteryPercent);
            if (read.Wait(timeout))
                return read.Result;

            Logger.Log($"POLL_DEVICE_TIMEOUT device={device.DeviceName} after={timeout} (read abandoned, treated as -1)");
            return -1;
        }
        catch (Exception ex)
        {
            Logger.Log($"POLL_DEVICE_ERROR device={device.DeviceName} err={ex.GetBaseException().Message}");
            return -1;
        }
    }

    // Ranks a battery reading when collapsing a device's multiple HID collections to one:
    // a real percentage (0-100) beats -2 (present but unreadable) beats -1 (not found).
    static int ReadingRank(int pct) => pct >= 0 ? pct + 2 : (pct == -2 ? 1 : 0);

    // True when the Discover DeviceName set differs (order and duplicates ignored).
    internal static bool DeviceSetChanged(IEnumerable<string> oldNames, IEnumerable<string> newNames)
    {
        var oldSet = new HashSet<string>(oldNames, StringComparer.OrdinalIgnoreCase);
        var newSet = new HashSet<string>(newNames, StringComparer.OrdinalIgnoreCase);
        return !oldSet.SetEquals(newSet);
    }

    // Disabled PIDs stay discovered (row + checkbox) but are not HID-read,
    // drain-tracked, or BatteryChanged — including Discover-omit pct=-1.
    internal static bool ShouldSkipPid(Config config, string pid) =>
        !config.IsDeviceEnabled(pid);



    // Task.Run, not a bare call. A bare call runs PollLoop on the CALLER's thread up to its
    // first await, and an await resumes on SynchronizationContext.Current when one exists
    // rather than on the thread pool - Task.Yield() POSTS its continuation to it. Start() is
    // reached from TrayApp's constructor inside App.OnStartup, which WPF raises from a
    // Dispatcher.BeginInvoke callback inside the dispatcher frame, where that context is a
    // DispatcherSynchronizationContext. A bare call therefore ran every cycle on the user
    // interface thread, including ReadBatteryGuarded's blocking Wait - up to DeviceReadTimeout
    // per device - raised BatteryChanged there against the contract at the top of this file,
    // and made Dispose's _pollTask.Wait a self-deadlock: the continuation it waits for needs
    // the very thread it is blocking, so the wait could only ever run out. Inside Task.Run the
    // current context is null, so the loop and every resumption after it stay on the pool.
    internal void Start() => _pollTask = StartLoop(_cts.Token);

    // Cancels the current wait and polls immediately. Safe to call from any thread.
    internal void RefreshNow()
    {
        var old = Interlocked.Exchange(ref _cts, new CancellationTokenSource());
        old.Cancel();
        old.Dispose();
        _pollTask = StartLoop(_cts.Token);
    }

    // The token is read once, here, rather than inside the lambda: _cts is replaced by
    // RefreshNow, and a lambda that re-read the field could start a loop on a token that is
    // already a later refresh's.
    Task StartLoop(CancellationToken ct) => Task.Run(() => PollLoop(ct));

    public void Dispose()
    {
        _cts.Cancel();
        // Both outcomes are reported. Wait(TimeSpan) throws only when the loop faulted or was
        // cancelled; a wait that simply runs out returns false and used to be discarded, which
        // is the one case where the tray exits with the loop still inside a blocking HID read -
        // a poll loop that stopped polling with nothing in the log to say so.
        try
        {
            if (_pollTask is not null && !_pollTask.Wait(TimeSpan.FromSeconds(5)))
                Logger.Log("POLL_DISPOSE_WAIT_TIMEOUT after=5s (loop still running at shutdown)");
        }
        catch (Exception ex)
        {
            var root = ex.GetBaseException();
            Logger.Log($"POLL_DISPOSE_WAIT_FAILED type={root.GetType().Name} err={root.Message}");
        }
        _cts.Dispose();
    }

    async Task PollLoop(CancellationToken ct)
    {
        // Start() and RefreshNow() both enter this through Task.Run, so this body and every
        // resumption after an await are already on a thread-pool thread with no
        // SynchronizationContext to capture. That is what honours the "BatteryChanged is raised
        // from a thread-pool thread" contract and keeps tray startup off device I/O; nothing
        // here may be made to run synchronously on the caller again.
        while (!ct.IsCancellationRequested)
        {
            // Default to the last good interval so a faulted cycle still re-polls instead of
            // spinning. The whole cycle body is guarded: PollLoop is an unobserved Task, so any
            // throw here (Discover, a device read, or the BatteryChanged dispatch) would otherwise
            // fault it silently and stop polling forever — the keyboard-never-surfaces stall.
            var interval = LastInterval;
            try
            {
                var devices = DeviceRegistry.Discover(_config.EnableThirdParty);

                int lowestPct = -1;
                string lowestDevice = string.Empty;
                string lowestPid = string.Empty;
                var seenThisCycle = new Dictionary<string, (DeviceKind Kind, string Pid)>(
                    StringComparer.OrdinalIgnoreCase);

                if (devices.Count > 0)
                {
                    // One physical device can expose several HID collections (the v3 Magic Mouse
                    // surfaces a unified path, Col01 pointer, and Col02 vendor battery — all the same
                    // DisplayName). Discover returns one device per path, so raising BatteryChanged
                    // per path lets a non-battery collection's -1/-2 clobber the good Col02 reading
                    // (last write wins in TrayApp's per-name dictionary). Collapse to the best read
                    // per device name: a real percentage beats -2 (present, unreadable) beats -1.
                    foreach (var group in devices.GroupBy(d => d.DeviceName, StringComparer.OrdinalIgnoreCase))
                    {
                        var kind = group.First().Kind;
                        var pid = group.First().Pid;
                        seenThisCycle[group.Key] = (kind, pid);
                        if (ShouldSkipPid(_config, pid))
                            continue;

                        int best = -1;

                        // The probe travels WITH the reading that won rather
                        // than beside it: the number the tray publishes and the
                        // fact the planner judges have to come from the same
                        // HID collection, and carrying it here makes that true
                        // by construction instead of by trusting the shape of
                        // the group.
                        //
                        // Today the group is a single device, so nothing here
                        // can mis-pair: DeviceRegistry.TryClassify rejects
                        // every v3 path that is not the battery collection
                        // (DeviceRegistry.cs:121-122, so COL01 is never a
                        // device at all), Discover then keeps one device per
                        // PID (:46-50), and each DeviceName in KnownMice maps
                        // to exactly one PID. A reading of -1 additionally
                        // never carries a probe: every -1 return in
                        // MouseBatteryDevice is upstream of its CaptureProbe.
                        BatteryProbe? bestProbe = null;
                        foreach (var device in group)
                        {
                            int pct = ReadBatteryGuarded(device, DeviceReadTimeout);
                            if (ReadingRank(pct) <= ReadingRank(best))
                                continue;

                            best = pct;
                            bestProbe = (device as MouseBatteryDevice)?.LastProbe;
                        }

                        // Publish only the survivor. A group with no v3 probe at
                        // all publishes nothing, which leaves the snapshot's
                        // field null - no evidence, and no evidence raises
                        // nothing.
                        if (bestProbe is not null)
                            DeviceDiagReader.PublishBatteryProbe(pid, bestProbe);

                        if (best == -1)
                        {
                            _consecutiveFailures.TryGetValue(group.Key, out int fails);
                            _consecutiveFailures[group.Key] = ++fails;
                            if (fails >= 3) best = -3;
                        }
                        else
                        {
                            _consecutiveFailures[group.Key] = 0;
                        }

                        BatteryChanged?.Invoke(best, group.Key, kind, pid);

                        if (best >= 0)
                        {
                            // Record into drain tracker (skip -2 and -1 failures)
                            DrainRateTracker.Record(group.Key, best);

                            if (lowestPct < 0 || best < lowestPct)
                            {
                                lowestPct = best;
                                lowestDevice = group.Key;
                                lowestPid = pid;
                            }
                        }
                    }
                }

                // Discover only returns currently connected HID. A name seen last poll and
                // missing now is a disconnect: fire pct=-1 so TrayApp Evaluate can open AA
                // death or CloseModal the v3 USB-C alert while other devices remain.
                foreach (var name in BatteryAlertPolicy.NamesOmittedFromDiscover(
                             _lastSeen.Keys, seenThisCycle.Keys))
                {
                    if (!_lastSeen.TryGetValue(name, out var meta)) continue;
                    _consecutiveFailures.Remove(name);
                    // A device that stopped being discovered cannot "fail" a read, so its
                    // partial learned-channel streak must not survive to be spent on its
                    // reconnect - MouseBatteryDevice's LIMITATION note names this as the
                    // poller's job, because only a cycle knows what discovery returned.
                    //
                    // NOT covered, and no seam is invented to pretend otherwise: reaching it
                    // needs DeviceRegistry.Discover to return a live HID node on one cycle and
                    // not the next, and neither exists on the host this suite runs on. Deleting
                    // it leaves the suite green and costs a reconnecting device its clean slate:
                    // inherited strikes plus one fresh failure drop a channel that still works.
                    BatteryChannelMemory.ClearFailedReads(meta.Pid);
                    if (ShouldSkipPid(_config, meta.Pid)) continue;
                    BatteryChanged?.Invoke(-1, name, meta.Kind, meta.Pid);
                }
                _lastSeen.Clear();
                foreach (var kv in seenThisCycle)
                    _lastSeen[kv.Key] = kv.Value;

                if (devices.Count == 0)
                    BatteryChanged?.Invoke(-1, string.Empty, DeviceKind.MagicMouseV1, string.Empty);

                // Interval driven by the lowest readable device.
                var lowestIsV3 = devices.FirstOrDefault(d => d.DeviceName == lowestDevice)
                                         ?.Kind == DeviceKind.MagicMouseV3;
                interval = DrainRateTracker.GetNextInterval(
                    lowestDevice, lowestPct, _config.GetThreshold(lowestPid), lowestIsV3);
                LastInterval = interval;

                Logger.Log($"POLL_SCHEDULED devices={devices.Count} lowest_pct={lowestPct} next_in={interval}");
            }
            catch (Exception ex)
            {
                var root = ex.GetBaseException();
                Logger.Log($"POLL_CYCLE_ERROR type={root.GetType().Name} err={root.Message}");
            }

            try { await WaitForNextCycle(interval, ct); }
            catch (TaskCanceledException) { break; }
        }
    }

    // Delay the battery interval in ≤15s slices. If Discover names differ from
    // the last full poll, return immediately so PollLoop runs a full cycle.
    async Task WaitForNextCycle(TimeSpan interval, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + interval;
        while (!ct.IsCancellationRequested)
        {
            var remaining = deadline - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero)
                return;

            var slice = remaining < DeviceSetProbeInterval ? remaining : DeviceSetProbeInterval;
            await Task.Delay(slice, ct);

            if (DateTime.UtcNow >= deadline)
                return;

            try
            {
                var probe = DeviceRegistry.Discover(_config.EnableThirdParty);
                var names = new string[probe.Count];
                for (int i = 0; i < probe.Count; i++)
                    names[i] = probe[i].DeviceName;
                if (DeviceSetChanged(_lastSeen.Keys, names))
                {
                    Logger.Log($"POLL_DEVICE_SET_CHANGED last={_lastSeen.Count} now={names.Length} breaking wait");
                    return;
                }
            }
            catch (Exception ex)
            {
                var root = ex.GetBaseException();
                Logger.Log($"POLL_DEVICE_SET_PROBE_ERROR type={root.GetType().Name} err={root.Message}");
            }
        }
    }
}
