// Discovers all connected Apple HID battery devices by scanning the HID device interface list.
// Returns a fresh snapshot per call — no caching. AdaptivePoller drives the poll cadence.

namespace MagicMouseTray;

internal static class DeviceRegistry
{
    /// <summary>
    /// Scans all present HID interfaces and returns one IBatteryDevice per matched Apple device.
    /// Matching priority: mouse VID/PID checked first, then keyboard VID/PID.
    /// </summary>
    public static IReadOnlyList<IBatteryDevice> Discover(bool enableThirdParty = false)
        => DiscoverFromPaths(HidNative.EnumerateHidPaths(), enableThirdParty);

    // Test hook - same classify rules as Discover, no live HID scan.
    internal static IReadOnlyList<IBatteryDevice> DiscoverFromPaths(
        IEnumerable<string> paths, bool enableThirdParty = false)
    {
        var matched = new List<(string Path, IBatteryDevice Device)>();
        foreach (var path in paths)
        {
            var device = TryClassify(path, enableThirdParty);
            if (device is not null)
                matched.Add((path, device));
        }

        // One entry per physical device. After a USB-C charge Windows leaves phantom
        // HID\VID_05AC&PID_xxxx&MI_yy&COLzz interfaces behind (live: all CM_PROB_PHANTOM);
        // they still answer HidD_GetInputReport, with a zero percent byte, so the same
        // Magic Mouse was listed twice and the dead cable interface reported a false 0%.
        // Prefer the live Bluetooth interface - but for a MOUSE, prefer is now all it means:
        // the USB path is appended as a lower-priority read candidate instead of being dropped.
        // Dropping it was right only while discovery emitted one readable interface per PID;
        // since a mouse is handed all of its collections as ordered candidates there is no
        // reason left to throw a LIVE transport away, and throwing it away is how a genuinely
        // plugged-in mouse whose Bluetooth side is stale read nothing at all. The false 0% that
        // motivated the drop cannot come back from a candidate: a phantom answers [90 xx 00] and
        // ParseRid90Percent rejects a zero percent byte (MinValidPercent), so the phantom can
        // only ever contribute -2, which loses to any real percentage the Bluetooth side has.
        // And the extra candidates cannot cost an unbounded amount of time, because the walk
        // that reads them is bounded: MouseBatteryDevice.WalkBudget plus at most one
        // MouseBatteryDevice.CandidateReadBudget overrun, whatever the candidate count.
        //
        // What this pass may NOT do is throw away the other COLLECTIONS of a surviving
        // mouse. A v1/v2 mouse has no collection gate at all (the col02 gate below is
        // keyboards only, and Is0323BatteryCollectionPath is scoped to the v3), so keeping
        // the first path per PID meant that whichever collection Windows enumerated first
        // won and the rest were discarded as if they were cable phantoms. If the winner
        // was the pointer collection the mouse reported no battery forever, and
        // AdaptivePoller's best-of-collections collapse could never fire because discovery
        // had already collapsed the PID (issues #124 and #164: two testers' Magic Mouse v2
        // found no battery on the Boot Camp route). So: group the survivors by PID, and hand a
        // mouse ALL of its collections as ordered read candidates. Exactly one
        // IBatteryDevice per PID still leaves this method, which is what the poller, the
        // tray menu and the alert policy assume.
        var order = new List<string>();
        var groups = new Dictionary<string, List<(string Path, IBatteryDevice Device)>>(
            StringComparer.OrdinalIgnoreCase);

        foreach (var (path, device) in matched)
        {
            var pid = ExtractPid(path);

            if (!groups.TryGetValue(pid, out var group))
            {
                group = [];
                groups[pid] = group;
                order.Add(pid);
            }
            group.Add((path, device));
        }

        var results = new List<IBatteryDevice>(order.Count);
        foreach (var pid in order)
        {
            var group = groups[pid];
            bool hasBluetooth = group.Exists(g => IsBluetoothTransportPath(g.Path));

            // Keyboards (and the flag-gated Logitech path) keep the old rule whole: one path per
            // PID, Bluetooth preferred, the rest logged as duplicates and dropped. A keyboard is
            // already gated to col02, so a second path there is a genuine duplicate interface,
            // not another read channel, and there is nothing for a candidate list to choose
            // between.
            if (group[0].Device is not MouseBatteryDevice)
            {
                IBatteryDevice? keep = null;
                foreach (var (path, device) in group)
                {
                    bool bluetooth = IsBluetoothTransportPath(path);
                    if (keep is null && (bluetooth || !hasBluetooth))
                    {
                        keep = device;
                        continue;
                    }
                    Logger.Log($"DISCOVER_SKIP_DUPLICATE pid={pid} transport={(bluetooth ? "bt" : "usb")} path={path}");
                }
                results.Add(keep ?? group[0].Device);
                continue;
            }

            if (group.Count == 1)
            {
                results.Add(group[0].Device);
                continue;
            }

            // Bluetooth collections first, in discovery order, then the USB ones. The order IS
            // the priority: the walk reads candidate 0 first and only falls through to the rest
            // when nothing answers, so a live Bluetooth mouse still costs exactly one read and
            // a charge-cable phantom is only ever reached when the Bluetooth side said nothing.
            var candidates = new List<string>(group.Count);
            foreach (var (path, _) in group)
                if (IsBluetoothTransportPath(path)) candidates.Add(path);
            foreach (var (path, _) in group)
            {
                if (IsBluetoothTransportPath(path)) continue;
                if (hasBluetooth)
                    Logger.Log($"DISCOVER_USB_LAST pid={pid} transport=usb path={path} (bluetooth present for this PID; kept as a lower-priority read candidate, not dropped)");
                candidates.Add(path);
            }

            var mouse = (MouseBatteryDevice)group[0].Device;
            // Logged once per multi-collection mouse (never for the single-path common case,
            // which would be 30s noise): this one line is what makes the next #124-style
            // report readable, because it says which interfaces the read may choose from.
            Logger.Log($"DISCOVER_CANDIDATES pid={pid} n={candidates.Count} primary={candidates[0]} also={string.Join('|', candidates.GetRange(1, candidates.Count - 1))}");
            results.Add(new MouseBatteryDevice(candidates, mouse.DeviceName, mouse.Kind));
        }
        return results;
    }

