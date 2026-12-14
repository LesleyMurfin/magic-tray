// SPDX-License-Identifier: MIT
namespace MagicMouseTray;

// Every word the user reads about the battery flip, and nothing else: no
// WinForms, no registry, no process. ModeFlip owns the cycle and produces a
// ModeFlipResult; this file turns that result into sentences, so the wording
// can be tested off-device and a new ModeFlipOutcome cannot ship unworded.
//
// Three rules shape all of it, and they are the repo's rules, not style:
//
//   1. The cost is stated BEFORE consent. The flip stops the pointer and the
//      wheel for a few seconds and costs one administrator approval. A user
//      who only learns that after clicking has been misled, so OfferText says
//      it in the dialog that asks.
//   2. A restore is never claimed unless ModeFlip verified it, and the mouse
//      was seen in scroll mode afterwards. ModeFlipResult.RestoredToModeB is
//      the first half and ModeFlipResult.Observed the second, and only both
//      together produce "the mouse is back in scroll mode". A setting that is
//      provably back on a mouse that was not on the bus to be looked at earns
//      the honest middle, never the confirmation - and the middle says only
//      that, never a guess at why the mouse was not there.
//   3. The dangerous branch leads with the danger. RestoreFailed means the
//      wheel may be dead right now, so that sentence is the first line and the
//      one-click fix is its own paragraph, never a clause inside prose.
//
// ModeFlipResult.Detail is deliberately not shown here. It is the terse
// transcript line (ModeFlip.DetailFor) meant for debug.log, and it names
// registry values; the user-facing text says the same thing in plain words.
//
// Vocabulary, fixed here and matched by docs/ENABLE-DISABLE.md:
//   "battery mode"  the shape where the percent is readable and scroll is dead
//   "scroll mode"   the resting shape where scroll works and the percent is not
// The internal Mode A / Mode B names never reach the screen.
internal static class ModeFlipView
{
    // The label of the recovery action, named in every text that tells the user
    // to take it, and the same string the tray menu item carries - so the
    // sentence "use X" and the item the user hunts for cannot drift apart.
    internal const string RestoreItemLabel = "Restore scroll mode";

    // What OK will do, and what the tray guarantees afterwards. Shared by the
    // before-the-flip offer and by the startup recovery offer so the promise is
    // worded once.
    const string RestorePromise =
        "One administrator approval, and Magic Tray puts back the exact setting it recorded "
        + "before it started and then checks that scrolling is back.";

    // The end state a verified restore earns. Nothing else may say this.
    const string ScrollConfirmed =
        "The mouse is back in scroll mode. Magic Tray re-read the setting and checked the mouse "
        + "itself, so that is confirmed rather than assumed.";

    // The end state for a restore whose setting is provably back while the
    // mouse itself was not on the bus to be looked at. Two opposite mistakes
    // are available here - frightening a user whose restore landed, and
    // claiming a confirmation that nothing confirmed - and this makes neither.
    //
    // It also names no cause. "Not on the bus" is the whole measurement: a
    // mouse switched off reaches it, and so does one that is powered on and
    // connected while Windows is still rebuilding the connection, which the
    // check's budget routinely ends before. Telling that user the mouse is
    // switched off is the same invented cause this file exists to refuse.
    const string ScrollSetBack =
        "The setting that puts this mouse back is in place again, exactly as it was before. "
        + "Magic Tray could not look at the mouse itself to double-check: the mouse was not on "
        + "the Bluetooth connection when it looked.";

    // The fix, as its own paragraph, plus the hand route if it fails too. The
    // pair-again route is the measured last resort from docs/ENABLE-DISABLE.md.
    const string FixItNow =
        "Put it back now: use \"" + RestoreItemLabel + "\" on this mouse in the tray menu. "
        + RestorePromise
        + "\n\nIf that does not work either: open Windows Settings -> Bluetooth & devices, "
        + "remove this mouse, switch it off and on again, then add it back.";

    // The end state for an unverified restore on an outcome whose headline is
    // something else (no reading, or a reading with a shaky restore). Still
    // leads with the danger inside its own paragraph.
    //
    // Worded so that it does not contain ScrollConfirmed's phrase "is back in
    // scroll mode" as a substring: a negated sentence that quotes the success
    // wording is one careless search away from being read as success, by a
    // skimming user and by a test alike.
    const string ScrollInDoubt =
        "Scrolling may be dead right now: Magic Tray could not confirm this mouse came back out "
        + "of battery mode.\n\n" + FixItNow;

