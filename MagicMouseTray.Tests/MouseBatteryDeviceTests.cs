// SPDX-License-Identifier: MIT
using MagicMouseTray;
using Xunit;

namespace MagicMouseTray.Tests;

public class MouseBatteryDeviceTests
{
    [Fact]
    public void ParseRid90Percent_UsesBuf2_MatchesLiveHidProbe()
    {
        Assert.Equal(47, MouseBatteryDevice.ParseRid90Percent([0x90, 0x00, 47]));
        Assert.Equal(47, MouseBatteryDevice.ParseRid90Percent([0x90, 0x00, 47, 0x00, 0x00]));
        Assert.Equal(46, MouseBatteryDevice.ParseRid90Percent([0x90, 0x04, 0x2E])); // live mm-hid-probe
        Assert.Equal(43, MouseBatteryDevice.ParseRid90Percent([0x90, 0x04, 43]));   // live debug.log
        Assert.Null(MouseBatteryDevice.ParseRid90Percent([0x47, 60]));             // Feature 0x47 is not the mouse path
        Assert.Null(MouseBatteryDevice.ParseRid90Percent([0x90, 0x00]));
        Assert.Null(MouseBatteryDevice.ParseRid90Percent([0x90, 0x00, 101]));
        Assert.Null(MouseBatteryDevice.ParseRid90Percent([0x12, 0x00, 47]));
    }

    [Theory]
    [InlineData(@"\\?\bthhfenum#{0000111e-...}#7&iphone&hands-free")]
    [InlineData(@"\\?\BTHHFENUM\Dev_AABBCCDDEEFF")]
    [InlineData(@"\\?\hid#handsfree#1")]
    [InlineData(@"\\?\hid#vid_05ac&pid_12a8#iphone")]
    public void HandsFreeOrIphone_IsRejected(string path)
    {
        Assert.True(DeviceRegistry.IsHandsFreeOrIphonePath(path));
        Assert.Empty(DeviceRegistry.DiscoverFromPaths([path]));
    }

    [Fact]
    public void V3_OnlyCol02_IsBatteryCollection()
    {
        const string col02 = @"\\?\hid#vid_004c&pid_0323&col02#7&abc&0000#{4d1e55b2}";
        const string col01 = @"\\?\hid#vid_004c&pid_0323&col01#7&abc&0000#{4d1e55b2}";
        const string btCol02 = @"\\?\hid#{00001124-...}_vid&0001004c_pid&0323&col02#9&x";

        Assert.True(DeviceRegistry.Is0323BatteryCollectionPath(col02));
        Assert.True(DeviceRegistry.Is0323BatteryCollectionPath(btCol02));
        Assert.False(DeviceRegistry.Is0323BatteryCollectionPath(col01));
        Assert.False(DeviceRegistry.IsHandsFreeOrIphonePath(col02));
    }

    [Fact]
    public void Discover_0323_SkipsCol01AndHandsFree()
    {
        var paths = new[]
        {
            @"\\?\hid#vid_004c&pid_0323&col01#7&ptr#{4d1e55b2}",
            @"\\?\bthhfenum#iphone-hands-free",
            @"\\?\hid#{00001124-0000-1000-8000-00805f9b34fb}_vid&0001004c_pid&0323&col02#9&batt",
        };
        var found = DeviceRegistry.DiscoverFromPaths(paths);
        Assert.Single(found);
        Assert.Equal(DeviceKind.MagicMouseV3, found[0].Kind);
        Assert.Equal("0323", found[0].Pid);
        Assert.Equal("Magic Mouse 2024", found[0].DeviceName);
    }

    [Theory]
    [InlineData(@"\\?\hid#{00001124-0000-1000-8000-00805f9b34fb}_vid&000205ac_pid&0269#9&classic")]
    [InlineData(@"\\?\hid#{00001124-0000-1000-8000-00805f9b34fb}_vid&0001004c_pid&0269#9&ble")]
    [InlineData(@"\\?\hid#vid_05ac&pid_0269#7&usb")]
    public void Discover_0269_IsMagicMouseV2_NotHandsFree(string path)
    {
        Assert.False(DeviceRegistry.IsHandsFreeOrIphonePath(path));
        var found = DeviceRegistry.DiscoverFromPaths(
            [path, @"\\?\bthhfenum#iphone-hands-free"]);
        Assert.Single(found);
        Assert.Equal(DeviceKind.MagicMouseV2, found[0].Kind);
        Assert.Equal("0269", found[0].Pid);
        Assert.Equal("Magic Mouse v2", found[0].DeviceName);
    }

    // 0310 is the Apple Wireless Mouse, NOT a Magic Mouse v1, and it has never
    // been paired to this project. Two things must therefore hold at once
    // (#137): the name the user reads is the real device, and the DeviceKind
    // stays MagicMouseV1 - not because the app thinks it is a v1, but because
    // Kind carries battery CHEMISTRY here (BatteryAlertPolicy treats
    // MagicMouseV1 as AA cells, which an Apple Wireless Mouse has, while
    // MagicMouseV2 is told to plug in a Lightning cable it does not have).
    [Theory]
    [InlineData(@"\\?\hid#{00001124-0000-1000-8000-00805f9b34fb}_vid&000205ac_pid&0310#9&bt")]
    [InlineData(@"\\?\hid#vid_05ac&pid_0310#7&usb")]
    public void Discover_0310_IsAppleWirelessMouse(string path)
    {
        var found = DeviceRegistry.DiscoverFromPaths([path]);
        Assert.Single(found);
        Assert.Equal(DeviceKind.MagicMouseV1, found[0].Kind);
        Assert.Equal("0310", found[0].Pid);
        Assert.Equal("Apple Wireless Mouse", found[0].DeviceName);

        // And the 030D measurement may not ride along on that shared kind: the
        // battery claim is keyed on the PID, so a 0310 discovered exactly as
        // the app discovers it predicts NOTHING about its battery.
        Assert.False(DriverAdvisor.HasMeasuredBattery(found[0].Pid));
        foreach (var option in DriverAdvisor.OptionsFor(found[0].Kind, found[0].Pid))
        {
            Assert.Equal(CapabilityExpectation.Unknown, option.Battery);
            Assert.DoesNotContain("measured on a paired", option.Why);
            Assert.DoesNotContain("0x47", option.Why);
        }
    }

    [Theory]
    [InlineData(@"\\?\hid#{00001124-0000-1000-8000-00805f9b34fb}_vid&000205ac_pid&030d#9&bt")]
    [InlineData(@"\\?\hid#vid_05ac&pid_030d#7&usb")]
    public void Discover_030D_IsMagicMouseV1(string path)
    {
        var found = DeviceRegistry.DiscoverFromPaths([path]);
        Assert.Single(found);
        Assert.Equal(DeviceKind.MagicMouseV1, found[0].Kind);
        Assert.Equal("030d", found[0].Pid);
        Assert.Equal("Magic Mouse v1", found[0].DeviceName);
    }

    [Theory]
    [InlineData(@"\\?\hid#{00001124-0000-1000-8000-00805f9b34fb}_vid&000205ac_pid&030e#9&bt")]
    [InlineData(@"\\?\hid#vid_05ac&pid_030e#7&usb")]
    public void Discover_030E_IsMagicTrackpadV1(string path)
    {
        var found = DeviceRegistry.DiscoverFromPaths([path]);
        Assert.Single(found);
        Assert.Equal(DeviceKind.MagicTrackpadV1, found[0].Kind);
        Assert.Equal("030e", found[0].Pid);
        Assert.Equal("Magic Trackpad", found[0].DeviceName);
    }

    [Fact]
    public void EveryKnownMousePid_HasUsbVid05acRow()
    {
        var pids = MouseBatteryDevice.KnownMice
            .Select(m => m.PidPattern[^4..].ToUpperInvariant())
            .Distinct()
            .OrderBy(p => p)
            .ToList();
        var usb = MouseBatteryDevice.KnownMice
            .Where(m => m.VidPattern.Equals("VID_05AC", StringComparison.OrdinalIgnoreCase))
            .Select(m => m.PidPattern[^4..].ToUpperInvariant())
            .Distinct()
            .OrderBy(p => p)
            .ToList();
        Assert.Equal(pids, usb);
    }

    [Fact]
    public void Logitech_StaysGated_UnlessThirdPartyEnabled()
    {
        const string path = @"\\?\hid#vid_046d&pid_b023#7&direct";
        Assert.Empty(DeviceRegistry.DiscoverFromPaths([path]));
        var on = DeviceRegistry.DiscoverFromPaths([path], enableThirdParty: true);
        Assert.Single(on);
        Assert.Equal(DeviceKind.LogitechMouse, on[0].Kind);
    }

