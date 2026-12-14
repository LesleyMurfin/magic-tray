// SPDX-License-Identifier: MIT
using System.IO;
using Microsoft.Win32;

namespace MagicMouseTray;

// One learned battery answer for one PID: which collection of the device answered, which
// channel it answered over, and the report id that was used. Persisted as
// "battery_channel_<pid>=<collection>:<channel>:0x<rid>" so a mouse this app has already
// figured out is read with a single HID call instead of a probe walk on every poll.
//
// Keyed on PID plus collection TOKEN, never on the interface path: a path carries the
// Bluetooth MAC and the instance ids Windows re-mints on re-pairing, while "col02" is the
// same string across reboots, re-pairings and USB-versus-Bluetooth transports.
internal readonly record struct BatteryChannelAnswer(string Collection, string Channel, byte ReportId)
{
    // HID Input report 0x90 read with HidD_GetInputReport, percent at buf[2]. The vendor
    // collection channel (usage page 0xFF00, usage 0x0014).
    internal const string Input90 = "input90";
    // HID Feature report read with HidD_GetFeature at the id the descriptor declares for
    // Generic Device Controls (0x0006) Battery Strength (0x0020), percent at buf[1].
    internal const string Feature47 = "feature47";
    // The interface path carries no &col fragment at all - the 030D shape: one interface,
    // battery report on the mouse collection itself.
    internal const string NoCollection = "none";

    // The persisted form. Written by Config, read back by Parse, and quoted verbatim by the
    // user-run capture script, so all three agree on one spelling.
    internal string Value => $"{Collection}:{Channel}:0x{ReportId:X2}";

    // Defensive by contract: config.ini is a plain text file a user may edit and an older
    // build may have written. An unparseable, unknown-channel or unknown-collection value is
    // IGNORED - it must never throw and never take Config.Load down with it.
    internal static BatteryChannelAnswer? Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var parts = value.Split(':');
        if (parts.Length != 3) return null;
        var collection = NormalizeCollection(parts[0]);
        var channel = NormalizeChannel(parts[1]);
        var rid = ParseReportId(parts[2]);
        if (collection is null || channel is null || rid is null) return null;
        return new BatteryChannelAnswer(collection, channel, rid.Value);
    }

    // "none", or "col" followed by at least one digit. Anything else is a collection token
    // this app never wrote and cannot match against a live interface path.
    internal static string? NormalizeCollection(string? token)
    {
        var t = token?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(t)) return null;
        if (t == NoCollection) return NoCollection;
        if (!t.StartsWith("col", StringComparison.Ordinal) || t.Length == 3) return null;
        for (int i = 3; i < t.Length; i++)
            if (!char.IsAsciiDigit(t[i])) return null;
        return t;
    }

    internal static string? NormalizeChannel(string? token)
    {
        var t = token?.Trim().ToLowerInvariant();
        if (t == Input90) return Input90;
        if (t == Feature47) return Feature47;
        return null;
    }

    // Always hex, with or without the 0x prefix the app itself writes: a report id is only
    // ever quoted in hex in this project (0x90, 0x47), so "47" must not decode as 47 decimal.
    static byte? ParseReportId(string? token)
    {
        var t = token?.Trim();
        if (string.IsNullOrEmpty(t)) return null;
        if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) t = t[2..];
        return byte.TryParse(t, System.Globalization.NumberStyles.HexNumber,
            System.Globalization.CultureInfo.InvariantCulture, out var rid) ? rid : null;
    }
}