    /// <summary>
    /// The device-row item the user clicks to ask for a reading. Worded as an
    /// action that costs something, not as a battery display: a passive-looking
    /// "Battery" row would be clicked by someone who did not expect their
    /// pointer to stop.
    /// </summary>
    internal static string MenuItemLabel() =>
        "Read battery now - stops the mouse for 10-20 seconds...";

    /// <summary>
    /// The confirmation shown BEFORE anything is flipped. Every cost the user
    /// is about to pay is on this screen: the pause, the single approval, and
    /// the promise that the tray always puts the mouse back.
    /// </summary>
    internal static string OfferText(string pid)
    {
        var device = string.IsNullOrEmpty(pid) ? "this Magic Mouse" : $"this Magic Mouse ({pid})";
        return $"Read the battery level of {device}?\n\n"
            + "This mouse cannot report its battery level and work as a mouse at the same time, "
            + "so Magic Tray has to switch it over for a moment and then switch it back.\n\n"
            + "What that costs:\n\n"
            + "- The pointer and scrolling stop for 10-20 seconds while Windows rebuilds the "
            + "connection. That is expected and it is not a fault.\n"
            + "- Windows asks you to approve one administrator prompt. That one approval covers "
            + "the whole reading, start to finish.\n"
            + "- Magic Tray always puts the mouse back into scroll mode afterwards, checks that "
            + "it is back, and tells you plainly if that check ever fails.\n\n"
            + "Nothing is installed or removed, the mouse stays paired, and the driver you chose "
            + "for it does not change.\n\n"
            + "OK takes the reading. Cancel changes nothing.";
    }

    /// <summary>
    /// The confirmation shown BEFORE "Restore scroll mode" runs, by rule 1,
    /// worded on what the click is actually going to cost. With a setting
    /// recorded to put back that is exactly what the flip costs - one
    /// administrator approval, one setting written, one device restart with
    /// the pointer gone while Windows rebuilds the connection - and it used
    /// to charge all three on a single click with nothing on screen.
    /// </summary>
    /// <param name="hasRecordedSetting">
    /// <see cref="ModeFlip.HasRecordedRestore"/>: is there a recorded setting
    /// this restore can put back? Without one, RestoreModeB reads the mouse
    /// and reports - it elevates nothing, writes nothing and restarts
    /// nothing - so naming those three costs anyway would talk a user whose
    /// wheel may already be dead out of a look that costs them nothing.
    /// </param>
    /// <remarks>
    /// Deliberately not <see cref="OfferText"/>: that one promises a battery
    /// level this command never takes. Deliberately not
    /// <see cref="StartupRestoreOffer"/> either - that is shown because
    /// scrolling may ALREADY be dead, which is a different thing to tell a
    /// user who is about to stop a mouse that is working right now.
    ///
    /// By rule 2 neither branch promises an end state: nothing has run yet,
    /// so the only honest wording is what the attempt will do and check.
    /// </remarks>
    internal static string RestoreOfferText(bool hasRecordedSetting) =>
        hasRecordedSetting
        ? "Put this mouse back in scroll mode?\n\n"
            + RestorePromise + "\n\n"
            + "What that costs:\n\n"
            + "- Windows restarts the device to apply the setting, so the pointer and scrolling "
            + "stop for a few seconds. That is expected and it is not a fault.\n"
            + "- Nothing is installed or removed, the mouse stays paired, and the driver you "
            + "chose for it does not change.\n\n"
            + "OK puts it back. Cancel changes nothing."
        : "Check this mouse and put it back in scroll mode?\n\n"
            + "Magic Tray has no setting recorded for this mouse, so there is nothing stored to "
            + "put back. It will look at the mouse and tell you what it finds: whether scrolling "
            + "is on, and if it is not, how to get it back by hand.\n\n"
            + "What that costs: nothing. No administrator approval is asked for, no setting is "
            + "written and the device is not restarted, so the pointer and scrolling do not "
            + "stop.\n\n"
            + "OK takes the look. Cancel changes nothing.";