    [Theory]
    [InlineData("030e", "Magic Trackpad", DeviceKind.MagicTrackpadV1)]
    [InlineData("0265", "Magic Trackpad 2", DeviceKind.MagicTrackpadV2)]
    [InlineData("0324", "Magic Trackpad 2024", DeviceKind.MagicTrackpadV3)]
    public void TryKnownMouse_TrackpadPids(string pid, string expectedName, DeviceKind expectedKind)
    {
        Assert.True(MouseBatteryDevice.TryKnownMouse(pid, out var name, out var kind));
        Assert.Equal(expectedName, name);
        Assert.Equal(expectedKind, kind);
    }

    // Live 2026-09-07: 30 of 63 reads on a just-charged Magic Mouse 2024 came back pct=0
    // from the lingering charge-cable interface. 0 is not a level Apple firmware reports.
    [Fact]
    public void ParseRid90Percent_RejectsZero_ButKeepsLiveValues()
    {
        Assert.Null(MouseBatteryDevice.ParseRid90Percent([0x90, 0x04, 0x00]));
        Assert.Null(MouseBatteryDevice.ParseRid90Percent([0x90, 0x00, 0x00]));
        Assert.True(MouseBatteryDevice.IsBogusZeroReport([0x90, 0x04, 0x00]));
        Assert.False(MouseBatteryDevice.IsBogusZeroReport([0x90, 0x04, 0x2E]));
        Assert.False(MouseBatteryDevice.IsBogusZeroReport([0x47, 0x00, 0x00])); // wrong report id
        Assert.Equal(46, MouseBatteryDevice.ParseRid90Percent([0x90, 0x04, 0x2E])); // live mm-hid-probe
        Assert.Equal(1, MouseBatteryDevice.ParseRid90Percent([0x90, 0x04, 0x01]));
        Assert.Equal(100, MouseBatteryDevice.ParseRid90Percent([0x90, 0x04, 100]));
    }

    // Live BT stack for the 0323 (all CM_PROB_OK).
    const string Bt0323Col01 =
        @"\\?\hid#{00001124-0000-1000-8000-00805f9b34fb}_vid&0001004c_pid&0323&col01#a&31e5d054&2a&0000";
    const string Bt0323Col02 =
        @"\\?\hid#{00001124-0000-1000-8000-00805f9b34fb}_vid&0001004c_pid&0323&col02#a&31e5d054&2a&0001";
    const string BtEnum0323 =
        @"\\?\bthenum#{00001124-0000-1000-8000-00805f9b34fb}_vid&0001004c_pid&0323#9&73b8b28&0&d0c050cc8c4d_c00000000";

    // Charge-cable leftovers after a USB-C charge (all CM_PROB_PHANTOM, all still readable).
    const string Phantom0323Col01 = @"\\?\hid#vid_05ac&pid_0323&mi_01&col01#a&16288706&0&0000";
    const string Phantom0323Col02 = @"\\?\hid#vid_05ac&pid_0323&mi_01&col02#a&16288706&0&0001";
    const string Phantom0323Col03 = @"\\?\hid#vid_05ac&pid_0323&mi_01&col03#a&16288706&0&0002";
    const string Phantom0323Mi00  = @"\\?\usb#vid_05ac&pid_0323&mi_00#9&80f490&1&0000";
    const string Phantom0323Root  = @"\\?\usb#vid_05ac&pid_0323#j84hj804ysb000053a";

    // Regression: the phantom USB col02 also passes the col02 battery gate, so the tray
    // listed Magic Mouse 2024 twice and read a false 0% off the dead cable interface.
    //
    // One device still leaves discovery and Bluetooth is still what it reads first. The phantom
    // is now ranked behind it rather than dropped, and the false 0% cannot come back from there:
    // a phantom answers [90 xx 00], ParseRid90Percent rejects a zero percent byte, so the most
    // it can ever contribute is -2 - which loses to any real percentage the Bluetooth side has.
    [Fact]
    public void Discover_0323_PhantomUsbCol02_IsRankedBehindBluetooth()
    {
        var paths = new[]
        {
            Phantom0323Col01, Phantom0323Col02, Phantom0323Col03, Phantom0323Mi00, Phantom0323Root,
            BtEnum0323, Bt0323Col01, Bt0323Col02,
        };
        var found = DeviceRegistry.DiscoverFromPaths(paths);
        Assert.Single(found);
        Assert.Equal("Magic Mouse 2024", found[0].DeviceName);
        Assert.Equal(DeviceKind.MagicMouseV3, found[0].Kind);
        Assert.Equal("0323", found[0].Pid);
        var mouse = Assert.IsType<MouseBatteryDevice>(found[0]);
        Assert.Equal(Bt0323Col02, mouse.DevicePath);
        Assert.Equal(new[] { Bt0323Col02, Phantom0323Col02 }, mouse.CandidatePaths);
    }

    // Enumeration order must not decide the winner.
    [Fact]
    public void Discover_0323_BluetoothWins_RegardlessOfPathOrder()
    {
        var found = DeviceRegistry.DiscoverFromPaths([Bt0323Col02, Phantom0323Col02]);
        Assert.Single(found);
        Assert.Equal(Bt0323Col02, Assert.IsType<MouseBatteryDevice>(found[0]).DevicePath);
    }

    // A genuinely cabled Magic Mouse has no BT interface and must still report battery.
    [Fact]
    public void Discover_0323_UsbOnly_IsStillDiscovered()
    {
        var found = DeviceRegistry.DiscoverFromPaths([Phantom0323Col02]);
        Assert.Single(found);
        Assert.Equal(DeviceKind.MagicMouseV3, found[0].Kind);
        Assert.Equal(Phantom0323Col02, Assert.IsType<MouseBatteryDevice>(found[0]).DevicePath);
    }

    // Two BT collections that both pass the battery gate still yield one physical device.
    [Fact]
    public void Discover_SamePid_NeverListedTwice()
    {
        var found = DeviceRegistry.DiscoverFromPaths(
        [
            Bt0323Col02,
            @"\\?\hid#{00001124-0000-1000-8000-00805f9b34fb}_vid&0001004c_pid&0323&col02#a&31e5d054&2a&0009",
        ]);
        Assert.Single(found);
        Assert.Equal(Bt0323Col02, Assert.IsType<MouseBatteryDevice>(found[0]).DevicePath);
    }

    [Theory]
    [InlineData(Bt0323Col02, true)]
    [InlineData(BtEnum0323, true)]
    [InlineData(@"\\?\hid#{00001124-0000-1000-8000-00805f9b34fb}_vid&000205ac_pid&0269#9&classic", true)]
    [InlineData(Phantom0323Col02, false)]
    [InlineData(Phantom0323Root, false)]
    [InlineData(@"\\?\hid#vid_05ac&pid_0239&col02#7&usb", false)]
    [InlineData("", false)]
    public void TransportPredicates_SplitBtFromUsbForm(string path, bool bluetooth)
    {
        Assert.Equal(bluetooth, DeviceRegistry.IsBluetoothTransportPath(path));
        Assert.Equal(!bluetooth && path.Length > 0, DeviceRegistry.IsUsbTransportPath(path));
    }

    // Live BT stack shape for a Magic Mouse v2: a pointer collection and a vendor collection
    // on the same PID. Nothing in either PATH says which of them answers a battery read.
    const string Bt0269Col01 =
        @"\\?\hid#{00001124-0000-1000-8000-00805f9b34fb}_vid&0001004c_pid&0269&col01#a&1f2e3d4c&0&0000";
    const string Bt0269Col02 =
        @"\\?\hid#{00001124-0000-1000-8000-00805f9b34fb}_vid&0001004c_pid&0269&col02#a&1f2e3d4c&0&0001";
    const string Usb0269Col02 = @"\\?\hid#vid_05ac&pid_0269&mi_01&col02#a&16288706&0&0001";

    // Regression for issues #124 and #164: two testers with a Magic Mouse v2 reported,
    // independently and on the same shipped build, that Magic Tray
    // finds no battery while Apple's driver is bound. Discovery used to keep the first
    // interface per PID and discard the rest, so if Windows enumerated the pointer
    // collection first the other collection was thrown away and no read could ever reach
    // it. The tray still lists ONE mouse, so one device leaves discovery - but it now
    // carries every collection of that mouse as an ordered read candidate.
    [Fact]
    public void Discover_V2_KeepsAllCollectionsOfOneMouseAsCandidates()
    {
        var found = DeviceRegistry.DiscoverFromPaths([Bt0269Col01, Bt0269Col02]);
        Assert.Single(found);
        var mouse = Assert.IsType<MouseBatteryDevice>(found[0]);
        Assert.Equal(DeviceKind.MagicMouseV2, mouse.Kind);
        Assert.Equal("0269", mouse.Pid);
        Assert.Equal(Bt0269Col01, mouse.DevicePath);
        Assert.Equal(new[] { Bt0269Col01, Bt0269Col02 }, mouse.CandidatePaths);
    }