// Persists user settings to %APPDATA%\MagicMouseTray\config.ini.
// Start-with-Windows is stored in HKCU Run registry key (not Startup folder)
// because ProcessPath is available without install and needs no shortcut logic.
internal sealed class Config
{
    static readonly string ConfigPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "MagicMouseTray", "config.ini");

    const string RunKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    const string AppName = "MagicMouseTray";

    // The ini line SigningFixPriorHvci is written to, and the one an older
    // build wrote instead. Named once because Load matches on both.
    internal const string SigningFixPriorHvciKey = "signing_fix_prior_hvci";
    const string LegacyTurnedHvciOffKey = "signing_fix_turned_hvci_off";
    // The ini line SigningFixSentToFirmware is written to.
    internal const string SigningFixSentToFirmwareKey = "signing_fix_sent_to_firmware";

    internal int GlobalThreshold { get; private set; } = 10;
    // Percent picker: 10%, 5%, 1% going down. Time alerts are not a radio.
    internal static readonly int[] ThresholdChoices = { 10, 5, 1 };

    internal bool StartWithWindows { get; private set; }
    // Loaded from older config.ini files. Recycle is gone; the tray ignores this flag.
    internal bool EnableV3Recycle { get; private set; } = false;
    internal bool EnableThirdParty { get; private set; } = false;
    internal bool UpdateCheck { get; private set; } = true;
    // Set once the user has been sent to the repo to star it. Only drives the
    // tray label; the app never contacts GitHub to confirm the star.
    internal bool StarClicked { get; private set; } = false;
    // "A driver-signing fix is half-done on this PC." Written before the
    // elevated pass that ends in a restart (TrayApp.SetPendingSigningFix, the
    // one writer) and read once at startup, so the tray can offer to finish the
    // job after the trip to the firmware setup screen that the driver-signing
    // bullet under AGENTS.md "Hard product constraints" describes - Secure Boot
    // cannot be turned off from Windows, so the fix is necessarily split across
    // a reboot.
    // Cleared when the fix completes, when the revert runs, and when the user
    // declines to continue. It is a marker and not a queue: it says only that a
    // fix was started, never which steps are left - SigningFix.BuildPlan works
    // that out from fresh readings, so a stale marker can at worst produce one
    // "nothing to do" answer.
    internal bool SigningFixPending { get; private set; } = false;
    // "What Memory integrity read on this PC before this app turned it off."
    // Written at the moment the user accepts a plan whose steps include
    // DisableHvci, and cleared when the undo completes. It is the only evidence
    // the undo has that putting Memory integrity back is a restore rather than
    // a change the user never asked for: a PC that never configured it (no
    // scenario key at all - the common OEM state) and a PC whose owner turned
    // it off herself both read as "not on" afterwards and are indistinguishable
    // from a PC this fix touched.
    //
    // The READING and not a bool, because the fix also runs on a PC whose
    // Memory integrity could not be read at all. A bool could only say "we
    // turned it off", and the undo would then write Enabled=1 over a value
    // nobody ever measured and call it a restore. On / Unreadable are the two
    // values a forward run can record (SystemConfigChecker.AsPlanReading plans
    // the step for no others); null means this app has no record here.
    //
    // A forward run never overwrites an existing record: a second pass over a
    // PC this app already turned off would otherwise erase what the first pass
    // measured.
    internal SystemConfigChecker.HvciState? SigningFixPriorHvci { get; private set; }
    // "This app restarted this PC into its firmware setup screen as part of the
    // fix, so Secure Boot may be off because of it." Written when that restart
    // is accepted, cleared when the undo completes.
    //
    // It exists because of the one asymmetry in this feature: the fix can send
    // the user to the firmware screen, and the undo cannot bring Secure Boot
    // back - no OS API can - so the undo has to NAME that rather than claim it
    // put everything back. It is a record of this app's own action and never a
    // reading: whether Secure Boot is on right now is a separate question this
    // app answers only by reading it, and a PC whose owner turned Secure Boot
    // back on herself is one where this record is simply stale, which costs a
    // paragraph in a dialog and nothing else.
    internal bool SigningFixSentToFirmware { get; private set; } = false;
    // Lasting 0323 radio: kmdf | pathA | stock. PathA survives Mode A (no Apple LowerFilters).
    internal const string Driver0323Kmdf = "kmdf";
    internal const string Driver0323PathA = "pathA";
    internal const string Driver0323Stock = "stock";
    internal string? Driver0323 { get; private set; }
    readonly string _configPath;
    // config.ini key prefix for a learned battery answer, one line per PID.
    internal const string BatteryChannelKeyPrefix = "battery_channel_";
    // Learned battery answers by PID. Unlike every other setting here this one is written
    // from the POLL thread (the battery reader learns and forgets as devices answer), while
    // the rest of Config is written from the UI thread.
    //
    // _gate therefore covers THREE dictionaries, not one. Persist() enumerates _thresholds
    // and _deviceEnabled as well, and since Persist() can now run on the poll thread, every
    // writer of any of the three has to hold _gate - otherwise the enumeration throws into
    // the bare catch in Persist() and the whole save is dropped with no log line.
    // Still unguarded, and pre-existing: the READS in GetThreshold / IsDeviceEnabled, which
    // AdaptivePoller calls from the poll thread. That race predates the learned channel and
    // is not closed here, so do not read the lock below as a clean bill of health.
    readonly object _gate = new();
    readonly Dictionary<string, BatteryChannelAnswer> _batteryChannel = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, bool> _deviceEnabled = new(StringComparer.OrdinalIgnoreCase);
    // A private field, not an internal property: the lock rule above is the contract, and an
    // internal getter on a mutable dictionary hands any caller in the assembly an unguarded
    // write (config.Thresholds[pid] = n) that the `private set` cannot stop. The supported
    // shapes are GetThreshold to read and SetThreshold to write.
    readonly Dictionary<string, int> _thresholds = new(StringComparer.OrdinalIgnoreCase);

    Config(string? path = null) => _configPath = path ?? ConfigPath;

    internal static Config Load() => Load(ConfigPath);

    internal static Config Load(string path)
    {
        var cfg = new Config(path);
        if (!File.Exists(path)) return cfg;

        try
        {
            foreach (var line in File.ReadAllLines(path))
            {
                var eq = line.IndexOf('=');
                if (eq < 0) continue;
                var key = line[..eq].Trim();
                var val = line[(eq + 1)..].Trim();

                if (key == "threshold" && int.TryParse(val, out int t) && IsValid(t))
                    cfg.GlobalThreshold = t;
                else if (key.StartsWith("threshold_") && int.TryParse(val, out int t2) && IsValid(t2))
                    cfg._thresholds[key.Substring(10)] = t2;
                else if (key.StartsWith("enabled_") && bool.TryParse(val, out bool en))
                    cfg._deviceEnabled[key.Substring(8)] = en;
                else if (key == "start_with_windows" && bool.TryParse(val, out bool s))
                    cfg.StartWithWindows = s;
                else if (key == "enable_v3_recycle" && bool.TryParse(val, out bool r))
                    cfg.EnableV3Recycle = r;
                else if (key == "enable_third_party" && bool.TryParse(val, out bool tp))
                    cfg.EnableThirdParty = tp;
                else if (key == "update_check" && bool.TryParse(val, out bool uc))
                    cfg.UpdateCheck = uc;
                else if (key == "star_clicked" && bool.TryParse(val, out bool sc))
                    cfg.StarClicked = sc;
                else if (key == "signing_fix_pending" && bool.TryParse(val, out bool sfp))
                    cfg.SigningFixPending = sfp;
                else if (key == SigningFixSentToFirmwareKey && bool.TryParse(val, out bool sff))
                    cfg.SigningFixSentToFirmware = sff;
                else if (key == SigningFixPriorHvciKey)
                {
                    var prior = ParsePriorHvci(val);
                    if (prior is not null)
                        cfg.SigningFixPriorHvci = prior;
                }
                // A profile written by a build that recorded only a bool. That
                // bool was written exactly where the reading was On, so that is
                // what it migrates to, and an undo on that PC keeps working
                // across the upgrade. false and anything unparseable mean no
                // record, which is already the default.
                else if (key == LegacyTurnedHvciOffKey && bool.TryParse(val, out bool sfh))
                {
                    if (sfh && cfg.SigningFixPriorHvci is null)
                        cfg.SigningFixPriorHvci = SystemConfigChecker.HvciState.On;
                }
                else if (key == "driver_0323")
                {
                    var choice = ParseDriver0323(val);
                    if (choice is not null)
                        cfg.Driver0323 = choice;
                }
                else if (key.StartsWith(BatteryChannelKeyPrefix, StringComparison.Ordinal))
                {
                    var answer = BatteryChannelAnswer.Parse(val);
                    if (answer is not null)
                        cfg._batteryChannel[key[BatteryChannelKeyPrefix.Length..]] = answer.Value;
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Log($"CONFIG_LOAD_FAILED err=\"{ex.Message}\"");
        }
        return cfg;
    }

    internal int GetThreshold(string pid) => _thresholds.TryGetValue(pid, out var t) ? t : GlobalThreshold;

    internal bool IsDeviceEnabled(string pid) =>
        !_deviceEnabled.TryGetValue(pid, out var enabled) || enabled;

    // "Is there an explicit enabled_<pid> line for this PID?" - not what it says.
    // Absent means the device was never toggled here, which the repair planner
    // reads as "this PC does not own it" and stays quiet about. Same dictionary,
    // same case-insensitive keying as IsDeviceEnabled / SetDeviceEnabled.
    internal bool HasDeviceEnabledEntry(string pid) => _deviceEnabled.ContainsKey(pid);

    internal void SetDeviceEnabled(string pid, bool value)
    {
        // _gate, not because two UI callers race each other, but because Persist() enumerates
        // this dictionary and since the learned battery channel landed, Persist() also runs on
        // the poll thread (BatteryChannelMemory -> SetBatteryChannel -> Persist, off
        // AdaptivePoller.ReadBatteryGuarded's Task.Run). An unguarded write here throws out of
        // that enumeration and the bare catch in Persist swallows the whole save. Monitor is
        // reentrant, so the nested Persist() lock is free.
        //
        // Pinned: ConfigTests.SetDeviceEnabled_FromAnotherThread_CannotSwallowAConcurrentSave
        // fails if this lock is deleted. Without it the save is dropped in silence - config.ini
        // keeps its previous contents, nothing logs it and nothing retries it.
        lock (_gate)
        {
            _deviceEnabled[pid] = value;
            Persist();
        }
        Logger.Log($"CONFIG enabled pid={pid} val={value.ToString().ToLower()}");
    }

    internal void SetThreshold(string pid, int value)
    {
        if (!IsValid(value)) return;
        // Same reason as SetDeviceEnabled: Persist() enumerates _thresholds on the poll thread,
        // and an unguarded write here throws InvalidOperationException out of that enumeration
        // into the bare catch at the end of Persist(), which drops the entire save.
        //
        // Pinned: ConfigTests.SetThreshold_FromAnotherThread_CannotSwallowAConcurrentSave fails
        // if this lock is deleted.
        lock (_gate)
        {
            _thresholds[pid] = value;
            Persist();
        }
        Logger.Log($"CONFIG threshold pid={pid} val={value}");
    }

    internal void SetGlobalThreshold(int value)
    {
        if (!IsValid(value)) return;
        GlobalThreshold = value;
        Persist();
        Logger.Log($"CONFIG threshold val={value}");
    }

    internal void SetStartWithWindows(bool value)
    {
        StartWithWindows = value;
        Persist();
        ApplyStartup(value);
        Logger.Log($"CONFIG start_with_windows={value}");
    }

    internal void SetEnableV3Recycle(bool value)
    {
        EnableV3Recycle = value;
        Persist();
        Logger.Log($"CONFIG enable_v3_recycle={value}");
    }

    internal void SetEnableThirdParty(bool value)
    {
        EnableThirdParty = value;
        Persist();
        Logger.Log($"CONFIG enable_third_party={value}");
    }

    internal void SetStarClicked(bool value)
    {
        if (StarClicked == value) return;
        StarClicked = value;
        Persist();
        Logger.Log($"CONFIG star_clicked={value}");
    }

    // Same shape as SetStarClicked above, including the no-change early exit:
    // the marker is written moments before the PC restarts, and rewriting the
    // whole ini for a value that is already on disk would be one more chance to
    // be interrupted mid-write for nothing.
    internal void SetSigningFixPending(bool value)
    {
        if (SigningFixPending == value) return;
        SigningFixPending = value;
        Persist();
        Logger.Log($"CONFIG signing_fix_pending={value.ToString().ToLower()}");
    }

    // Same shape and the same reason for the early exit as SetSigningFixPending
    // above: it is written on the way to a restart.
    internal void SetSigningFixSentToFirmware(bool value)
    {
        if (SigningFixSentToFirmware == value) return;
        SigningFixSentToFirmware = value;
        Persist();
        Logger.Log($"CONFIG {SigningFixSentToFirmwareKey}={value.ToString().ToLower()}");
    }

    // Same shape and the same reason for the early exit as SetSigningFixPending
    // above: it is written on the way to a restart.
    internal void SetSigningFixPriorHvci(SystemConfigChecker.HvciState? value)
    {
        if (SigningFixPriorHvci == value) return;
        SigningFixPriorHvci = value;
        Persist();
        Logger.Log($"CONFIG {SigningFixPriorHvciKey}={PriorHvciText(value)}");
    }

    // config.ini is a plain text file a user may edit and an older build may
    // have written, so an unknown word is no record rather than a crash - the
    // same rule BatteryChannelAnswer.Parse follows. Case-insensitive because
    // the only thing that writes it is PriorHvciText below, and a hand-edited
    // "On" must not read differently from "on".
    internal static SystemConfigChecker.HvciState? ParsePriorHvci(string? value)
    {
        if (string.IsNullOrEmpty(value)) return null;
        foreach (var state in Enum.GetValues<SystemConfigChecker.HvciState>())
        {
            if (value.Equals(state.ToString(), StringComparison.OrdinalIgnoreCase))
                return state;
        }
        return null;
    }

    // "none" is written rather than an empty value so a profile that HAS no
    // record is distinguishable, in the file and in the log, from one whose
    // line was truncated.
    internal static string PriorHvciText(SystemConfigChecker.HvciState? value) =>
        value?.ToString() ?? "none";

    internal void SetDriver0323(string value)
    {
        var choice = ParseDriver0323(value);
        if (choice is null) return;
        Driver0323 = choice;
        Persist();
        Logger.Log($"CONFIG driver_0323={choice}");
    }

    internal static string? ParseDriver0323(string? value)
    {
        if (string.IsNullOrEmpty(value)) return null;
        if (value.Equals(Driver0323Kmdf, StringComparison.OrdinalIgnoreCase)) return Driver0323Kmdf;
        if (value.Equals(Driver0323PathA, StringComparison.OrdinalIgnoreCase)) return Driver0323PathA;
        if (value.Equals(Driver0323Stock, StringComparison.OrdinalIgnoreCase)) return Driver0323Stock;
        return null;
    }

    internal static bool IsPathALastingChoice(string? value) =>
        ParseDriver0323(value) == Driver0323PathA;

    // The learned battery answer for a PID, or null when this app has not figured that device
    // out yet - or has just forgotten a stale one.
    internal BatteryChannelAnswer? GetBatteryChannel(string pid)
    {
        lock (_gate)
            return _batteryChannel.TryGetValue(pid, out var answer) ? answer : null;
    }

    // True only when the stored answer actually CHANGED. The poll loop calls this after every
    // successful battery read - once every 30 seconds at the fastest - and config.ini must not
    // be rewritten on a tick that learned nothing new.
    internal bool SetBatteryChannel(string pid, BatteryChannelAnswer answer)
    {
        lock (_gate)
        {
            if (_batteryChannel.TryGetValue(pid, out var current) && current == answer) return false;
            _batteryChannel[pid] = answer;
            Persist();
        }
        Logger.Log($"CONFIG battery_channel pid={pid} val={answer.Value}");
        return true;
    }

    // True only when there was something to forget, so the caller logs one relearn, not one
    // per poll. The expected answer is passed in so a stale caller - an abandoned poll read
    // that outlived its cycle and spends its third strike late - cannot delete an answer
    // learned after it started.
    internal bool ClearBatteryChannel(string pid, BatteryChannelAnswer expected)
    {
        lock (_gate)
        {
            if (!_batteryChannel.TryGetValue(pid, out var current) || current != expected) return false;
            _batteryChannel.Remove(pid);
            Persist();
        }
        Logger.Log($"CONFIG battery_channel pid={pid} val=cleared");
        return true;
    }

    internal static bool IsValid(int t) => t is 10 or 5 or 1;

    // Locked: the battery reader persists a learned answer from the poll thread while the
    // menu persists a threshold from the UI thread, and two threads writing config.ini at
    // once would leave a half-written file behind. Monitor is reentrant, so the callers
    // above may hold _gate already - and they must, because the three foreach loops below
    // enumerate _thresholds, _deviceEnabled and _batteryChannel. A write to any of them from
    // another thread mid-enumeration throws InvalidOperationException into the catch below,
    // which drops the entire save silently.
    void Persist()
    {
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_configPath)!);
                var lines = new List<string>
                {
                    $"threshold={GlobalThreshold}",
                    $"start_with_windows={StartWithWindows.ToString().ToLower()}",
                    $"enable_v3_recycle={EnableV3Recycle.ToString().ToLower()}",
                    $"enable_third_party={EnableThirdParty.ToString().ToLower()}",
                    $"update_check={UpdateCheck.ToString().ToLower()}",
                    $"star_clicked={StarClicked.ToString().ToLower()}",
                    $"signing_fix_pending={SigningFixPending.ToString().ToLower()}",
                    $"{SigningFixPriorHvciKey}={PriorHvciText(SigningFixPriorHvci)}",
                    $"{SigningFixSentToFirmwareKey}="
                        + SigningFixSentToFirmware.ToString().ToLower()
                };
                if (!string.IsNullOrEmpty(Driver0323))
                    lines.Add($"driver_0323={Driver0323}");
                foreach (var kv in _thresholds)
                    lines.Add($"threshold_{kv.Key}={kv.Value}");
                foreach (var kv in _deviceEnabled)
                    lines.Add($"enabled_{kv.Key}={kv.Value.ToString().ToLower()}");
                foreach (var kv in _batteryChannel)
                    lines.Add($"{BatteryChannelKeyPrefix}{kv.Key}={kv.Value.Value}");
                File.WriteAllLines(_configPath, lines);
            }
            catch { }
        }
    }

    static void ApplyStartup(bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (key is null) return;
            if (enable)
                key.SetValue(AppName, Environment.ProcessPath ?? string.Empty);
            else
                key.DeleteValue(AppName, throwOnMissingValue: false);
        }
        catch { }
    }
}