    /// <summary>
    /// What the user sees once the cycle has finished, one branch per
    /// <see cref="ModeFlipOutcome"/>.
    /// </summary>
    /// <remarks>
    /// A statement switch with no default arm: every member is named, and a
    /// member added later falls to the throw instead of being absorbed by a
    /// catch-all that would ship it unworded. ModeFlipViewTests drives
    /// Enum.GetValues, so that throw is a build-time-red test, not a surprise
    /// in front of a user. (A switch EXPRESSION cannot be used here: C# reports
    /// CS8524 for the unnamed-enum-value case even when every member is
    /// covered, and this project builds warning-free.)
    /// </remarks>
    internal static string ResultText(ModeFlipResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        switch (result.Outcome)
        {
            case ModeFlipOutcome.Ok:
                // RestoreModeB() also returns Ok, with no percent to report.
                return result.Percent >= 0
                    ? $"Battery: {DeviceCapability.BatteryLabel(result.Percent)}\n\n"
                        + RestoreTail(result)
                    : ScrollHeadline(result) + "\n\n" + RestoreTail(result);

            case ModeFlipOutcome.NotPathA:
                // Nothing was elevated and nothing was written, so there is no
                // restore to report either way.
                return "No reading was taken, and nothing was changed.\n\n"
                    + "This mouse only needs the switch-over while it is on the patched Apple "
                    + "driver, and it is not on that driver now. On the KMDF driver the battery "
                    + "level arrives on its own, with no pause and no approval.";

            case ModeFlipOutcome.NoInstances:
                return "No reading was taken, and nothing was changed.\n\n"
                    + "Windows has no live Bluetooth connection to this mouse right now, so there "
                    + "was nothing to read from.\n\n"
                    + "Switch the mouse on, give it a moment to reconnect, then ask again.";

            case ModeFlipOutcome.FlipFailed:
                return "No battery level was read.\n\n"
                    + "The mouse did not finish switching over in the time allowed, so it never "
                    + "got as far as reporting a level.\n\n"
                    + RestoreTail(result)
                    + "\n\nYou can ask again later. The battery level is also readable without "
                    + "any of this on the KMDF driver.";

            case ModeFlipOutcome.BatteryUnreadable:
                // The switch-over worked; the mouse simply sent nothing. An idle
                // mouse legitimately does that, so this is unknown, not a fault,
                // and with RestoredToModeB it must not read as a failed restore.
                return "No battery level was read.\n\n"
                    + "The mouse switched over, but it sent no battery level back before the time "
                    + "allowed ran out. A mouse that has been sitting still often sends nothing.\n\n"
                    + RestoreTail(result)
                    + "\n\nMove the mouse around for a few seconds, then ask again.";

            case ModeFlipOutcome.RestoreFailed:
                // The one branch where the user has to act. Danger first, fix
                // second, everything else after.
                return "Scrolling may be dead right now.\n\n"
                    + "Magic Tray took this mouse out of scroll mode to read its battery and could "
                    + "not confirm it got back. It will not tell you the mouse is fine when it "
                    + "cannot see that it is.\n\n"
                    + FixItNow
                    + (result.Percent >= 0
                        ? $"\n\nThe battery level it did manage to read was {result.Percent}%."
                        : "");

            case ModeFlipOutcome.Cancelled:
                // What a refused prompt proves is that nothing was written -
                // not where the mouse is. This branch is also reached from the
                // standalone restore, where the mouse is in battery mode and
                // stays there, so "it never left scroll mode" would tell a
                // user with a dead wheel the opposite of what they can see.
                // Only a mouse actually observed in scroll mode gets that
                // reassurance; one observed split gets the fix.
                return "No reading was taken, and nothing was changed.\n\n"
                    + "The administrator prompt was not approved, so no setting was written and "
                    + "the mouse was not restarted."
                    + (result.Observed == ModeBObservation.InModeA
                        ? "\n\nThis mouse is in the mode where it reports its battery level and "
                            + "its scroll wheel does not work.\n\n" + FixItNow
                        : "\n\nAsk for the reading again whenever you want it.");

            case ModeFlipOutcome.StrandedInModeA:
                // The wheel is dead NOW, so the refusal vocabulary would be a
                // lie, and the one-click restore has no recorded setting to
                // put back - naming it would send the user to a button that
                // cannot work. The route that does work is the measured one
                // from docs/ENABLE-DISABLE.md.
                return "Scrolling is dead right now.\n\n"
                    + "This mouse is in the mode where it reports its battery level and its scroll "
                    + "wheel does not work, and Magic Tray has no record of what this mouse looked "
                    + "like before, so it cannot put it back for you.\n\n"
                    + "How to fix it: open Windows Settings -> Bluetooth & devices, remove this "
                    + "mouse, switch it off and on again, then add it back. Windows rebuilds the "
                    + "connection from scratch and scrolling comes back with it.";

            case ModeFlipOutcome.CycleInFlight:
                // Another reading holds this mouse: its setting is already
                // rewritten and its elevated step is still running, so every
                // reassurance the cancelled branch gives is false here.
                return "A battery reading is already under way on this mouse.\n\n"
                    + "That reading has switched the mouse over and has not finished yet. Starting "
                    + "a second one now would leave two of them changing the same mouse at the "
                    + "same time.\n\n"
                    + "Wait for the one in progress to finish - it takes 10-20 seconds - and it "
                    + "will report what it found and put the mouse back.";

            case ModeFlipOutcome.DriverChanged:
                // Three different refusals land here (ModeFlip
                // .RestorePreflightOutcome) and the text may not assert any one
                // of them: another driver bound now, a different driver chosen
                // since, or the recorded driver no longer installed. What is
                // true of all three is that the recording no longer describes
                // this mouse - and that it was kept, which is the only reason
                // the startup offer stops asking.
                return "No reading was taken, and nothing was changed.\n\n"
                    + "Magic Tray recorded what to put back for this mouse while it was set up "
                    + "with one driver, and that recording no longer describes it: a different "
                    + "driver is in use, or you have chosen a different one since, or the driver "
                    + "the recording was made under is no longer installed. Putting that recorded "
                    + "setting back would bind a driver you did not choose, so Magic Tray refused "
                    + "to write it.\n\n"
                    + "The recording is kept. If you go back to the driver it was made under, the "
                    + "one-click restore works again.\n\n"
                    + "If scrolling is not working on the driver you are using now: open Windows "
                    + "Settings -> Bluetooth & devices, remove this mouse, switch it off and on "
                    + "again, then add it back.";
        }

        throw new ArgumentOutOfRangeException(
            nameof(result), result.Outcome, "ModeFlipOutcome has no user-facing text");
    }