    // A USB interface of a mouse that also has Bluetooth is RANKED, not dropped. Bluetooth keeps
    // every one of the leading slots - so a live Bluetooth mouse still costs exactly one read -
    // and the USB path goes last, where the walk reaches it only if nothing in front of it
    // answered. Dropping it was right while discovery emitted one readable interface per PID;
    // it stopped being right when a mouse started carrying all of its collections, and the cost
    // of keeping it is bounded by the walk budget.
    //
    // Enumeration order must not change the ranking, which is why the USB path leads the input.
    [Fact]
    public void Discover_V2_UsbIsRankedLast_NotDropped()
    {
        var found = DeviceRegistry.DiscoverFromPaths([Usb0269Col02, Bt0269Col01, Bt0269Col02]);
        Assert.Single(found);
        var mouse = Assert.IsType<MouseBatteryDevice>(found[0]);
        Assert.Equal(new[] { Bt0269Col01, Bt0269Col02, Usb0269Col02 }, mouse.CandidatePaths);
        // The device still READS Bluetooth first: DevicePath is the preferred candidate.
        Assert.Equal(Bt0269Col01, mouse.DevicePath);
    }

    // A genuinely cabled mouse has no Bluetooth interface and must still be discovered.
    [Fact]
    public void Discover_V2_UsbOnly_IsStillOneDevice()
    {
        var found = DeviceRegistry.DiscoverFromPaths([Usb0269Col02]);
        Assert.Single(found);
        var mouse = Assert.IsType<MouseBatteryDevice>(found[0]);
        Assert.Equal("0269", mouse.Pid);
        Assert.Equal(Usb0269Col02, mouse.DevicePath);
    }

    // The v3 gate is untouched by the candidate rule: COL01 is the pointer collection and is
    // rejected at classify time, so it can never become a read candidate.
    [Fact]
    public void Discover_0323_Col01_IsNeverACandidate()
    {
        var found = DeviceRegistry.DiscoverFromPaths([Bt0323Col01, Bt0323Col02]);
        Assert.Single(found);
        var mouse = Assert.IsType<MouseBatteryDevice>(found[0]);
        Assert.Equal(DeviceKind.MagicMouseV3, mouse.Kind);
        Assert.Equal(new[] { Bt0323Col02 }, mouse.CandidatePaths);
    }

    // Keyboards keep the old rule - col02 only, one device per PID. The candidate list is a
    // mouse-only answer to #124; a keyboard's battery channel is already known to be col02.
    [Fact]
    public void Discover_Keyboard_IsUnchanged_OneDevicePerPid()
    {
        const string kbdCol01 =
            @"\\?\hid#{00001124-0000-1000-8000-00805f9b34fb}_vid&000205ac_pid&0239&col01#a&2b3c4d5e&0&0000";
        const string kbdCol02 =
            @"\\?\hid#{00001124-0000-1000-8000-00805f9b34fb}_vid&000205ac_pid&0239&col02#a&2b3c4d5e&0&0001";
        const string kbdCol03 =
            @"\\?\hid#{00001124-0000-1000-8000-00805f9b34fb}_vid&000205ac_pid&0239&col03#a&2b3c4d5e&0&0002";

        var found = DeviceRegistry.DiscoverFromPaths([kbdCol01, kbdCol02, kbdCol03]);
        Assert.Single(found);
        Assert.Equal(DeviceKind.MagicKeyboard, found[0].Kind);
        Assert.Equal("0239", found[0].Pid);
    }

    // The descriptor orders the attempts, it does not veto one. A node that declares the
    // unified Generic Device battery-strength Feature is read there first because that is the
    // cheapest likely hit (030D), and Input 0x90 is STILL attempted afterwards.
    [Fact]
    public void AttemptOrder_DeclaredFeatureLeads_InputIsStillTried()
    {
        var order = MouseBatteryDevice.AttemptOrder(0x47, declaredVendorInput: false);

        Assert.Equal(
            new[] { BatteryChannelAnswer.Feature47, BatteryChannelAnswer.Input90 },
            order.Select(a => a.Channel));
        Assert.True(order[0].Declared);
        Assert.Equal(0x47, (int)order[0].ReportId);
        Assert.False(order[1].Declared);
        Assert.Equal(MouseBatteryDevice.BatteryReportId, order[1].ReportId);
    }

    // The 0269 / 0323 shape: a vendor top level (0xFF00/0x0014) and no Feature battery cap at
    // all. Input 0x90 leads, and the Feature channel is still tried afterwards at the fallback
    // id, flagged as the guess it is.
    [Fact]
    public void AttemptOrder_DeclaredVendorInputLeads_FeatureIsStillTried()
    {
        var order = MouseBatteryDevice.AttemptOrder(null, declaredVendorInput: true);

        Assert.Equal(
            new[] { BatteryChannelAnswer.Input90, BatteryChannelAnswer.Feature47 },
            order.Select(a => a.Channel));
        Assert.True(order[0].Declared);
        Assert.False(order[1].Declared);
        Assert.Equal(MouseBatteryDevice.FallbackFeatureReportId, order[1].ReportId);
    }

    // Issue #124: the node that declares NEITHER channel is exactly the one the old build gave
    // up on with MOUSE_NO_BATTERY_CAP. Both channels must still be attempted - an Apple device
    // answering a report it never declared is the case this whole probe exists for.
    [Fact]
    public void AttemptOrder_NothingDeclared_StillTriesBothChannels()
    {
        var order = MouseBatteryDevice.AttemptOrder(null, declaredVendorInput: false);

        Assert.Equal(
            new[] { BatteryChannelAnswer.Input90, BatteryChannelAnswer.Feature47 },
            order.Select(a => a.Channel));
        Assert.All(order, a => Assert.False(a.Declared));
        Assert.Equal(MouseBatteryDevice.BatteryReportId, order[0].ReportId);
        Assert.Equal(MouseBatteryDevice.FallbackFeatureReportId, order[1].ReportId);
    }

    // The learned answer is keyed on this token, so it has to come off a real interface path -
    // including the 030D shape, which has no collection fragment at all.
    [Theory]
    [InlineData(Bt0269Col02, "col02")]
    [InlineData(@"\\?\HID#VID_05AC&PID_0269&MI_01&COL02#a&16288706&0&0001", "col02")]
    [InlineData(@"\\?\hid#{00001124-0000-1000-8000-00805f9b34fb}_vid&000205ac_pid&030d#9&bt", "none")]
    [InlineData(@"\\?\hid#vid_05ac&pid_030d&col#7&odd", "none")]
    [InlineData("", "none")]
    public void CollectionToken_IsTheStablePartOfThePath(string path, string expected)
    {
        Assert.Equal(expected, MouseBatteryDevice.CollectionToken(path));
    }