    // A Bluetooth / HID-over-GATT interface carries the BT service GUID plus the
    // "_vid&<bt-vid>_pid&<pid>" form, e.g.
    // \\?\hid#{00001124-0000-1000-8000-00805f9b34fb}_vid&0001004c_pid&0323&col02#...
    // 0001004C = Bluetooth SIG Apple vendor id, 000205AC = USB-IF Apple vendor id over BT.
    static readonly string[] BluetoothVidForms = ["_vid&0001004c_", "_vid&000205ac_"];

    internal static bool IsBluetoothTransportPath(string path)
    {
        if (string.IsNullOrEmpty(path)) return false;
        if (!path.Contains("_pid&", StringComparison.OrdinalIgnoreCase)) return false;
        return Array.Exists(BluetoothVidForms,
            form => path.Contains(form, StringComparison.OrdinalIgnoreCase));
    }

    // A USB interface carries the "vid_xxxx&pid_yyyy" form (plus mi_/col for the
    // charge-cable phantoms), e.g. \\?\hid#vid_05ac&pid_0323&mi_01&col02#...
    internal static bool IsUsbTransportPath(string path)
    {
        if (string.IsNullOrEmpty(path)) return false;
        return path.Contains("vid_", StringComparison.OrdinalIgnoreCase)
            && path.Contains("pid_", StringComparison.OrdinalIgnoreCase);
    }