    /// <summary>
    /// Shown at launch while <see cref="ModeFlip.StaleModeAOnStartup"/> is
    /// true: an earlier reading was never confirmed finished, which means the
    /// mouse may still be parked in the shape where its wheel does not work.
    /// </summary>
    internal static string StartupRestoreOffer() =>
        "Scrolling may be dead right now.\n\n"
        + "A battery reading on your Magic Mouse did not finish last time. That reading switches "
        + "the mouse into a mode where its scroll wheel does not work, and Magic Tray never got "
        + "to confirm the mouse was switched back.\n\n"
        + "OK puts it back in one click. " + RestorePromise + "\n\n"
        + "Cancel leaves the mouse as it is. Magic Tray will offer this again next time it starts.";

    // "Scrolling is back on" is a claim about the MOUSE, so it is only made
    // when the mouse was seen in scroll mode. A setting that went back on a
    // mouse nobody could look at gets the weaker headline to match its tail.
    // The observation alone decides it: every outcome that reaches here has
    // already been demoted to RestoreFailed unless the recorded setting was
    // confirmed back (ModeFlip.ReadBatteryViaFlipCore), so re-testing that
    // flag could only weaken a headline the mouse itself has earned.
    static string ScrollHeadline(ModeFlipResult result) =>
        result.Observed == ModeBObservation.InModeB
            ? "Scrolling is back on."
            : "Scrolling should be back on.";

    // Rule 2 in one place, over both halves of the end state, so no branch
    // above can promise a restore the cycle did not actually check: the
    // recorded setting back AND the mouse seen in scroll mode earns the
    // confirmation; the setting back with no mouse to look at earns the honest
    // middle; a mouse still seen in battery mode earns the warning, because a
    // correct setting does not outvote a measurement that contradicts it.
    //
    // The two halves are already joined before this is reached: an outcome
    // whose restore was not confirmed back, or whose mouse was seen still
    // split, is RestoreFailed by then and takes the branch above, which leads
    // with ScrollInDoubt. So only the two confirmed shapes are left, and the
    // throw keeps it that way rather than inventing text for a third.
    static string RestoreTail(ModeFlipResult result) =>
        result.Observed switch
        {
            ModeBObservation.InModeB => ScrollConfirmed,
            ModeBObservation.NotObservable => ScrollSetBack,
            _ => throw new ArgumentOutOfRangeException(
                nameof(result), result.Observed,
                "a mouse seen in battery mode is RestoreFailed, not a restore tail"),
        };
}