    // A remembered answer that stops working must not keep failing: it is forgotten, so the
    // next read probes both channels again and can learn the new one. This is what makes a
    // Boot Camp to Stock driver switch heal itself with no user action.
    [Fact]
    public void LearnedAnswer_IsForgottenWhenItStopsWorking()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mm-tray-chan-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "config.ini");
        try
        {
            var cfg = Config.Load(file);
            BatteryChannelMemory.Attach(cfg);

            var learned = new BatteryChannelAnswer("col02", BatteryChannelAnswer.Input90, 0x90);
            BatteryChannelMemory.Learn("0269", learned);
            Assert.Equal(learned, BatteryChannelMemory.Get("0269"));
            Assert.Equal(learned, Config.Load(file).GetBatteryChannel("0269"));

            BatteryChannelMemory.Forget("0269", learned, "read_failed");
            Assert.Null(BatteryChannelMemory.Get("0269"));
            Assert.Null(Config.Load(file).GetBatteryChannel("0269"));

            // And the new shape is remembered in its place.
            var relearned = new BatteryChannelAnswer(
                BatteryChannelAnswer.NoCollection, BatteryChannelAnswer.Feature47, 0x47);
            BatteryChannelMemory.Learn("0269", relearned);
            Assert.Equal(relearned, Config.Load(file).GetBatteryChannel("0269"));
        }
        finally
        {
            BatteryChannelMemory.Attach(null);
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    // Nothing attached (any read that happens without a poller) must degrade to "no memory,
    // just probe" rather than throw.
    [Fact]
    public void LearnedAnswer_WithoutASink_IsSilentlyAbsent()
    {
        BatteryChannelMemory.Attach(null);
        BatteryChannelMemory.Learn("0269", new BatteryChannelAnswer("col02", BatteryChannelAnswer.Input90, 0x90));
        Assert.Null(BatteryChannelMemory.Get("0269"));
    }

    // Issue #124 / #164 follow-up, nit N3. A Bluetooth mouse that has just gone idle fails a
    // single read as a matter of course - that is why TryInput90 already retries three times
    // 50 ms apart - so forgetting the learned channel on the first failure makes an idle mouse
    // thrash learn -> forget -> relearn: two config.ini rewrites and four log lines per poll,
    // and MOUSE_RELEARN stops meaning "the driver changed". Three consecutive failures is the
    // threshold AdaptivePoller already uses before it collapses a device to -3.
    //
    // The streak store is process-wide and keyed on PID (a MouseBatteryDevice is rebuilt by
    // DeviceRegistry.Discover on every poll, so nothing counted in an instance field survives
    // to the next read), so each test here uses a PID of its own.
    [Fact]
    public void FailedRead_KeepsTheLearnedChannelTwice_AndForgetsOnTheThird()
    {
        Assert.False(BatteryChannelMemory.CountFailedRead("fa01"));
        Assert.False(BatteryChannelMemory.CountFailedRead("fa01"));
        Assert.True(BatteryChannelMemory.CountFailedRead("fa01"));

        // The count resets as it reports the limit, so the NEXT learned answer gets its own
        // three strikes rather than being dropped on its first bad read.
        Assert.False(BatteryChannelMemory.CountFailedRead("fa01"));
        Assert.False(BatteryChannelMemory.CountFailedRead("fa01"));
        Assert.True(BatteryChannelMemory.CountFailedRead("fa01"));
    }

    // Consecutive, not cumulative: a mouse that misses a read every few hours over months must
    // never accumulate its way to a relearn while the channel is still answering.
    [Fact]
    public void SuccessfulRead_ResetsTheFailureStreak()
    {
        Assert.False(BatteryChannelMemory.CountFailedRead("fa02"));
        Assert.False(BatteryChannelMemory.CountFailedRead("fa02"));

        BatteryChannelMemory.ClearFailedReads("fa02");

        Assert.False(BatteryChannelMemory.CountFailedRead("fa02"));
        Assert.False(BatteryChannelMemory.CountFailedRead("fa02"));
        Assert.True(BatteryChannelMemory.CountFailedRead("fa02"));
    }

    // One streak per device: a user with a Magic Mouse and a Magic Trackpad, one of them idle,
    // must not have the idle one's failures spend the other's strikes. PID case follows
    // Config's OrdinalIgnoreCase channel store - DeviceRegistry.ExtractPid takes the PID off
    // whichever path discovery ordered first, and USB and Bluetooth paths do not agree on case.
    [Fact]
    public void FailureStreaks_AreCountedPerDevice_CaseInsensitively()
    {
        Assert.False(BatteryChannelMemory.CountFailedRead("fa03"));
        Assert.False(BatteryChannelMemory.CountFailedRead("fb03"));
        Assert.False(BatteryChannelMemory.CountFailedRead("FA03"));
        Assert.False(BatteryChannelMemory.CountFailedRead("fb03"));
        Assert.True(BatteryChannelMemory.CountFailedRead("fa03"));

        // The other device is still on two of three.
        Assert.True(BatteryChannelMemory.CountFailedRead("FB03"));
    }

    // collection_absent is structural, not transient: the remembered collection is not among
    // this mouse's interfaces any more (the 0323 loses &col02 when Apple's filter is bound), so
    // that path forgets on the spot. Any half-counted streak has to go with the answer it was
    // counted against, or the relearned channel inherits strikes it never earned.
    [Fact]
    public void Forget_ClearsTheFailureStreak()
    {
        var answer = new BatteryChannelAnswer("col02", BatteryChannelAnswer.Input90, 0x90);
        Assert.False(BatteryChannelMemory.CountFailedRead("fa04"));
        Assert.False(BatteryChannelMemory.CountFailedRead("fa04"));

        BatteryChannelMemory.Forget("fa04", answer, "collection_absent");

        Assert.False(BatteryChannelMemory.CountFailedRead("fa04"));
        Assert.False(BatteryChannelMemory.CountFailedRead("fa04"));
        Assert.True(BatteryChannelMemory.CountFailedRead("fa04"));
    }

    // The four tests above pin BatteryChannelMemory's arithmetic. These two pin the CALL SITE
    // in GetBatteryPercent, which is the change: without the guard that stands between a failed
    // read and Forget, the counter can be perfect and the first failed read still drops the
    // answer, and the helper tests above would not notice.
    //
    // Driving GetBatteryPercent needs a read that fails without kernel32, and ReadCandidate has
    // exactly one: a path DeviceRegistry.IsHandsFreeOrIphonePath matches returns -1 before it
    // opens anything. The &col02 fragment is read off the path by CollectionToken, so one
    // candidate can be both hands-free-shaped and the collection the learned answer names -
    // that is a test fixture, not a device anyone owns, and it is the only seam this suite has
    // into the failure branch.
    //
    // PIDs 0cf1 / 0cf2 belong to these two tests alone: the streak store is process-wide and
    // keyed on PID, so sharing one with another test would spend its strikes.
    const string HandsFreeCol02_0cf1 =
        @"\\?\hid#bthhfenum&vid_05ac&pid_0cf1&col02#8&1b7cce4&0&0001#{4d1e55b2-f16f-11cf-88cb-001111000030}";
    const string HandsFreeCol02_0cf2 =
        @"\\?\hid#bthhfenum&vid_05ac&pid_0cf2&col02#8&1b7cce4&0&0001#{4d1e55b2-f16f-11cf-88cb-001111000030}";

    // A fresh instance per read, because that is what production does: DeviceRegistry.Discover
    // rebuilds every device object on every poll, so a test that reused one would also pass if
    // the streak were moved back into the instance field this store exists to replace.
    static int Poll(string path) =>
        new MouseBatteryDevice(path, "Magic Mouse v2", DeviceKind.MagicMouseV2).GetBatteryPercent();

    [Fact]
    public void GetBatteryPercent_KeepsTheLearnedAnswerForTwoFailedReads_AndDropsItOnTheThird()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mm-tray-strike-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "config.ini");
        try
        {
            var cfg = Config.Load(file);
            BatteryChannelMemory.Attach(cfg);

            var learned = new BatteryChannelAnswer("col02", BatteryChannelAnswer.Input90, 0x90);
            BatteryChannelMemory.Learn("0cf1", learned);
            Assert.Equal(learned, cfg.GetBatteryChannel("0cf1"));

            // Read 1: an idle Bluetooth mouse, not a driver change. The answer stays.
            Assert.Equal(-1, Poll(HandsFreeCol02_0cf1));
            Assert.Equal(learned, cfg.GetBatteryChannel("0cf1"));

            // Read 2: still one strike short.
            Assert.Equal(-1, Poll(HandsFreeCol02_0cf1));
            Assert.Equal(learned, cfg.GetBatteryChannel("0cf1"));

            // Read 3: forgotten, in memory and in config.ini, so the next poll probes again.
            Assert.Equal(-1, Poll(HandsFreeCol02_0cf1));
            Assert.Null(cfg.GetBatteryChannel("0cf1"));
            Assert.Null(Config.Load(file).GetBatteryChannel("0cf1"));
        }
        finally
        {
            BatteryChannelMemory.Attach(null);
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    // A mouse whose learned channel answers at this path. No kernel call is made for it: the
    // read is served by MouseBatteryDevice.ReadCandidateHook, which is the only way to drive a
    // SUCCEEDING learned read off Windows.
    const string Bt0cf3Col02 =
        @"\\?\hid#{00001124-0000-1000-8000-00805f9b34fb}_vid&0001004c_pid&0cf3&col02#a&5e6f7a8b&0&0001";

    // The other half of "consecutive, not cumulative": a read that answers spends the streak,
    // so two failures either side of it never add up to three. Without the ClearFailedReads on
    // the success branch this passes four failures in a row and forgets on the fifth poll.
    [Fact]
    public void GetBatteryPercent_StreakIsConsecutive_AGoodReadPutsTheAnswerBackOnThreeStrikes()
    {
        var dir = Path.Combine(Path.GetTempPath(), "mm-tray-strike-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "config.ini");
        try
        {
            var cfg = Config.Load(file);
            BatteryChannelMemory.Attach(cfg);

            var learned = new BatteryChannelAnswer("col02", BatteryChannelAnswer.Input90, 0x90);
            BatteryChannelMemory.Learn("0cf3", learned);

            int answer = -1;
            MouseBatteryDevice.ReadCandidateHook = (_, _) => answer;

            Assert.Equal(-1, Poll(Bt0cf3Col02));
            Assert.Equal(-1, Poll(Bt0cf3Col02));
            Assert.Equal(learned, cfg.GetBatteryChannel("0cf3"));

            // The read that answers. It must spend the two strikes, not merely return a percent.
            answer = 73;
            Assert.Equal(73, Poll(Bt0cf3Col02));
            Assert.Equal(learned, cfg.GetBatteryChannel("0cf3"));

            // Two more failures must not reach the limit, or the mouse that misses one read a
            // day accumulates its way to a relearn while its channel still works.
            answer = -1;
            Assert.Equal(-1, Poll(Bt0cf3Col02));
            Assert.Equal(learned, cfg.GetBatteryChannel("0cf3"));
            Assert.Equal(-1, Poll(Bt0cf3Col02));
            Assert.Equal(learned, cfg.GetBatteryChannel("0cf3"));

            // And the third consecutive one still forgets, so the reset delays a relearn rather
            // than blocking it.
            Assert.Equal(-1, Poll(Bt0cf3Col02));
            Assert.Null(cfg.GetBatteryChannel("0cf3"));
        }
        finally
        {
            MouseBatteryDevice.ReadCandidateHook = null;
            BatteryChannelMemory.Attach(null);
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    // Review nit N4. The learned-channel read costs exactly ONE HID call and wrote THREE lines
    // for it - MOUSE_CHANNEL_TRY, MOUSE_CHANNEL_OK, MOUSE_BATTERY_OK - on every poll of a mouse
    // whose answer was identical to the last few thousand. Logger.cs rotates at 1 MB keeping one
    // generation and has no level or dedup facility of its own, so a steady device evicted the
    // probe walk, the learn and the driver change: exactly the history a bug report is opened
    // about. Measured against the real Logger: 10 steady polls wrote 30 lines before, 3 after.
    //
    // The comparand is the ordered line SET, word for word, kept per PID because
    // DeviceRegistry.Discover rebuilds every device object each poll and an instance field would
    // have nothing left to compare against. That store is process-wide, so each test below owns
    // its own PID.
    //
    // A fresh list every call: RepeatsLastLearnedLog takes ownership of the one it is handed.
    static List<string> LearnedLines(string pid, int pct, string bytes) =>
    [
        $"MOUSE_CHANNEL_TRY pid={pid} col=col02 channel=input90 rid=0x90 declared=true",
        $"MOUSE_CHANNEL_OK pid={pid} col=col02 channel=input90 rid=0x90 pct={pct} bytes=[{bytes}]",
        $"MOUSE_BATTERY_OK device=Magic Mouse v2 pct={pct}% (split)",
    ];

    [Fact]
    public void LearnedLog_PrintsOnce_ThenGoesQuiet_AndPrintsAgainWhenTheReadChanges()
    {
        const string pid = "d4a1";

        // Poll 1 of 10: a line set this PID has not written before, so it is written.
        Assert.False(BatteryChannelMemory.RepeatsLastLearnedLog(pid, LearnedLines(pid, 73, "90 04 49")));

        // Polls 2..10: same device, same channel, same percent, same report head. Three lines
        // for the ten polls, where this path used to write thirty.
        for (int poll = 2; poll <= 10; poll++)
            Assert.True(BatteryChannelMemory.RepeatsLastLearnedLog(pid, LearnedLines(pid, 73, "90 04 49")));

        // The battery moved: the trio is written again, and the new reading becomes the thing
        // the next poll is compared against.
        Assert.False(BatteryChannelMemory.RepeatsLastLearnedLog(pid, LearnedLines(pid, 72, "90 04 48")));
        Assert.True(BatteryChannelMemory.RepeatsLastLearnedLog(pid, LearnedLines(pid, 72, "90 04 48")));

        // Word-for-word, not "same percent": MOUSE_CHANNEL_OK carries bytes=[...], so a report
        // head that moves while the percent holds still prints. That is the whole reason the
        // comparison is on the text and not on the reading.
        Assert.False(BatteryChannelMemory.RepeatsLastLearnedLog(pid, LearnedLines(pid, 72, "90 05 48")));
    }

    // A failed learned read is never deduplicated: ReadLearnedChannel flushes it whatever it
    // says, because MOUSE_CHANNEL_FAIL is the line a relearn is read off and three of them in a
    // row is the whole N3 policy. Reachable here only as far as this host allows - a read that
    // reaches RunAttempt needs kernel32 - so the failure is stood in for by the call the failure
    // path makes, the BatteryChannelMemory.ForgetLearnedLog in MouseBatteryDevice.ReadLearnedChannel's
    // uninspectable-node branch, and what is asserted is the part that could
    // silently rot: the success AFTER the failures must not be taken for a repeat of the success
    // BEFORE them, three polls and one relearn earlier.
    [Fact]
    public void LearnedLog_AFailedReadClearsTheMemory_SoTheSuccessAfterItPrints()
    {
        const string pid = "d4a2";

        Assert.False(BatteryChannelMemory.RepeatsLastLearnedLog(pid, LearnedLines(pid, 73, "90 04 49")));
        Assert.True(BatteryChannelMemory.RepeatsLastLearnedLog(pid, LearnedLines(pid, 73, "90 04 49")));

        // Three failed polls. Each one printed its MOUSE_CHANNEL_FAIL unconditionally and each
        // one dropped the remembered set, so no failure can ever be swallowed by a repeat of an
        // earlier failure either.
        for (int strike = 1; strike <= 3; strike++)
        {
            BatteryChannelMemory.ForgetLearnedLog(pid);
            Assert.False(BatteryChannelMemory.RepeatsLastLearnedLog(pid, LearnedLines(pid, 73, "90 04 49")));
            BatteryChannelMemory.ForgetLearnedLog(pid);
        }

        // The mouse woke up and answered what it answered before the idle spell. It prints.
        Assert.False(BatteryChannelMemory.RepeatsLastLearnedLog(pid, LearnedLines(pid, 73, "90 04 49")));
    }

    // Forget drops the learned answer, the failure streak AND the log memory. The last one
    // matters even when the relearned channel is the same channel at the same percent: that read
    // is the FIRST read of a replacement answer, and a MOUSE_RELEARN with no read under it is
    // the log of a device nobody can diagnose.
    [Fact]
    public void Forget_MakesTheNextLearnedReadPrintAgain()
    {
        const string pid = "d4a3";

        Assert.False(BatteryChannelMemory.RepeatsLastLearnedLog(pid, LearnedLines(pid, 73, "90 04 49")));
        Assert.True(BatteryChannelMemory.RepeatsLastLearnedLog(pid, LearnedLines(pid, 73, "90 04 49")));

        BatteryChannelMemory.Forget(
            pid, new BatteryChannelAnswer("col02", BatteryChannelAnswer.Input90, 0x90), "read_failed");

        Assert.False(BatteryChannelMemory.RepeatsLastLearnedLog(pid, LearnedLines(pid, 73, "90 04 49")));
    }

    // The three tests above pin BatteryChannelMemory's arithmetic by calling it directly. These
    // two pin the POLICY the learned read applies to it - which buffered lines actually reach
    // Logger - which is a separate thing: the arithmetic can be perfect while the call site
    // consults it backwards, or skips it, or drops the comparand at the wrong moment. All four
    // of those mutations used to leave this suite green, so a user's debug.log could have gone
    // silent on a failing channel, or back to thirty lines per ten steady polls, with nothing
    // failing. MouseBatteryDevice.LearnedLogLines is that policy whole, and it is pure, so it is
    // reachable from here - ReadCandidateHook is not a way in, it intercepts one frame above
    // ReadLearnedChannel.
    //
    // NOT covered, and nothing below pretends otherwise: the ForgetLearnedLog on the
    // uninspectable node - the branch MouseBatteryDevice.ReadLearnedChannel takes when TryInspect
    // returns false - sits in ReadLearnedChannel ABOVE this call,
    // so no input to LearnedLogLines can reach it. Driving it needs an opened device handle and
    // a hid.dll descriptor read, and neither exists on the host this suite runs on. Deleting
    // that line still leaves the suite green.

    // What a FAILED learned read buffers: its TRY and its FAIL, the pair a remote reporter and
    // MOUSE_RELEARN are both read off. A fresh list every call, like LearnedLines above, because
    // RepeatsLastLearnedLog takes ownership of the one it is handed.
    static List<string> FailedLines(string pid, int err) =>
    [
        $"MOUSE_CHANNEL_TRY pid={pid} col=col02 channel=input90 rid=0x90 declared=true",
        $"MOUSE_CHANNEL_FAIL pid={pid} col=col02 channel=input90 rid=0x90 err={err} reason=read_failed",
    ];

    // A dedup wired to "always a repeat" makes a mouse that is still being read look like one
    // that stopped being read - the exact misreading docs/ENABLE-DISABLE.md:256 warns a reporter
    // off. Wired to "never a repeat" it puts the flood back and evicts the probe walk and the
    // learn, which is the history a bug report is opened about.
    [Fact]
    public void LearnedLogLines_PrintsTheFirstSuccess_ThenSuppressesOnlyTheWordForWordRepeat()
    {
        const string pid = "d4a4";

        Assert.Equal(
            LearnedLines(pid, 73, "90 04 49"),
            MouseBatteryDevice.LearnedLogLines(pid, LearnedLines(pid, 73, "90 04 49"), succeeded: true));

        // Polls 2..10 of a mouse sitting at the same percent on the same channel.
        for (int poll = 2; poll <= 10; poll++)
            Assert.Empty(MouseBatteryDevice.LearnedLogLines(pid, LearnedLines(pid, 73, "90 04 49"), succeeded: true));

        // The battery moved, and the new reading becomes what the next poll is measured against.
        Assert.Equal(
            LearnedLines(pid, 72, "90 04 48"),
            MouseBatteryDevice.LearnedLogLines(pid, LearnedLines(pid, 72, "90 04 48"), succeeded: true));
        Assert.Empty(MouseBatteryDevice.LearnedLogLines(pid, LearnedLines(pid, 72, "90 04 48"), succeeded: true));

        // Same percent, different report head. It prints, because MOUSE_CHANNEL_OK carries
        // bytes=[...] and the comparison is on the text, not on the reading.
        Assert.Equal(
            LearnedLines(pid, 72, "90 05 48"),
            MouseBatteryDevice.LearnedLogLines(pid, LearnedLines(pid, 72, "90 05 48"), succeeded: true));
    }

    // The case the learned-channel log exists for: a channel that has started failing. If a
    // failure can be suppressed, debug.log goes quiet on exactly the device somebody is trying to
    // diagnose, and MOUSE_RELEARN appears three strikes later with no read under it. And if the
    // failure does not drop the comparand, the recovery read is mistaken for a repeat of the last
    // good read from before the outage, so the log shows a device that never came back.
    [Fact]
    public void LearnedLogLines_NeverSuppressesAFailure_AndAFailureClearsTheComparand()
    {
        const string pid = "d4a5";

        Assert.Equal(
            LearnedLines(pid, 73, "90 04 49"),
            MouseBatteryDevice.LearnedLogLines(pid, LearnedLines(pid, 73, "90 04 49"), succeeded: true));
        Assert.Empty(MouseBatteryDevice.LearnedLogLines(pid, LearnedLines(pid, 73, "90 04 49"), succeeded: true));

        // Three strikes, word for word identical to each other. Every one prints in full: the
        // dedup is never consulted on this branch, so no failure is ever a repeat of a failure.
        for (int strike = 1; strike <= 3; strike++)
            Assert.Equal(
                FailedLines(pid, 31),
                MouseBatteryDevice.LearnedLogLines(pid, FailedLines(pid, 31), succeeded: false));

        // The mouse woke up at the percent it was last seen at. It prints, because the failures
        // took the remembered set with them.
        Assert.Equal(
            LearnedLines(pid, 73, "90 04 49"),
            MouseBatteryDevice.LearnedLogLines(pid, LearnedLines(pid, 73, "90 04 49"), succeeded: true));

        // And the steady state resumes: the failure cleared the comparand, it did not switch the
        // dedup off for the rest of the session.
        Assert.Empty(MouseBatteryDevice.LearnedLogLines(pid, LearnedLines(pid, 73, "90 04 49"), succeeded: true));
    }

    // The PRODUCER half of the restart-loop guard. Each assertion below is one
    // terminal outcome of ReadV3Rid90, which classifies every read through a
    // single ZeroReportFact call (MouseBatteryDevice.cs:454) - so this file is
    // where that mapping is pinned, and changing any row of it has to go red
    // here. ReadV3Rid90 itself cannot be driven from a test: it needs a live
    // 0323 and sits on unmockable hid.dll/kernel32.dll externs.
    //
    // The planner half is pinned by RepairPlannerTests
    // .PlanOne_BatteryReadThatNeverAnswered_RaisesNothingAndCannotLoop, which
    // hand-writes the fact and therefore cannot see this mapping drift.
    [Fact]
    public void ZeroReportFact_PinsEveryTerminalOutcomeOfA0x90Read()
    {
        // A real percent came back: the live mm-hid-probe bytes, 46 %.
        Assert.False(MouseBatteryDevice.ZeroReportFact(ioctlSucceeded: true, [0x90, 0x04, 0x2E]));

        // THE truncation fingerprint: a well-formed 0x90 whose percent byte
        // is 0. The only outcome that may be read as one.
        Assert.True(MouseBatteryDevice.ZeroReportFact(ioctlSucceeded: true, [0x90, 0x04, 0x00]));

        // Wrong report id - nothing judgeable came back. Unknown, and NOT
        // false: claiming "a real percent arrived" would be as wrong as
        // claiming the zero.
        Assert.Null(MouseBatteryDevice.ZeroReportFact(ioctlSucceeded: true, [0x47, 0x00, 0x3C]));

        // THE LOOP HAZARD, and the load-bearing row: a buffer that WOULD have
        // parsed, on a read that did not succeed. Measured as err=21 while the
        // device re-enumerated after a restart, in the same minute Rid12Count
        // collapsed 2095323 -> 521.
        Assert.Null(MouseBatteryDevice.ZeroReportFact(ioctlSucceeded: false, [0x90, 0x04, 0x2E]));

        // And the same failed read as it really arrives: ReadV3Rid90 zeroes the
        // buffer and writes the report id before every attempt, so what a
        // three-times-failed IOCTL leaves behind is byte-identical to the
        // fingerprint above. Only ioctlSucceeded separates them - reading this
        // shape as the defect would prescribe a device restart from the
        // evidence of a restart already in progress.
        Assert.True(MouseBatteryDevice.ZeroReportFact(ioctlSucceeded: true, [0x90, 0x00, 0x00]));
        Assert.Null(MouseBatteryDevice.ZeroReportFact(ioctlSucceeded: false, [0x90, 0x00, 0x00]));
    }

    // ---- The bounded candidate walk -------------------------------------------------------
    //
    // Every test below drives the real GetBatteryPercent through ReadCandidateHook, which
    // intercepts one frame above the native call - so a hook that never returns is exactly what a
    // wedged HID interface is to this code, and the budget, the rotation and the backoff are all
    // exercised without hardware.
    //
    // Three rules they all follow. The hook is [ThreadStatic] and static, so every one of them
    // clears it in a finally. Every blocked hook is released in that same finally, or the suite
    // would leak a parked read thread per test for the rest of the run. And no two tests
    // share a PID or a path: the in-flight registry, the wedge backoff and the rotation are all
    // process-wide stores keyed by one or the other, for the same reason BatteryChannelMemory is
    // (DeviceRegistry.Discover rebuilds every device object on every poll).
    //
    // The budgets come in as parameters. At the shipped 1.5 s / 3 s the wedge test alone would
    // hold `Build and test` for most of a minute.
    static readonly TimeSpan NoAbandon = TimeSpan.FromSeconds(30);

    static string WalkPath(string pid, string col, string tag) =>
        $@"\\?\hid#{{00001124-0000-1000-8000-00805f9b34fb}}_vid&0001004c_pid&{pid}&{col}#a&{tag}&0&0001";

    static MouseBatteryDevice Mouse(params string[] candidates) =>
        new(candidates, "Magic Mouse v2", DeviceKind.MagicMouseV2);

    // A candidate that never answers must not stop the walk, and the sentinel that leaves the
    // walk must be one a device actually said. Without the per-read budget the first candidate
    // holds the whole poll forever and the second is never reached at all.
    [Fact]
    public void AbandonedCandidate_DoesNotStopTheWalk_AndTheMeasuredSentinelSurvives()
    {
        string wedged = WalkPath("0b01", "col01", "walk1");
        string answers = WalkPath("0b01", "col02", "walk1");
        var release = new ManualResetEventSlim(false);
        var seen = new List<string>();
        try
        {
            MouseBatteryDevice.ReadCandidateHook = (path, _) =>
            {
                lock (seen) seen.Add(path);
                if (!path.Equals(wedged, StringComparison.OrdinalIgnoreCase)) return -2;
                // A read that outlives its budget and then answers. The percentage it finally
                // produces belongs to nobody: it was abandoned, and a late answer is not this
                // tick's reading.
                release.Wait();
                return 55;
            };

            var mouse = Mouse(wedged, answers);
            int pct = mouse.GetBatteryPercent(
                perRead: TimeSpan.FromMilliseconds(80), walkBudget: TimeSpan.FromMilliseconds(400));

            // -2 is what the SECOND candidate said. The abandoned read contributed no sentinel
            // of its own - it is not a -2 ("answered but sent nothing usable") and it did not
            // win the walk with 55 either.
            Assert.Equal(-2, pct);
            Assert.False(mouse.LastReadMeasuredNothing);
            lock (seen) Assert.Equal(new[] { wedged, answers }, seen);
            // And the first candidate's read is still parked: nothing may relaunch it.
            Assert.True(InFlightBatteryReads.IsPending(wedged));
        }
        finally
        {
            MouseBatteryDevice.ReadCandidateHook = null;
            release.Set();
        }
    }

    // The other half of "an abandoned read is not evidence": it must not outrank a real -1
    // either. A measured -1 is the walk's answer here, not the -2 an abandoned read would
    // produce if it were treated as "the device answered unusably".
    [Fact]
    public void AbandonedCandidate_IsNotRankedAboveAMeasuredMinusOne()
    {
        string wedged = WalkPath("0b02", "col01", "walk2");
        string answers = WalkPath("0b02", "col02", "walk2");
        var release = new ManualResetEventSlim(false);
        try
        {
            MouseBatteryDevice.ReadCandidateHook = (path, _) =>
            {
                if (path.Equals(wedged, StringComparison.OrdinalIgnoreCase)) { release.Wait(); return -1; }
                return -1;
            };

            var mouse = Mouse(wedged, answers);
            Assert.Equal(-1, mouse.GetBatteryPercent(
                perRead: TimeSpan.FromMilliseconds(80), walkBudget: TimeSpan.FromMilliseconds(400)));
            Assert.False(mouse.LastReadMeasuredNothing);
        }
        finally
        {
            MouseBatteryDevice.ReadCandidateHook = null;
            release.Set();
        }
    }

    // A walk where nothing is measured at all says so, so the poller can keep it out of the
    // three-strike collapse to -3 ("Battery unavailable (Windows sends no report)").
    [Fact]
    public void AWalkThatMeasuredNothing_SaysSo()
    {
        string wedged = WalkPath("0b03", "col02", "walk3");
        var release = new ManualResetEventSlim(false);
        try
        {
            MouseBatteryDevice.ReadCandidateHook = (_, _) => { release.Wait(); return 70; };

            var mouse = Mouse(wedged);
            Assert.Equal(-1, mouse.GetBatteryPercent(
                perRead: TimeSpan.FromMilliseconds(80), walkBudget: TimeSpan.FromMilliseconds(400)));
            Assert.True(mouse.LastReadMeasuredNothing);
        }
        finally
        {
            MouseBatteryDevice.ReadCandidateHook = null;
            release.Set();
        }
    }

    // The group budget. Every candidate here ANSWERS - nothing is wedged - so the per-read
    // budget cannot stop anything: without a whole-walk budget this reads all three and charges
    // one poll tick for the lot. The first read alone outlasts the budget, so the check before
    // the second launch is what ends the walk, and the sentinel returned is the one that
    // candidate actually produced.
    [Fact]
    public void WalkBudget_CutsAWalkOfSlowButAnsweringCandidates()
    {
        string first = WalkPath("0b04", "col01", "walk4");
        string second = WalkPath("0b04", "col02", "walk4");
        string third = WalkPath("0b04", "col03", "walk4");
        var seen = new List<string>();
        var never = new ManualResetEventSlim(false);
        try
        {
            MouseBatteryDevice.ReadCandidateHook = (path, _) =>
            {
                lock (seen) seen.Add(path);
                // A deterministic 300 ms of work: a bounded wait on an event nobody sets, so the
                // read always takes at least this long and never depends on another thread.
                never.Wait(TimeSpan.FromMilliseconds(300));
                return -2;
            };

            var mouse = Mouse(first, second, third);
            int pct = mouse.GetBatteryPercent(
                perRead: NoAbandon, walkBudget: TimeSpan.FromMilliseconds(200));

            Assert.Equal(-2, pct);
            Assert.False(mouse.LastReadMeasuredNothing);
            lock (seen) Assert.Equal(new[] { first }, seen);
        }
        finally
        {
            MouseBatteryDevice.ReadCandidateHook = null;
        }
    }

    // The order a walk visits candidates in, as arithmetic: the preferred candidate first - the
    // common case must stay one read - and the rest rotated so a budget cut does not fall in the
    // same place forever.
    [Fact]
    public void CandidateAt_KeepsThePreferredFirst_AndRotatesTheRest()
    {
        // Three candidates, preferred = 0. The non-preferred pair rotates; 0 never moves.
        Assert.Equal(new[] { 0, 1, 2 }, Order(count: 3, preferred: 0, offset: 0));
        Assert.Equal(new[] { 0, 2, 1 }, Order(count: 3, preferred: 0, offset: 1));
        Assert.Equal(new[] { 0, 1, 2 }, Order(count: 3, preferred: 0, offset: 2));

        // Preferred in the middle: the walk still starts there and the other two rotate behind it.
        Assert.Equal(new[] { 1, 0, 2 }, Order(count: 3, preferred: 1, offset: 0));
        Assert.Equal(new[] { 1, 2, 0 }, Order(count: 3, preferred: 1, offset: 1));

        // One candidate: nothing to rotate, and no division by a zero-length tail.
        Assert.Equal(new[] { 0 }, Order(count: 1, preferred: 0, offset: 3));

        // Every order is a permutation - a rotation that dropped or doubled a candidate would be
        // a walk that never reads one of them.
        for (int offset = 0; offset < 8; offset++)
            Assert.Equal(new[] { 0, 1, 2, 3 }, Order(count: 4, preferred: 2, offset: offset).OrderBy(i => i));
    }

    static int[] Order(int count, int preferred, int offset)
    {
        var order = new int[count];
        for (int n = 0; n < count; n++)
            order[n] = MouseBatteryDevice.CandidateAt(n, count, preferred, offset);
        return order;
    }

    // The starvation this rotation exists for: a walk that is cut at the same place every poll
    // never reads its tail again. With C candidates the bound BatteryWalkMemory states is that
    // every candidate is examined at least once every C-1 polls - here C=4, so three polls must
    // between them reach all four. Pin it against the walk itself, not just the arithmetic:
    // without the rotation these three polls read the same prefix three times.
    [Fact]
    public void Rotation_ReachesEveryCandidate_WithinTheStatedBound()
    {
        var paths = new[]
        {
            WalkPath("0b05", "col01", "walk5"),
            WalkPath("0b05", "col02", "walk5"),
            WalkPath("0b05", "col03", "walk5"),
            WalkPath("0b05", "col04", "walk5"),
        };
        var never = new ManualResetEventSlim(false);
        var reached = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            MouseBatteryDevice.ReadCandidateHook = (path, _) =>
            {
                lock (reached) reached.Add(path);
                never.Wait(TimeSpan.FromMilliseconds(100));
                return -1;
            };

            // C-1 = 3 polls. A fresh instance each time, because DeviceRegistry.Discover rebuilds
            // them - which is exactly why the rotation cannot live in an instance field.
            //
            // The budgets keep production's 2:1 ratio, which is what makes the bound hold however
            // slow the machine is: the first launch is unconditional and the second is checked at
            // an elapsed time of at most one per-read budget, so every poll reaches the rotated
            // second slot - candidate 1, then 2, then 3 - whatever happens after it.
            for (int poll = 0; poll < 3; poll++)
                Assert.Equal(-1, Mouse(paths).GetBatteryPercent(
                    perRead: TimeSpan.FromMilliseconds(125), walkBudget: TimeSpan.FromMilliseconds(250)));

            lock (reached) Assert.Equal(paths.OrderBy(p => p), reached.OrderBy(p => p));
        }
        finally
        {
            MouseBatteryDevice.ReadCandidateHook = null;
        }
    }

    // A wedged interface must not cost the budget on every poll. The first abandon arms a
    // one-poll backoff, so the next poll skips the path entirely - and the poll after that reads
    // it again, because this is a backoff and not a blacklist: a wedged interface is routinely
    // one that was merely asleep.
    [Fact]
    public void WedgedPath_IsSkippedOnTheNextPoll_AndRetriedAfterIt()
    {
        string wedged = WalkPath("0b06", "col01", "walk6");
        string other = WalkPath("0b06", "col02", "walk6");
        var release = new ManualResetEventSlim(false);
        var seen = new List<string>();
        try
        {
            MouseBatteryDevice.ReadCandidateHook = (path, _) =>
            {
                lock (seen) seen.Add(path);
                if (path.Equals(wedged, StringComparison.OrdinalIgnoreCase)) release.Wait();
                return -1;
            };

            var budget = TimeSpan.FromMilliseconds(80);
            var walk = TimeSpan.FromMilliseconds(400);

            // Poll 1: the wedged path is read and abandoned, the other one is still reached.
            Assert.Equal(-1, Mouse(wedged, other).GetBatteryPercent(budget, walk));
            lock (seen) Assert.Equal(new[] { wedged, other }, seen);

            // The parked native call finally returns, so the in-flight registry is no longer what
            // keeps the path from being relaunched. Only the backoff is - which is the whole
            // point of the next two polls. Waited for rather than assumed: the reap is what
            // clears the entry, and a test that raced it would be measuring the wrong guard.
            release.Set();
            Assert.True(
                SpinWait.SpinUntil(() => !InFlightBatteryReads.IsPending(wedged), TimeSpan.FromSeconds(10)),
                "the abandoned read never completed");
            lock (seen) seen.Clear();

            // Poll 2: skipped. Nothing was launched for it at all.
            Assert.Equal(-1, Mouse(wedged, other).GetBatteryPercent(budget, walk));
            lock (seen) Assert.Equal(new[] { other }, seen);

            lock (seen) seen.Clear();

            // Poll 3: the backoff has elapsed and the interface is tried again.
            Assert.Equal(-1, Mouse(wedged, other).GetBatteryPercent(budget, walk));
            lock (seen) Assert.Contains(wedged, seen);
        }
        finally
        {
            MouseBatteryDevice.ReadCandidateHook = null;
            release.Set();
        }
    }

    // The backoff ladder and its ceiling, where they are arithmetic rather than timing: 1, 2, 4,
    // then BackoffCeilingPolls for as long as the path stays wedged. The ceiling is what makes
    // "always retried eventually" true - an unbounded doubling would blacklist the interface
    // after a few hours - and the reset on an answer is what keeps an interface that times out
    // once a month from accumulating its way to a skip while it is working.
    [Fact]
    public void WedgeBackoff_DoublesToTheCeiling_AndAnAnswerResetsIt()
    {
        const string pid = "0b07";
        string path = WalkPath(pid, "col01", "walk7");
        var live = new[] { path };

        WedgeTracker.BeginPoll(pid, live);
        WedgeTracker.RecordAbandoned(pid, path);
        // Armed immediately, so the rest of THIS walk cannot relaunch the path either.
        Assert.True(WedgeTracker.ShouldSkip(path));

        // One abandon buys one skipped poll.
        WedgeTracker.BeginPoll(pid, live);
        Assert.True(WedgeTracker.ShouldSkip(path));
        WedgeTracker.BeginPoll(pid, live);
        Assert.False(WedgeTracker.ShouldSkip(path));

        // Still wedged on the retry: two polls, then four.
        WedgeTracker.RecordAbandoned(pid, path);
        Assert.Equal(2, SkippedPolls(pid, path, live));
        WedgeTracker.RecordAbandoned(pid, path);
        Assert.Equal(4, SkippedPolls(pid, path, live));

        // And then the ceiling, which does not move however long the outage lasts.
        WedgeTracker.RecordAbandoned(pid, path);
        Assert.Equal(WedgeTracker.BackoffCeilingPolls, SkippedPolls(pid, path, live));
        WedgeTracker.RecordAbandoned(pid, path);
        Assert.Equal(WedgeTracker.BackoffCeilingPolls, SkippedPolls(pid, path, live));

        // An interface that answers is not wedged, whatever it did before.
        WedgeTracker.RecordAbandoned(pid, path);
        WedgeTracker.RecordAnswer(path);
        Assert.False(WedgeTracker.ShouldSkip(path));
    }

    // How many polls the path is actually skipped for from here, counted by ticking the clock
    // until it is readable again.
    static int SkippedPolls(string pid, string path, IReadOnlyList<string> live)
    {
        int polls = 0;
        while (true)
        {
            WedgeTracker.BeginPoll(pid, live);
            if (!WedgeTracker.ShouldSkip(path)) return polls;
            polls++;
            Assert.True(polls <= WedgeTracker.BackoffCeilingPolls, "backoff never elapsed");
        }
    }

    // A path discovery no longer returns is dropped, so this store cannot grow for the life of
    // the process - and a path that comes back is a different physical state which has not
    // earned a skip.
    [Fact]
    public void WedgeState_IsDroppedWhenTheInterfaceDisappears()
    {
        const string pid = "0b08";
        string path = WalkPath(pid, "col01", "walk8");

        WedgeTracker.BeginPoll(pid, new[] { path });
        WedgeTracker.RecordAbandoned(pid, path);
        Assert.True(WedgeTracker.ShouldSkip(path));

        // The mouse reconnects over the other transport and this path is gone.
        WedgeTracker.BeginPoll(pid, new[] { WalkPath(pid, "col02", "walk8") });
        Assert.False(WedgeTracker.ShouldSkip(path));
    }

    // An abandoned read must not spend a learned-channel strike. Three polls that measure
    // nothing are not three failed reads, and forgetting the channel on them would re-probe -
    // and possibly relearn - a device whose channel was never shown to have stopped working.
    //
    // The three polls also pin the no-relaunch rule: the first read is still parked inside HID
    // for all of them, so polls 2 and 3 launch nothing at all.
    [Fact]
    public void AbandonedRead_SpendsNoLearnedChannelStrike()
    {
        const string pid = "0b09";
        string path = WalkPath(pid, "col02", "walk9");
        var dir = Path.Combine(Path.GetTempPath(), "mm-tray-walk-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "config.ini");
        var release = new ManualResetEventSlim(false);
        var started = new ManualResetEventSlim(false);
        int launches = 0;
        try
        {
            var cfg = Config.Load(file);
            BatteryChannelMemory.Attach(cfg);
            var learned = new BatteryChannelAnswer("col02", BatteryChannelAnswer.Input90, 0x90);
            BatteryChannelMemory.Learn(pid, learned);

            MouseBatteryDevice.ReadCandidateHook = (_, _) =>
            {
                Interlocked.Increment(ref launches);
                started.Set();
                release.Wait();
                return 73;
            };

            for (int poll = 0; poll < 3; poll++)
            {
                var mouse = Mouse(path);
                Assert.Equal(-1, mouse.GetBatteryPercent(
                    perRead: TimeSpan.FromMilliseconds(80), walkBudget: TimeSpan.FromMilliseconds(400)));
                Assert.True(mouse.LastReadMeasuredNothing);
                // The abandoned read is still running, so the count below is about reads that
                // really started - waited for rather than assumed, because "the read never began"
                // and "the read began and was abandoned" are different things and only the second
                // one is what polls 2 and 3 are supposed to find.
                Assert.True(started.Wait(TimeSpan.FromSeconds(30)), "the first read never started");
                // Three polls, three nothings - and the channel is still remembered. The
                // three-strike forget counts measured failures only.
                Assert.Equal(learned, cfg.GetBatteryChannel(pid));
                Assert.Equal(learned, Config.Load(file).GetBatteryChannel(pid));
            }

            // One read was ever launched for this path. The second and third polls found it
            // still inside HID and refused to park another worker on it.
            Assert.Equal(1, Volatile.Read(ref launches));
        }
        finally
        {
            MouseBatteryDevice.ReadCandidateHook = null;
            release.Set();
            BatteryChannelMemory.Attach(null);
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    // Issue #124/#164's other half, now that discovery ranks the USB interface instead of
    // dropping it: a plugged-in mouse whose Bluetooth side answers nothing is read over the
    // cable. Before this the USB path was not a candidate at all and the mouse reported -2
    // forever while a live interface sat there answering.
    [Fact]
    public void UsbCandidate_IsReadWhenBluetoothAnswersNothing()
    {
        var found = DeviceRegistry.DiscoverFromPaths([Bt0269Col01, Bt0269Col02, Usb0269Col02]);
        var mouse = Assert.IsType<MouseBatteryDevice>(Assert.Single(found));
        try
        {
            MouseBatteryDevice.ReadCandidateHook = (path, _) =>
                path.Equals(Usb0269Col02, StringComparison.OrdinalIgnoreCase) ? 83 : -2;

            Assert.Equal(83, mouse.GetBatteryPercent(perRead: NoAbandon, walkBudget: NoAbandon));
            // And the interface that answered becomes the one the next poll reads first.
            Assert.Equal(Usb0269Col02, mouse.DevicePath);
        }
        finally
        {
            MouseBatteryDevice.ReadCandidateHook = null;
        }
    }

    // The three numbers, in one place, with the relationship between them.
    //
    // A whole read costs at most WalkBudget plus one CandidateReadBudget overrun: the budget is
    // checked BEFORE each launch, so the last candidate launched can still overrun by its own
    // per-read budget. That total has to stay under AdaptivePoller's own per-device guard, or
    // the poller abandons the device read a second time, throws away the sentinel the walk had
    // already measured, and parks another worker.
    //
    // The walk budget also has to be at least twice the per-read budget, or a single overrunning
    // read consumes the whole of it and the walk never launches a second candidate - which is
    // what BatteryWalkMemory's "every candidate within C-1 polls" bound rests on.
    [Fact]
    public void ReadBudgets_FitInsideThePollersOwnGuard()
    {
        Assert.Equal(TimeSpan.FromSeconds(1.5), MouseBatteryDevice.CandidateReadBudget);
        Assert.Equal(TimeSpan.FromSeconds(3), MouseBatteryDevice.WalkBudget);

        Assert.True(
            MouseBatteryDevice.WalkBudget + MouseBatteryDevice.CandidateReadBudget
                < AdaptivePoller.DeviceReadTimeout,
            "a walk must finish inside the poller's per-device guard");
        Assert.True(
            MouseBatteryDevice.WalkBudget >= MouseBatteryDevice.CandidateReadBudget * 2,
            "a walk must be able to launch at least two candidates");
    }
}