// The one-shot self-start that makes the firmware leg of the driver-signing
// fix finishable at all.
//
// The fix is necessarily split across a restart - Secure Boot is firmware and
// no program can turn it off from inside Windows - and the half that matters
// is the half AFTER it. That half can only be offered by a tray that is
// running when Windows comes back, and on a default install nothing starts
// one: Config.StartWithWindows is off unless the user ticked it, and the
// winget manifests set nothing. Without this, a user who followed every
// instruction ended up with Secure Boot off, BitLocker's one-shot suspend
// spent, the fix not applied and no question ever asked - while four separate
// texts promised the tray would come back and finish the job.
//
// RunOnce and not Run: Windows deletes the value as it runs it, so it cannot
// outlive the one boot it exists for, and it never becomes a startup entry the
// user did not ask for. Under HKCU and with no elevation of any kind - the
// tray starts as the user, like any other RunOnce entry, and then ASKS. That
// question is the line between automated and silent, and a scheduled task or
// an elevated runner would cross it.
//
// Config.StartWithWindows is untouched by all of this: it is the user's own
// persistent setting and this is one boot's worth of a sequence she confirmed.
internal static class SigningResumeStartup
{
    internal const string RunOnceKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce";

    // Its own name, never the one Config.ApplyStartup writes under Run: these
    // are two different promises with two different lifetimes, and a shared
    // name would let the one-shot delete the user's own setting.
    internal const string ValueName = "MagicMouseTrayFinishSigningFix";

    // Quoted, because this is a RunOnce command line and not a path: the
    // default install directory has a space in it.
    internal static string? Command() =>
        string.IsNullOrEmpty(Environment.ProcessPath) ? null : "\"" + Environment.ProcessPath + "\"";

    /// <summary>
    /// Writes or removes the one-shot entry. Returns what actually happened, so
    /// the caller logs a result rather than an intention.
    /// </summary>
    /// <param name="userRoot">
    /// HKCU by default. Tests pass a key of their own: the whole point of this
    /// method is the exact value it writes under the exact subkey, and that is
    /// only pinnable against a registry it is allowed to write to.
    /// </param>
    internal static bool Apply(bool register, RegistryKey? userRoot = null)
    {
        try
        {
            var root = userRoot ?? Registry.CurrentUser;
            using var key = root.CreateSubKey(RunOnceKey, writable: true);
            if (key is null)
                return false;
            if (!register)
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
                return true;
            }
            var command = Command();
            if (command is null)
                return false;
            key.SetValue(ValueName, command, RegistryValueKind.String);
            return true;
        }
        catch (Exception ex)
        {
            Logger.Log($"SIGNING_FIX_SELFSTART_FAILED register={register} err=\"{ex.Message}\"");
            return false;
        }
    }
}
