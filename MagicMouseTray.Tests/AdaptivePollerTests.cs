// SPDX-License-Identifier: MIT
using MagicMouseTray;
using Xunit;

namespace MagicMouseTray.Tests;

public class AdaptivePollerTests : IDisposable
{
    readonly string _dir;
    readonly string _path;

    public AdaptivePollerTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "mm-tray-poll-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _path = Path.Combine(_dir, "config.ini");
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); }
        catch { }
    }

    [Fact]
    public void DeviceSetChanged_TrueWhen030DAppears()
    {
        var before = new[] { "Magic Keyboard" };
        var after = new[] { "Magic Keyboard", "Magic Mouse v1" };
        Assert.True(AdaptivePoller.DeviceSetChanged(before, after));
    }

    [Fact]
    public void DeviceSetChanged_FalseWhenSameNames()
    {
        var names = new[] { "Magic Keyboard", "Magic Mouse v1" };
        Assert.False(AdaptivePoller.DeviceSetChanged(names, names));
        Assert.False(AdaptivePoller.DeviceSetChanged(names, ["Magic Mouse v1", "Magic Keyboard"]));
    }

    [Fact]
    public void DeviceSetChanged_TrueWhenNameDisappears()
    {
        Assert.True(AdaptivePoller.DeviceSetChanged(
            ["Magic Keyboard", "Magic Mouse v1"],
            ["Magic Keyboard"]));
    }

    // The three-strike collapse, and the thing it may not do.
    //
    // -3 is rendered to the user as "Battery unavailable (Windows sends no report)"
    // (DeviceCapability.BatteryLabel and DeviceCapability's fact line). That is a claim about
    // what Windows did - and a tick whose every candidate read was abandoned at its budget, or
    // never launched because an earlier one is still parked inside a HID call, measured nothing
    // at all. Three of those in a row used to mint that claim out of three non-observations.
    //
    // So an unmeasured tick neither advances the streak nor resets it. The user is told "No
    // reading" (-1), which is exactly what happened.
    [Fact]
    public void CollapseFailures_UnmeasuredTicks_NeverBecomeBatteryUnavailable()
    {
        var failures = new Dictionary<string, int>();

        for (int tick = 0; tick < 10; tick++)
            Assert.Equal(-1, AdaptivePoller.CollapseFailures(failures, "Magic Mouse v2", -1, measured: false));

        // Nothing was counted, so a device that was never read is not one tick closer to being
        // called unavailable either.
        Assert.False(failures.ContainsKey("Magic Mouse v2"));
    }

    // The behaviour that must survive: three MEASURED no-readings in a row are still the
    // disconnected-device collapse this poller has always had.
    [Fact]
    public void CollapseFailures_ThreeMeasuredFailures_StillCollapseToMinusThree()
    {
        var failures = new Dictionary<string, int>();

        Assert.Equal(-1, AdaptivePoller.CollapseFailures(failures, "Magic Mouse v1", -1, measured: true));
        Assert.Equal(-1, AdaptivePoller.CollapseFailures(failures, "Magic Mouse v1", -1, measured: true));
        Assert.Equal(-3, AdaptivePoller.CollapseFailures(failures, "Magic Mouse v1", -1, measured: true));

        // A -2 is an answer, so it resets the streak - unchanged, and not the same test as
        // BatteryChannelMemory's three-strike forget.
        Assert.Equal(-2, AdaptivePoller.CollapseFailures(failures, "Magic Mouse v1", -2, measured: true));
        Assert.Equal(-1, AdaptivePoller.CollapseFailures(failures, "Magic Mouse v1", -1, measured: true));

        // And a real percentage clears it outright.
        Assert.Equal(73, AdaptivePoller.CollapseFailures(failures, "Magic Mouse v1", 73, measured: true));
        Assert.Equal(0, failures["Magic Mouse v1"]);
    }

    // An unmeasured tick in the MIDDLE of a run of measured failures holds the count where it
    // was: it is not a failure and it is not a success. Without the hold, a mouse whose reads
    // are being abandoned reaches "battery unavailable" on evidence that only ever amounted to
    // two measured failures.
    [Fact]
    public void CollapseFailures_AnUnmeasuredTick_HoldsTheStreakWhereItWas()
    {
        var failures = new Dictionary<string, int>();

        Assert.Equal(-1, AdaptivePoller.CollapseFailures(failures, "Magic Trackpad 2", -1, measured: true));
        Assert.Equal(-1, AdaptivePoller.CollapseFailures(failures, "Magic Trackpad 2", -1, measured: true));
        Assert.Equal(2, failures["Magic Trackpad 2"]);

        Assert.Equal(-1, AdaptivePoller.CollapseFailures(failures, "Magic Trackpad 2", -1, measured: false));
        Assert.Equal(2, failures["Magic Trackpad 2"]);

        // The next tick that actually measures a failure is the third one, and it collapses.
        Assert.Equal(-3, AdaptivePoller.CollapseFailures(failures, "Magic Trackpad 2", -1, measured: true));
    }

    [Fact]
    public void DeviceSetProbeInterval_Is15Seconds()
    {
        Assert.Equal(TimeSpan.FromSeconds(15), AdaptivePoller.DeviceSetProbeInterval);
    }

    [Fact]
    public void ShouldSkipPid_Disabled030d_NotOthers()
    {
        var cfg = Config.Load(_path);
        Assert.False(AdaptivePoller.ShouldSkipPid(cfg, "030d"));
        Assert.False(AdaptivePoller.ShouldSkipPid(cfg, "0323"));

        cfg.SetDeviceEnabled("030d", false);

        Assert.True(AdaptivePoller.ShouldSkipPid(cfg, "030d"));
        Assert.False(AdaptivePoller.ShouldSkipPid(cfg, "0323"));

        int hidReads = 0;
        foreach (var pid in new[] { "030d", "0323" })
        {
            if (AdaptivePoller.ShouldSkipPid(cfg, pid)) continue;
            hidReads++;
        }
        Assert.Equal(1, hidReads);
    }

    [Fact]
    public void ShouldSkipPid_DiscoverOmit_Disabled030d()
    {
        var cfg = Config.Load(_path);
        cfg.SetDeviceEnabled("030d", false);

        var omitted = BatteryAlertPolicy.NamesOmittedFromDiscover(
            ["Magic Mouse v1", "Magic Keyboard"],
            ["Magic Keyboard"]);
        Assert.Equal(new[] { "Magic Mouse v1" }, omitted);

        bool raiseOmit = false;
        foreach (var name in omitted)
        {
            var pid = name == "Magic Mouse v1" ? "030d" : "0239";
            if (AdaptivePoller.ShouldSkipPid(cfg, pid)) continue;
            raiseOmit = true;
        }
        Assert.False(raiseOmit);
    }

    [Fact]
    public void ShouldSkipPid_Reenable_AllowsRead()
    {
        var cfg = Config.Load(_path);
        cfg.SetDeviceEnabled("030d", false);
        Assert.True(AdaptivePoller.ShouldSkipPid(cfg, "030d"));
        cfg.SetDeviceEnabled("030d", true);
        Assert.False(AdaptivePoller.ShouldSkipPid(cfg, "030d"));
    }

    // Start() and RefreshNow() used to call PollLoop directly. A bare call runs the loop body
    // on the CALLER's thread up to its first await and then resumes it on
    // SynchronizationContext.Current, and in the tray that caller is the WPF dispatcher
    // thread: every cycle ran on the user interface thread, including the blocking per-device
    // read, and Dispose's _pollTask.Wait could only ever run out, because the continuation it
    // waits for needs the thread it is blocking.
    //
    // A context that accepts posts and never runs them is that thread as seen from inside such
    // a wait. The loop must not hand it anything: inside Task.Run the current context is null,
    // so nothing is ever posted back to the caller. It must be a SUBCLASS of
    // SynchronizationContext - Task.Yield() posts only to a derived type, so the base class
    // would silently behave like no context at all and prove nothing.
    [Fact]
    public void Start_UnderACapturingSynchronizationContext_PostsNothingBackToTheCaller()
    {
        var prior = SynchronizationContext.Current;
        var blocked = new BlockedSynchronizationContext();
        SynchronizationContext.SetSynchronizationContext(blocked);
        try
        {
            var poller = new AdaptivePoller(Config.Load(_path));
            poller.Start();
            poller.RefreshNow();
            poller.Dispose();

            Assert.Equal(0, blocked.Posts);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(prior);
        }
    }

    sealed class BlockedSynchronizationContext : SynchronizationContext
    {
        int _posts;

        internal int Posts => Volatile.Read(ref _posts);

        public override void Post(SendOrPostCallback d, object? state) =>
            Interlocked.Increment(ref _posts);

        public override void Send(SendOrPostCallback d, object? state) =>
            Interlocked.Increment(ref _posts);
    }
}