    // iPhone Hands-Free / HFP exposes a WMI battery (live 60%) that is not the mouse.
    internal static bool IsHandsFreeOrIphonePath(string path)
    {
        if (string.IsNullOrEmpty(path)) return false;
        return path.Contains("bthhfenum", StringComparison.OrdinalIgnoreCase)
            || path.Contains("hands-free", StringComparison.OrdinalIgnoreCase)
            || path.Contains("handsfree", StringComparison.OrdinalIgnoreCase)
            || path.Contains("bthhf", StringComparison.OrdinalIgnoreCase)
            || path.Contains("iphone", StringComparison.OrdinalIgnoreCase);
    }

    // Live 0323 battery is COL02 Input 0x90. COL01 is pointer (no wheel 0x0038).
    internal static bool Is0323BatteryCollectionPath(string path)
    {
        if (string.IsNullOrEmpty(path)) return false;
        if (ExtractPid(path) != "0323") return false;
        return path.Contains("col02", StringComparison.OrdinalIgnoreCase);
    }

    static IBatteryDevice? TryClassify(string path, bool enableThirdParty)
    {
        if (IsHandsFreeOrIphonePath(path))
            return null;

        // Magic Mouse — check all variants
        foreach (var entry in MouseBatteryDevice.KnownMice)
        {
            if (path.Contains(entry.VidPattern, StringComparison.OrdinalIgnoreCase) &&
                path.Contains(entry.PidPattern, StringComparison.OrdinalIgnoreCase))
            {
                if (entry.Kind == DeviceKind.MagicMouseV3 && !Is0323BatteryCollectionPath(path))
                    return null;
                return new MouseBatteryDevice(path, entry.DisplayName, entry.Kind);
            }
        }

        // B2 (experimental, flag-gated): directly-connected Logitech HID++ devices ONLY.
        // Checked BEFORE the keyboard col02 gate below: Logitech HID paths have no col02
        // collection, so gating on col02 first would make this branch unreachable. The
        // VID 046d match keeps it from interfering with Apple-keyboard classification.
        // Unifying/Bolt RECEIVERS are intentionally excluded — they require per-device-index
        // (1-6) addressing, not 0xFF; reading them is out of scope.
        if (enableThirdParty
            && path.Contains("vid_046d", StringComparison.OrdinalIgnoreCase)
            && !IsLogitechReceiver(path))
            return new LogitechBatteryDevice(path);

        // Magic Keyboard — col02 only (col01=keyboard, col03=consumer+vendor; battery cap is on col02).
        // Filtering here prevents 3 instances per physical keyboard (one per collection).
        if (!path.Contains("col02", StringComparison.OrdinalIgnoreCase)) return null;
        foreach (var entry in KeyboardBatteryDevice.KnownKeyboards)
        {
            if (path.Contains(entry.VidPattern, StringComparison.OrdinalIgnoreCase) &&
                path.Contains(entry.PidPattern, StringComparison.OrdinalIgnoreCase))
                return new KeyboardBatteryDevice(path, entry.DisplayName);
        }

        return null;
    }

    // Known Logitech receiver PIDs (Unifying / Bolt / nano variants). Receivers are excluded
    // from B2 because battery must be queried per paired device index, not at 0xFF.
    static readonly string[] LogitechReceiverPids = ["c52b", "c548", "c531", "c52f", "c534"];

    static bool IsLogitechReceiver(string path) =>
        Array.Exists(LogitechReceiverPids, pid => path.Contains(pid, StringComparison.OrdinalIgnoreCase));

    internal static string ExtractPid(string path)
    {
        int idx = path.IndexOf("pid_", StringComparison.OrdinalIgnoreCase);
        if (idx < 0) idx = path.IndexOf("pid&", StringComparison.OrdinalIgnoreCase);
        if (idx >= 0 && idx + 8 <= path.Length) return path.Substring(idx + 4, 4).ToLowerInvariant();
        return "0000";
    }
}
