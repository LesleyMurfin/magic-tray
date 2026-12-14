// SPDX-License-Identifier: MIT
using MagicMouseTray;
using Xunit;

namespace MagicMouseTray.Tests;

// SigningFix.BuildPlan is the whole automated driver-signing fix with the
// machine lifted out: three tri-state readings and a resume flag in, the
// ordered list of steps this PC actually needs plus the one confirmation the
// user is asked to agree to out. Everything that could hurt someone - a reboot
// nobody agreed to, a plan that rewrites boot configuration without suspending
// BitLocker first, a plan that runs bcdedit while Secure Boot is on and cannot
// succeed - is decided there, so that is what is pinned here, for every
// combination of readings.
//
// BitLocker is not one of those readings and there is nothing tri-state to pin
// about it: only an administrator can read whether this drive is protected, so
// every plan that rewrites boot configuration carries the suspend and the
// elevated script decides suspend-or-nothing. What IS pinned here is the order
// that makes that safe - the suspend, and its refusal to continue, both come
// before the first boot-configuration write.
//
// RunAsync is deliberately untested: it writes a .ps1 into %TEMP%, raises a UAC
// prompt and restarts the PC. Faking that would only test the fake. What IS
// testable about it is the gate in front of it - IsRunnable, reached through
// BuildScript: a runnable state, a last step that is a restart, and no step
// twice - plus the exact command order the elevated pass will use, and the
// nonce validation on the two file names that cross the elevation boundary.
//
// The physics this file keeps honest (AGENTS.md, "Hard product constraints":
// the driver-signing bullet): Secure Boot cannot be turned off from Windows.
// There is no API and no command - bcdedit refuses the
// testsigning write while it is on - so a Secure Boot PC gets the firmware trip
// and NOTHING else in that pass, and the rest of the fix arrives on the resume
// pass after the user has flipped it in firmware.
public class SigningFixTests
{
    static readonly bool?[] TriStates = [true, false, null];

    static bool IsReboot(SigningStep step) =>
        step is SigningStep.Reboot or SigningStep.RebootToFirmware;

    static int Count(IReadOnlyList<SigningStep> steps, SigningStep step)
    {
        int n = 0;
        foreach (var s in steps)
            if (s == step)
                n++;
        return n;
    }

    // 0-based, and -1 when the step is not in this plan at all.
    static int IndexOfStep(IReadOnlyList<SigningStep> steps, SigningStep step)
    {
        for (int i = 0; i < steps.Count; i++)
            if (steps[i] == step)
                return i;
        return -1;
    }

    // Every forward plan this machine's readings can produce, and every revert
    // plan, kept separate because the two make different promises: the fix
    // explains what Test Mode costs, the undo explains what turning it back off
    // costs.
    static IEnumerable<SigningFixPlan> ForwardPlans()
    {
        foreach (var secureBoot in TriStates)
            foreach (var hvci in TriStates)
                foreach (var testSigning in TriStates)
                    foreach (var resuming in new[] { false, true })
                        yield return SigningFix.BuildPlan(secureBoot, hvci, testSigning, resuming);
    }

    // priorHvci is this app's own record of what Memory integrity read before
    // the fix turned it off, rather than a reading of the PC now, so every
    // value it can hold is covered here - including no record at all: the undo
    // puts Memory integrity back only where the record says the fix found it
    // On, and says so rather than guessing where the fix could not read it.
    static readonly SystemConfigChecker.HvciState?[] PriorHvciStates =
    [
        null,
        SystemConfigChecker.HvciState.On,
        SystemConfigChecker.HvciState.Off,
        SystemConfigChecker.HvciState.NotConfigured,
        SystemConfigChecker.HvciState.Unreadable,
    ];

    static IEnumerable<SigningFixPlan> RevertPlans()
    {
        foreach (var testSigning in TriStates)
            foreach (var hvci in TriStates)
                foreach (var prior in PriorHvciStates)
                    foreach (var sentToFirmware in new[] { false, true })
                        yield return SigningFix.BuildRevertPlan(
                            testSigning, hvci, prior, sentToFirmware);
    }

    static IEnumerable<SigningFixPlan> AllPlans()
    {
        foreach (var plan in ForwardPlans())
            yield return plan;
        foreach (var plan in RevertPlans())
            yield return plan;
    }

    // ---- the owner's live PC ---------------------------------------------

    [Fact]
    public void OwnersLiveReadings_AreTheFirmwareTripAndNothingElse()
    {
        // Measured on the owner's PC, 2026-10-28: UEFISecureBootEnabled=1,
        // HVCI Enabled=1, TESTSIGNING=False. This is what the very first real
        // run does, so it is pinned exactly.
        var plan = SigningFix.BuildPlan(
            secureBootOn: true, hvciOn: true, testSigningOn: false, resuming: false);

        Assert.Equal(SigningFixState.NeedsFirmware, plan.State);
        Assert.Equal(
            new[] { SigningStep.SuspendBitLocker, SigningStep.RebootToFirmware },
            plan.Steps);
        Assert.Null(plan.BlockedReason);

        // The two steps that cannot work yet are not in this plan: with Secure
        // Boot still on, bcdedit is refused, so a plan containing it would be a
        // plan that fails halfway on this exact machine.
        Assert.DoesNotContain(SigningStep.EnableTestSigning, plan.Steps);
        Assert.DoesNotContain(SigningStep.DisableHvci, plan.Steps);
        Assert.Equal(SigningStep.RebootToFirmware, plan.Steps[^1]);
    }

    // ---- Secure Boot on: the firmware branch ------------------------------

    [Fact]
    public void SecureBootStillOnAfterTheFirmwareTrip_IsUnavailableAndRunsNothing()
    {
        // The resume pass found Secure Boot still on: the user could not find
        // the setting, the firmware would not allow it, or they changed their
        // mind. Sending them back into firmware would be a loop, and Magic Tray
        // cannot flip it for them.
        var plan = SigningFix.BuildPlan(true, true, false, resuming: true);

        Assert.Equal(SigningFixState.Unavailable, plan.State);
        Assert.Empty(plan.Steps);
        Assert.NotNull(plan.BlockedReason);
        Assert.Contains("Secure Boot is still on", plan.BlockedReason!, StringComparison.Ordinal);
        Assert.Contains("firmware", plan.BlockedReason!, StringComparison.Ordinal);
    }

    // ---- Secure Boot off (or unread): the full fix ------------------------

    [Fact]
    public void SecureBootOff_IsTheFullOrderedSequenceWithTheRebootLast()
    {
        var plan = SigningFix.BuildPlan(false, true, false, resuming: false);

        Assert.Equal(SigningFixState.Ready, plan.State);
        Assert.Equal(
            new[]
            {
                SigningStep.SuspendBitLocker,
                SigningStep.DisableHvci,
                SigningStep.EnableTestSigning,
                SigningStep.Reboot,
            },
            plan.Steps);
        Assert.DoesNotContain(SigningStep.RebootToFirmware, plan.Steps);
    }

    [Fact]
    public void SecureBootUnread_RunsTheFixRatherThanTheFirmwareTrip()
    {
        // Only a POSITIVE Secure Boot reading diverts to firmware. An
        // unreadable reading is the ordinary case on an unelevated tray, and
        // sending that PC into its firmware screen on a guess would be worse
        // than letting bcdedit report the refusal in its own words.
        var plan = SigningFix.BuildPlan(null, true, false, resuming: false);

        Assert.Equal(SigningFixState.Ready, plan.State);
        Assert.Equal(
            new[]
            {
                SigningStep.SuspendBitLocker,
                SigningStep.DisableHvci,
                SigningStep.EnableTestSigning,
                SigningStep.Reboot,
            },
            plan.Steps);
    }

    [Fact]
    public void HvciMeasuredOff_DropsTheMemoryIntegrityStep()
    {
        var plan = SigningFix.BuildPlan(false, hvciOn: false, testSigningOn: false, resuming: false);

        Assert.Equal(
            new[] { SigningStep.SuspendBitLocker, SigningStep.EnableTestSigning, SigningStep.Reboot },
            plan.Steps);
    }

    [Fact]
    public void TestSigningAlreadyOn_DropsTheBcdeditStep()
    {
        var plan = SigningFix.BuildPlan(false, hvciOn: true, testSigningOn: true, resuming: false);

        Assert.Equal(SigningFixState.Ready, plan.State);
        Assert.Equal(
            new[] { SigningStep.SuspendBitLocker, SigningStep.DisableHvci, SigningStep.Reboot },
            plan.Steps);
    }

    [Fact]
    public void UnreadHvciAndTestSigning_KeepBothSteps()
    {
        // Writing Enabled=0 over Enabled=0 and setting a bcdedit flag that is
        // already set are both no-ops, so an unreadable policy state acts. The
        // alternative - skipping a step on the PCs that could not be read - is
        // the one that leaves the fix incomplete.
        var plan = SigningFix.BuildPlan(false, null, null, resuming: false);

        Assert.Equal(
            new[]
            {
                SigningStep.SuspendBitLocker,
                SigningStep.DisableHvci,
                SigningStep.EnableTestSigning,
                SigningStep.Reboot,
            },
            plan.Steps);
    }

    [Fact]
    public void ResumingWithSecureBootOff_FinishesTheJob()
    {
        var plan = SigningFix.BuildPlan(false, true, false, resuming: true);

        Assert.Equal(SigningFixState.Ready, plan.State);
        Assert.Equal(
            new[]
            {
                SigningStep.SuspendBitLocker,
                SigningStep.DisableHvci,
                SigningStep.EnableTestSigning,
                SigningStep.Reboot,
            },
            plan.Steps);
        Assert.Contains("finish the driver signing fix", plan.Prompt, StringComparison.Ordinal);
    }

    // ---- nothing to do ----------------------------------------------------

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [InlineData(null)]
    public void TestModeOnAndMemoryIntegrityOff_IsNothingToDoWhateverSecureBootSays(bool? secureBootOn)
    {
        // A correctly prepared PC. Checked before Secure Boot on purpose: test
        // signing can have been set before Secure Boot was turned back on, and
        // that PC needs no UAC prompt and no reboot.
        var plan = SigningFix.BuildPlan(secureBootOn, hvciOn: false, testSigningOn: true,
            resuming: false);

        Assert.Equal(SigningFixState.NothingToDo, plan.State);
        Assert.Empty(plan.Steps);
        Assert.Null(plan.BlockedReason);
    }

    // ---- the one confirmation --------------------------------------------

    [Fact]
    public void EveryRunnableFixPromptPromisesTheRebootTheAdminPromptAndTheRevert()
    {
        foreach (var plan in ForwardPlans())
        {
            if (plan.Steps.Count == 0)
                continue;

            // The scroll wheel is why she is reading this at all.
            Assert.Contains("scroll wheel", plan.Prompt, StringComparison.Ordinal);

            // The reboot. It is the irreversible part of saying yes, so it is
            // shouted and it names the restart.
            Assert.Contains("WILL RESTART", plan.Prompt, StringComparison.Ordinal);
            Assert.Contains("Save your work", plan.Prompt, StringComparison.Ordinal);

            // One UAC prompt, and the promise that nothing else will ask.
            Assert.Contains("administrator", plan.Prompt, StringComparison.Ordinal);
            Assert.Contains("ONCE", plan.Prompt, StringComparison.Ordinal);
            Assert.Contains("will not ask you anything else", plan.Prompt, StringComparison.Ordinal);

            // The exact revert, as commands, so it is undoable by hand from
            // this dialog alone and not only from the tray menu.
            Assert.Contains("bcdedit /set testsigning off", plan.Prompt, StringComparison.Ordinal);
            Assert.Contains("Enabled = 1", plan.Prompt, StringComparison.Ordinal);

            // What Test Mode costs: the watermark and the unchecked drivers -
            // claimed only by a plan that actually turns Test Mode on. The
            // firmware pass is the suspend and the trip and nothing else, and a
            // PC that already has Test Mode on is not being changed either, so
            // on both of those the claim would describe a change that is not
            // going to happen on this pass.
            if (plan.Steps.Contains(SigningStep.EnableTestSigning))
            {
                Assert.Contains("watermark", plan.Prompt, StringComparison.Ordinal);
                Assert.Contains("Microsoft has not checked", plan.Prompt, StringComparison.Ordinal);
            }
            else
            {
                Assert.DoesNotContain("watermark", plan.Prompt, StringComparison.Ordinal);
                Assert.DoesNotContain(
                    "Microsoft has not checked", plan.Prompt, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void ASuspendStepIsAlwaysExplainedAsOneRebootWithNoRecoveryKey()
    {
        foreach (var plan in ForwardPlans())
        {
            if (!plan.Steps.Contains(SigningStep.SuspendBitLocker))
                continue;

            // The command is in the text because it is the only way to check
            // the app by hand, and manage-bde is the one that ships on every
            // edition of Windows, Home included.
            Assert.Contains("manage-bde -protectors -disable -rebootcount 1", plan.Prompt,
                StringComparison.Ordinal);
            Assert.Contains("one restart", plan.Prompt, StringComparison.Ordinal);
            Assert.Contains("48-digit recovery key", plan.Prompt, StringComparison.Ordinal);
            Assert.Contains("you will not need the key", plan.Prompt, StringComparison.Ordinal);

            // The failure path turns protection straight back on, and under
            // the no-silent-change rule a command this run may execute is a
            // command the one confirmation names.
            Assert.Contains("manage-bde -protectors -enable", plan.Prompt,
                StringComparison.Ordinal);
        }
    }

    // -rebootcount 1 is spent by the first boot after the firmware visit, so a
    // user who leaves Secure Boot alone that time and flips it on some later
    // visit does it with protection active - which is the recovery-key prompt
    // this whole suspend exists to avoid. The dialog that sends her there is
    // the only place that can tell her.
    [Fact]
    public void TheFirmwarePromptSaysToStartAgainBeforeChangingSecureBootLater()
    {
        var plan = SigningFix.BuildPlan(true, true, false, resuming: false);

        Assert.Contains("LATER visit", plan.Prompt, StringComparison.Ordinal);
        Assert.Contains("start this fix again from the Magic Tray menu first", plan.Prompt,
            StringComparison.Ordinal);
    }

    [Fact]
    public void TheFirmwarePromptSaysSecureBootCannotBeChangedFromWindows()
    {
        var plan = SigningFix.BuildPlan(true, true, false, resuming: false);

        // The physics, in plain words: no API, no command, firmware only.
        Assert.Contains("no program can do from inside Windows", plan.Prompt,
            StringComparison.Ordinal);
        Assert.Contains("The value is protected by Secure Boot policy", plan.Prompt,
            StringComparison.Ordinal);
        Assert.Contains("firmware (UEFI) setup screen", plan.Prompt, StringComparison.Ordinal);

        // What the restart does, what she does there, and that the tray comes
        // back for the rest.
        Assert.Contains("THIS PC WILL RESTART IMMEDIATELY", plan.Prompt, StringComparison.Ordinal);
        Assert.Contains("YOU: turn Secure Boot off", plan.Prompt, StringComparison.Ordinal);
        Assert.Contains("When Windows is back", plan.Prompt, StringComparison.Ordinal);
        Assert.Contains("finish the job", plan.Prompt, StringComparison.Ordinal);

        // And that it lowers boot security for as long as it stays off - the
        // same honesty SystemConfigChecker's Test Mode fact requires of the
        // fact row.
        Assert.Contains("lowers this PC's boot security", plan.Prompt, StringComparison.Ordinal);

        // What this pass does NOT do. Its steps are the suspend and the trip:
        // Test Mode is never turned on here, so the watermark and the unchecked
        // drivers belong to the pass after the firmware screen, and the dialog
        // has to say that the tray comes back to ask before it changes them.
        Assert.DoesNotContain("watermark", plan.Prompt, StringComparison.Ordinal);
        Assert.Contains("NOT changed on this pass", plan.Prompt, StringComparison.Ordinal);
        Assert.Contains("asks you once more", plan.Prompt, StringComparison.Ordinal);
    }

    // The one step Magic Tray cannot take, as an explicit line in the SAME
    // numbered list as the steps it does take, tagged YOU rather than left in a
    // paragraph underneath.
    [Fact]
    public void TheFirmwarePromptNumbersTheUsersOwnStepAsAYouLine()
    {
        var plan = SigningFix.BuildPlan(true, true, false, resuming: false);

        Assert.Equal(
            new[] { SigningStep.SuspendBitLocker, SigningStep.RebootToFirmware },
            plan.Steps);
        Assert.Contains("1. Magic Tray: suspends BitLocker", plan.Prompt, StringComparison.Ordinal);
        Assert.Contains("2. Magic Tray: restarts this PC into the firmware setup screen",
            plan.Prompt, StringComparison.Ordinal);
        Assert.Contains("3. YOU: turn Secure Boot off on that screen, then save and exit",
            plan.Prompt, StringComparison.Ordinal);
        Assert.Contains("4. YOU: answer Yes when Magic Tray asks to finish the job",
            plan.Prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("5. ", plan.Prompt, StringComparison.Ordinal);

        // And the toggle's usual home, so she is not hunting blind.
        Assert.Contains("Security or the Boot menu", plan.Prompt, StringComparison.Ordinal);
        Assert.Contains("Set Secure Boot to Disabled", plan.Prompt, StringComparison.Ordinal);
        Assert.Contains("manufacturer", plan.Prompt, StringComparison.Ordinal);
    }

    // The firmware trip ends in a restart this process does not survive, and
    // the question that finishes the fix can only be asked by a tray that is
    // running when Windows comes back. On a default install nothing starts one
    // - Start with Windows is off unless the user ticked it - so the fix
    // registers a one-shot startup entry, and under the no-silent-change rule
    // the one dialog has to name it before she agrees to any of it.
    [Fact]
    public void TheFirmwarePromptNamesTheOneTimeStartupEntryThatBringsTheTrayBack()
    {
        var firmware = SigningFix.BuildPlan(true, true, false, resuming: false);

        Assert.Contains("one-time Windows startup entry", firmware.Prompt,
            StringComparison.Ordinal);
        Assert.Contains("start itself once", firmware.Prompt, StringComparison.Ordinal);
        // Self-deleting, and not the user's own setting - both are promises
        // SigningResumeStartup keeps, so both are in the words she agrees to.
        Assert.Contains("Windows deletes that entry as it runs it", firmware.Prompt,
            StringComparison.Ordinal);
        Assert.Contains("does not change your \"Start with Windows\" setting", firmware.Prompt,
            StringComparison.Ordinal);

        // And nowhere else: every other plan's restart finishes the sequence,
        // so a tray that started itself afterwards would be a startup entry
        // nobody needed and a change no dialog named.
        foreach (var plan in AllPlans())
        {
            if (plan.Steps.Contains(SigningStep.RebootToFirmware))
                continue;
            Assert.DoesNotContain("one-time Windows startup entry", plan.Prompt,
                StringComparison.Ordinal);
        }
    }

    [Fact]
    public void TheReadyPromptDoesNotSendAnyoneToFirmware()
    {
        var plan = SigningFix.BuildPlan(false, true, false, resuming: false);

        Assert.Contains("bcdedit /set testsigning on", plan.Prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("firmware", plan.Prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("Secure Boot", plan.Prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("YOU: ", plan.Prompt, StringComparison.Ordinal);
    }

    // The owner's complaint about the first version of this text was that the
    // two things that matter - what the app does, and what SHE has to do - were
    // buried in prose. The skeleton is the answer, so it is pinned here with
    // the numbering: headings she can scan for, and a numbered list where every
    // line Magic Tray takes says so.
    [Fact]
    public void ThePromptNumbersExactlyTheStepsThisPcWillTake()
    {
        foreach (var plan in AllPlans())
        {
            if (plan.Steps.Count > 0)
            {
                Assert.Contains("WHAT HAPPENS NOW\n", plan.Prompt, StringComparison.Ordinal);
                Assert.Contains("WHAT YOU NEED TO DO\n", plan.Prompt, StringComparison.Ordinal);
                Assert.Contains("BEFORE YOU SAY YES\n", plan.Prompt, StringComparison.Ordinal);
                Assert.Contains(
                    "WHAT THIS CHANGES ON THIS PC\n", plan.Prompt, StringComparison.Ordinal);
            }

            // Every numbered step the app takes is tagged with its actor.
            for (int i = 1; i <= plan.Steps.Count; i++)
                Assert.Contains($"{i}. Magic Tray: ", plan.Prompt, StringComparison.Ordinal);

            // No step the plan does not contain: a numbered line one past the
            // end would mean the dialog describes work that will not happen.
            // The firmware branch is the one exception and it is deliberate:
            // the numbers past its own steps are the USER's steps, tagged as
            // hers, because the trip is only worth anything if she flips the
            // setting at the end of it.
            var past = $"{plan.Steps.Count + 1}. ";
            if (plan.Steps.Contains(SigningStep.RebootToFirmware))
                Assert.Contains(past + "YOU: ", plan.Prompt, StringComparison.Ordinal);
            else
                Assert.DoesNotContain(past, plan.Prompt, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void OnlyAPlanThatTouchesMemoryIntegrityNamesTheKeyItWrites()
    {
        foreach (var plan in AllPlans())
        {
            bool touches = plan.Steps.Contains(SigningStep.DisableHvci)
                || plan.Steps.Contains(SigningStep.EnableHvci);
            if (!touches)
                continue;
            Assert.Contains("HypervisorEnforcedCodeIntegrity", plan.Prompt, StringComparison.Ordinal);
            Assert.Contains("Memory integrity (Core isolation)", plan.Prompt, StringComparison.Ordinal);
        }
    }

    // ---- shape, over every combination of readings ------------------------

    [Fact]
    public void TheRebootIsAlwaysTheLastStepAndThereIsOnlyEverOne()
    {
        foreach (var plan in AllPlans())
        {
            if (plan.Steps.Count == 0)
            {
                Assert.True(
                    plan.State is SigningFixState.NothingToDo or SigningFixState.Unavailable,
                    $"empty plan was {plan.State}");
                continue;
            }

            Assert.True(IsReboot(plan.Steps[^1]), $"last step was {plan.Steps[^1]}");
            Assert.Equal(
                1,
                Count(plan.Steps, SigningStep.Reboot) + Count(plan.Steps, SigningStep.RebootToFirmware));

            // No step twice: every step is idempotent on its own, but a plan
            // that repeats one was not built by BuildPlan.
            Assert.Equal(plan.Steps.Count, new HashSet<SigningStep>(plan.Steps).Count);
        }
    }

    [Fact]
    public void OnlyTheFirmwareBranchEverRestartsIntoFirmware()
    {
        foreach (var plan in AllPlans())
        {
            bool firmware = plan.Steps.Contains(SigningStep.RebootToFirmware);
            Assert.Equal(plan.State == SigningFixState.NeedsFirmware, firmware);
            if (!firmware)
                continue;

            // The firmware pass carries the BitLocker suspend and the trip, and
            // never a policy write: with Secure Boot still on the bcdedit write
            // is refused, and the HVCI write would be a change made for a reboot
            // that is not going to Windows.
            Assert.Equal(
                new[] { SigningStep.SuspendBitLocker, SigningStep.RebootToFirmware },
                plan.Steps);
        }
    }

    [Fact]
    public void AForwardFixNeverContainsARevertStepAndTheRevertNeverContainsAForwardOne()
    {
        foreach (var plan in ForwardPlans())
        {
            Assert.DoesNotContain(SigningStep.DisableTestSigning, plan.Steps);
            Assert.DoesNotContain(SigningStep.EnableHvci, plan.Steps);
        }

        foreach (var plan in RevertPlans())
        {
            Assert.DoesNotContain(SigningStep.EnableTestSigning, plan.Steps);
            Assert.DoesNotContain(SigningStep.DisableHvci, plan.Steps);
            Assert.DoesNotContain(SigningStep.RebootToFirmware, plan.Steps);
        }
    }

    // The lockout this branch exists to prevent: a pass that rewrote the BCD or
    // the HVCI scenario with protection still active, so the TPM seal no longer
    // matched the next boot and Windows came back asking for the 48-digit
    // recovery key. The suspend is in every runnable plan in both directions,
    // and it is ahead of every write and ahead of the restart.
    [Fact]
    public void EveryRunnablePlanSuspendsBitLockerBeforeItRewritesBootConfiguration()
    {
        foreach (var plan in AllPlans())
        {
            if (plan.Steps.Count == 0)
                continue;

            var suspend = IndexOfStep(plan.Steps, SigningStep.SuspendBitLocker);
            Assert.True(suspend >= 0, $"{plan.State} plan had no suspend: {string.Join(",", plan.Steps)}");

            foreach (var write in new[]
                     {
                         SigningStep.DisableHvci,
                         SigningStep.EnableHvci,
                         SigningStep.EnableTestSigning,
                         SigningStep.DisableTestSigning,
                     })
            {
                var at = IndexOfStep(plan.Steps, write);
                if (at >= 0)
                    Assert.True(suspend < at, $"{write} at {at} ran before the suspend at {suspend}");
            }

            Assert.True(suspend < plan.Steps.Count - 1,
                $"the suspend at {suspend} was the restart itself");
        }
    }

    // ---- the revert -------------------------------------------------------

    [Fact]
    public void TheRevertPutsEverythingBackInOneOrderedPass()
    {
        var plan = SigningFix.BuildRevertPlan(
            testSigningOn: true, hvciOn: false, priorHvci: SystemConfigChecker.HvciState.On);

        Assert.Equal(SigningFixState.Ready, plan.State);
        Assert.Equal(
            new[]
            {
                SigningStep.SuspendBitLocker,
                SigningStep.DisableTestSigning,
                SigningStep.EnableHvci,
                SigningStep.Reboot,
            },
            plan.Steps);
        Assert.Contains("bcdedit /set testsigning off", plan.Prompt, StringComparison.Ordinal);
        Assert.Contains("WILL RESTART", plan.Prompt, StringComparison.Ordinal);
        Assert.Contains("administrator", plan.Prompt, StringComparison.Ordinal);
        Assert.Contains("ONCE", plan.Prompt, StringComparison.Ordinal);

        // The undo has to be honest about its own cost: scroll stops if this
        // mouse was relying on a self-signed driver.
        Assert.Contains("scroll stops working", plan.Prompt, StringComparison.Ordinal);

        // It suspends for its own one restart and never RESUMES before that
        // restart: resuming re-seals the TPM against measurements the next boot
        // no longer matches, which is the recovery prompt the suspend exists to
        // avoid. So no word of this dialog may offer one.
        Assert.DoesNotContain("resumed", plan.Prompt, StringComparison.Ordinal);

        // Undoing the fix must not lock the user out of redoing it.
        Assert.Contains("TO REDO", plan.Prompt, StringComparison.Ordinal);
        Assert.Contains(ConfigFactView.SigningFixLabel, plan.Prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void TheRevertWithNothingKnownStillPutsBackWhatThisAppTurnedOff()
    {
        // Leaving Test Mode on because a reading failed is the outcome that
        // actually costs the user something, and the write is a no-op on a PC
        // that is already back. Memory integrity comes back too here, but only
        // because this app's own record says this app is why it is off: that
        // record is evidence a failed reading cannot contradict.
        var plan = SigningFix.BuildRevertPlan(
            testSigningOn: null, hvciOn: null, priorHvci: SystemConfigChecker.HvciState.On);

        Assert.Equal(
            new[]
            {
                SigningStep.SuspendBitLocker,
                SigningStep.DisableTestSigning,
                SigningStep.EnableHvci,
                SigningStep.Reboot,
            },
            plan.Steps);
    }

    // The undo may only put back what THIS app took away. The HVCI write goes
    // through New-Item -Force, which CREATES the scenario key when it is not
    // there, so an undo that wrote Enabled = 1 on an unreadable or unconfigured
    // reading would turn Memory integrity ON for the first time on a PC that
    // never had it - an OEM PC with no scenario key, or one whose owner turned
    // it off herself - while the dialog called that putting things back.
    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    public void TheRevertNeverTurnsMemoryIntegrityOnWhenThisAppDidNotTurnItOff(bool? hvciOn)
    {
        var plan = SigningFix.BuildRevertPlan(
            testSigningOn: true, hvciOn: hvciOn, priorHvci: null);

        Assert.DoesNotContain(SigningStep.EnableHvci, plan.Steps);
        Assert.Equal(
            new[]
            {
                SigningStep.SuspendBitLocker,
                SigningStep.DisableTestSigning,
                SigningStep.Reboot,
            },
            plan.Steps);

        // With the record, the same reading is restored: that is the PC this
        // app really did change.
        var recorded = SigningFix.BuildRevertPlan(
            testSigningOn: true, hvciOn: hvciOn, priorHvci: SystemConfigChecker.HvciState.On);
        Assert.Contains(SigningStep.EnableHvci, recorded.Steps);
    }

    // The four readings the fix can have found, and what the undo owes each of
    // them. The record is the reading itself for exactly this reason: a bool
    // could only say "we turned it off", and on the PC whose Memory integrity
    // could not be read that would put Enabled=1 over a value nobody ever
    // measured and call it a restore.
    [Fact]
    public void TheUndoPutsBackWhatWasMeasuredAndNothingElse()
    {
        // On: the fix wrote Enabled=0 over a measured On, so Enabled=1 is a
        // restore and the step is in the plan.
        var on = SigningFix.BuildRevertPlan(
            testSigningOn: true, hvciOn: false, priorHvci: SystemConfigChecker.HvciState.On);
        Assert.Contains(SigningStep.EnableHvci, on.Steps);
        Assert.DoesNotContain(SigningFix.UnknownPriorHvci, on.Prompt, StringComparison.Ordinal);

        // Off: it was already off before the fix ran, so there is nothing of
        // ours there and nothing to say about it.
        var off = SigningFix.BuildRevertPlan(
            testSigningOn: true, hvciOn: false, priorHvci: SystemConfigChecker.HvciState.Off);
        Assert.DoesNotContain(SigningStep.EnableHvci, off.Steps);
        Assert.DoesNotContain(SigningFix.UnknownPriorHvci, off.Prompt, StringComparison.Ordinal);

        // NotConfigured: the ordinary OEM PC, which the fix no longer writes to
        // at all (SystemConfigChecker.AsPlanReading), so the undo has nothing
        // to remove and must not CREATE the value by "restoring" it.
        var oem = SigningFix.BuildRevertPlan(
            testSigningOn: true, hvciOn: false,
            priorHvci: SystemConfigChecker.HvciState.NotConfigured);
        Assert.DoesNotContain(SigningStep.EnableHvci, oem.Steps);
        Assert.DoesNotContain(SigningFix.UnknownPriorHvci, oem.Prompt, StringComparison.Ordinal);

        // Unreadable: the fix DID write Enabled=0 here, over a value nobody
        // measured. There is nothing to restore it to, so the undo leaves it
        // off - and says so, in the confirmation, rather than quietly doing
        // less than the dialog implies.
        var unknown = SigningFix.BuildRevertPlan(
            testSigningOn: true, hvciOn: false,
            priorHvci: SystemConfigChecker.HvciState.Unreadable);
        Assert.DoesNotContain(SigningStep.EnableHvci, unknown.Steps);
        Assert.Contains(SigningFix.UnknownPriorHvci, unknown.Prompt, StringComparison.Ordinal);
        Assert.Contains("could not read", SigningFix.UnknownPriorHvci, StringComparison.Ordinal);
        Assert.Contains("left off", SigningFix.UnknownPriorHvci, StringComparison.Ordinal);
    }

    // Measured ON beats the record: whatever this app wrote, Memory integrity
    // is on now, so there is nothing to put back.
    [Fact]
    public void TheRevertLeavesMemoryIntegrityAloneWhenItIsAlreadyOn()
    {
        var plan = SigningFix.BuildRevertPlan(
            testSigningOn: true, hvciOn: true, priorHvci: SystemConfigChecker.HvciState.On);

        Assert.DoesNotContain(SigningStep.EnableHvci, plan.Steps);
    }

    [Fact]
    public void TheRevertIsNeverBlockedBySecureBoot()
    {
        // Turning test signing OFF is always permitted, so the undo the charter
        // demands is available on every PC - including one whose forward fix is
        // Unavailable. BuildRevertPlan is not even given the Secure Boot
        // reading, which is how that is guaranteed.
        var plan = SigningFix.BuildRevertPlan(
            testSigningOn: true, hvciOn: false, priorHvci: SystemConfigChecker.HvciState.On);

        Assert.Equal(SigningFixState.Ready, plan.State);
        Assert.Null(plan.BlockedReason);
    }

    // The undo can be an HVCI-only pass: Test Mode is already off, Memory
    // integrity is still off and this app's record says it turned it off. That
    // plan does not run bcdedit at all, so a dialog promising the watermark
    // would go and self-signed drivers would stop loading describes work that
    // is not in the plan - the same rule ChangesSection keeps going forward.
    [Fact]
    public void TheUndoClaimsOnlyTheChangesItsOwnStepsMake()
    {
        var hvciOnly = SigningFix.BuildRevertPlan(
            testSigningOn: false, hvciOn: false, priorHvci: SystemConfigChecker.HvciState.On);

        Assert.Equal(
            new[] { SigningStep.SuspendBitLocker, SigningStep.EnableHvci, SigningStep.Reboot },
            hvciOnly.Steps);
        Assert.DoesNotContain("watermark", hvciOnly.Prompt, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "self-signed driver stops loading", hvciOnly.Prompt, StringComparison.Ordinal);
        Assert.Contains("Memory integrity (Core isolation) is back on", hvciOnly.Prompt,
            StringComparison.Ordinal);

        // And the pass that does turn Test Mode off still says both.
        var both = SigningFix.BuildRevertPlan(
            testSigningOn: true, hvciOn: false, priorHvci: SystemConfigChecker.HvciState.On);
        Assert.Contains("watermark", both.Prompt, StringComparison.Ordinal);
        Assert.Contains(
            "self-signed driver stops loading", both.Prompt, StringComparison.Ordinal);
    }

    // Secure Boot is the one change in this feature that is not reversible by
    // this app: the fix only ever got it turned off by sending the USER to the
    // firmware screen, and no OS API brings it back. So an undo on that PC
    // names it, says where to flip it, and claims nothing about its value now.
    [Fact]
    public void TheUndoNamesSecureBootAsTheOneThingItCannotPutBack()
    {
        var afterFirmware = SigningFix.BuildRevertPlan(
            testSigningOn: true, hvciOn: false, priorHvci: SystemConfigChecker.HvciState.On,
            sentToFirmware: true);

        Assert.Contains(SigningFix.SecureBootNotRestored, afterFirmware.Prompt,
            StringComparison.Ordinal);
        Assert.DoesNotContain("This puts this PC back the way it was", afterFirmware.Prompt,
            StringComparison.Ordinal);
        // No claim about the current value: this app recorded that it sent the
        // user to that screen, never what she did when she got there.
        Assert.Contains("does not know whether it is on or off", afterFirmware.Prompt,
            StringComparison.Ordinal);

        // No record of a firmware trip, nothing to say: this app never reached
        // Secure Boot on that PC.
        var neverSent = SigningFix.BuildRevertPlan(
            testSigningOn: true, hvciOn: false, priorHvci: SystemConfigChecker.HvciState.On);
        Assert.DoesNotContain("Secure Boot", neverSent.Prompt, StringComparison.Ordinal);
        Assert.Contains("This puts this PC back the way it was", neverSent.Prompt,
            StringComparison.Ordinal);
    }

    [Fact]
    public void AlreadyRevertedPcIsNothingToUndo()
    {
        var plan = SigningFix.BuildRevertPlan(
            testSigningOn: false, hvciOn: true, priorHvci: SystemConfigChecker.HvciState.On);

        Assert.Equal(SigningFixState.NothingToDo, plan.State);
        Assert.Empty(plan.Steps);
    }

    // ---- the one elevated pass --------------------------------------------

    [Fact]
    public void TheScriptRunsTheStepsInPlanOrderAndRebootsLast()
    {
        var plan = SigningFix.BuildPlan(false, true, false, resuming: false);
        var script = SigningFix.BuildScript(plan, nonce: 1);

        var suspend = script.IndexOf("manage-bde.exe -protectors -disable", StringComparison.Ordinal);
        var hvci = script.IndexOf("-Name Enabled -Value 0", StringComparison.Ordinal);
        var bcdedit = script.IndexOf("bcdedit.exe /set testsigning on", StringComparison.Ordinal);
        var shutdown = script.IndexOf("shutdown.exe /r /t 0", StringComparison.Ordinal);

        Assert.True(suspend >= 0 && hvci > suspend && bcdedit > hvci && shutdown > bcdedit,
            $"order was suspend={suspend} hvci={hvci} bcdedit={bcdedit} shutdown={shutdown}");

        // A non-zero bcdedit exit is a hard stop, and its own words are what the
        // user is shown: on a Secure Boot machine that line is the entire
        // explanation.
        Assert.Contains("if ($bcdExit -ne 0)", script, StringComparison.Ordinal);
        Assert.Contains("2>&1 | Out-String", script, StringComparison.Ordinal);

        // A plain restart, never the firmware one, on a PC that is not going to
        // firmware.
        Assert.DoesNotContain("/fw", script, StringComparison.Ordinal);
    }

    // The other half of the lockout fix, and the half only the script can do:
    // the tray cannot read whether this drive is protected, so the script does,
    // and a protected drive that will not suspend stops the run BEFORE the
    // first boot-configuration write rather than after it. Pinned as order, not
    // as wording.
    [Fact]
    public void TheScriptGivesUpOnAFailedSuspendBeforeTheFirstBootConfigurationWrite()
    {
        var plan = SigningFix.BuildPlan(false, true, false, resuming: false);
        var script = SigningFix.BuildScript(plan, nonce: 1);

        var suspend = script.IndexOf("manage-bde.exe -protectors -disable", StringComparison.Ordinal);
        Assert.True(suspend >= 0, "the script never suspends BitLocker");

        // The failure branch of the suspend, pinned on the condition rather than
        // on the call: a branch that still contains the word Fail but no longer
        // tests the suspend's exit code is the exact regression this guards, so
        // the exit-code test is what has to come between the suspend and the
        // first write. "function Fail(" has no space, so "Fail (" is a call.
        var guard = script.IndexOf("if ($bdeExit -ne 0)", suspend, StringComparison.Ordinal);
        Assert.True(guard > suspend, $"suspend={suspend} is not checked for failure at all");
        var abort = script.IndexOf("Fail (", guard, StringComparison.Ordinal);
        Assert.True(abort > guard, $"the failed-suspend branch at {guard} does not give up");

        var hvci = script.IndexOf("Set-ItemProperty", StringComparison.Ordinal);
        var bcdedit = script.IndexOf("bcdedit.exe", StringComparison.Ordinal);
        Assert.True(hvci > abort && bcdedit > abort,
            $"abort={abort} hvci={hvci} bcdedit={bcdedit}");
    }

    // The suspend's OTHER hard stop, and the one that was missing: a drive
    // whose protection could not be READ at all. $protected starts false and
    // the probe's catch only logged, so a WMI or provider failure on a drive
    // that IS protected fell straight through to the bcdedit write and the
    // restart - producing exactly the 48-digit recovery prompt the consent
    // text promises cannot happen. An unreadable probe is not evidence of an
    // unprotected drive, so the run stops there and says so.
    [Fact]
    public void TheScriptGivesUpWhenItCannotReadWhetherBitLockerIsProtectingTheDrive()
    {
        var plan = SigningFix.BuildPlan(false, true, false, resuming: false);
        var script = SigningFix.BuildScript(plan, nonce: 1);

        // The catch around the protection probe, and what it does now.
        var probe = script.IndexOf("Get-CimInstance", StringComparison.Ordinal);
        Assert.True(probe >= 0, "the script never reads the protection status");
        var caught = script.IndexOf("SIGNING_FIX_BITLOCKER unreadable", probe,
            StringComparison.Ordinal);
        Assert.True(caught > probe, "the probe has no failure branch");

        // "function Fail(" has no space, so "Fail (" is a call.
        var abort = script.IndexOf("Fail (", caught, StringComparison.Ordinal);
        Assert.True(abort > caught, $"the unreadable branch at {caught} does not give up");
        // In two fragments because the script concatenates its own lines: what
        // is pinned is the claim, not where PowerShell's + falls.
        Assert.Contains("could not determine whether BitLocker is protecting this ", script,
            StringComparison.Ordinal);
        Assert.Contains("drive, so nothing was changed.", script, StringComparison.Ordinal);

        // And it gives up BEFORE anything is written, which is the whole point:
        // the suspend itself, every policy write and the restart are all past
        // this branch.
        var suspend = script.IndexOf(
            "manage-bde.exe -protectors -disable", StringComparison.Ordinal);
        var hvci = script.IndexOf("Set-ItemProperty", StringComparison.Ordinal);
        var bcdedit = script.IndexOf("bcdedit.exe", StringComparison.Ordinal);
        var shutdown = script.IndexOf("shutdown.exe", StringComparison.Ordinal);
        Assert.True(suspend > abort && hvci > abort && bcdedit > abort && shutdown > abort,
            $"abort={abort} suspend={suspend} hvci={hvci} bcdedit={bcdedit} shutdown={shutdown}");
    }

    // The poller's half of the same contract. 'rebooting' is written before
    // shutdown.exe and therefore says only that the request is about to be
    // made, so it is a success ONLY once the wait is over: the elevated process
    // gone, or the grace passed with no refusal written over it.
    [Fact]
    public void OnlyARestartThatWasNotRefusedCountsAsAccepted()
    {
        Assert.True(SigningFix.RestartAccepted("ok"));
        Assert.True(SigningFix.RestartAccepted("rebooting"));
        Assert.False(SigningFix.RestartAccepted("failed"));
        Assert.False(SigningFix.RestartAccepted("running"));
        Assert.False(SigningFix.RestartAccepted(""));

        // The wait itself. A script that has just written 'rebooting' is not an
        // answer yet - that is the instant the old poller returned Confirmed
        // on, while shutdown.exe had not been called at all.
        Assert.False(SigningFix.RebootSettled(exited: false, TimeSpan.Zero));
        Assert.False(SigningFix.RebootSettled(exited: false, TimeSpan.FromSeconds(1)));

        // Gone means Windows tore it down as the machine went.
        Assert.True(SigningFix.RebootSettled(exited: true, TimeSpan.Zero));

        // And a refusal is an exit code shutdown.exe returns at once, so a
        // bounded grace is enough to let 'failed' land over the top of it.
        Assert.True(SigningFix.RebootSettled(exited: false, SigningFix.RebootGrace));
        Assert.True(
            SigningFix.RebootSettled(exited: false, SigningFix.RebootGrace + TimeSpan.FromSeconds(1)));
    }

    // The same hard stop one step further in. Memory integrity is written
    // before bcdedit, and a PC that cannot turn it off will not load the driver
    // even in Test Mode - so finishing the run would be finishing a fix that
    // does not work, with the boot configuration rewritten for nothing.
    [Fact]
    public void TheScriptGivesUpOnAFailedMemoryIntegrityWriteBeforeTheBcdeditWrite()
    {
        var plan = SigningFix.BuildPlan(false, true, false, resuming: false);
        var script = SigningFix.BuildScript(plan, nonce: 1);

        var write = script.IndexOf("-Name Enabled -Value 0", StringComparison.Ordinal);
        Assert.True(write >= 0, "the script never turns Memory integrity off");

        // "function Fail(" has no space, so "Fail (" is a call and not the
        // definition in the script header.
        var abort = script.IndexOf("Fail (", write, StringComparison.Ordinal);
        Assert.True(abort > write, $"the write at {write} has no branch that gives up");

        var bcdedit = script.IndexOf("bcdedit.exe", StringComparison.Ordinal);
        Assert.True(bcdedit > abort, $"abort={abort} bcdedit={bcdedit}");
    }

    // The suspend is -rebootcount 1, which only clears on a real restart, and
    // no failure branch ever reaches the restart. So Fail has to put protection
    // back - except once a boot-configuration write has landed, where
    // re-sealing the TPM against measurements the next boot no longer matches
    // is the recovery prompt the suspend exists to avoid. Pinned as the shape
    // of that decision, not as its wording.
    [Fact]
    public void AFailedRunPutsBitLockerBackOnlyWhileNoBootSettingHasChanged()
    {
        var plan = SigningFix.BuildPlan(false, true, false, resuming: false);
        var script = SigningFix.BuildScript(plan, nonce: 1);

        var suspended = script.IndexOf("if ($bitlockerSuspended)", StringComparison.Ordinal);
        Assert.True(suspended >= 0, "Fail does not look at whether the suspend happened");

        var changed = script.IndexOf("if ($bootConfigChanged)", suspended, StringComparison.Ordinal);
        var reEnable = script.IndexOf(
            "manage-bde.exe -protectors -enable", suspended, StringComparison.Ordinal);
        Assert.True(changed > suspended && reEnable > changed,
            $"suspended={suspended} changed={changed} re-enable={reEnable}");

        // The exact command the user can run by hand, since a failed re-enable
        // leaves them holding it.
        Assert.Contains("manage-bde -protectors -enable", script, StringComparison.Ordinal);
        Assert.Contains("Restart this PC to put BitLocker protection back", script,
            StringComparison.Ordinal);

        // And the two flags Fail reads are actually set by the steps that earn
        // them: the suspend, and the bcdedit write.
        var setSuspended = script.IndexOf("$bitlockerSuspended = $true", StringComparison.Ordinal);
        var setChanged = script.IndexOf("$bootConfigChanged = $true", StringComparison.Ordinal);
        var bcdedit = script.IndexOf("bcdedit.exe", StringComparison.Ordinal);
        Assert.True(setSuspended > reEnable, "nothing ever records that the suspend happened");
        Assert.True(setChanged > bcdedit, "nothing ever records that boot settings changed");
    }

    // Every substitution carries part of the status protocol - the sidecar
    // path, the registry key, and the four tokens the poller matches on - so a
    // placeholder that survives into the script is a run that can only ever
    // time out.
    [Fact]
    public void EveryGeneratedScriptSubstitutesEveryPlaceholder()
    {
        foreach (var plan in AllPlans())
        {
            if (plan.Steps.Count == 0)
                continue;
            var script = SigningFix.BuildScript(plan, nonce: 7);

            var left = System.Text.RegularExpressions.Regex.Match(script, "__[A-Za-z0-9]+__");
            Assert.False(left.Success, $"{plan.State}: {left.Value} was never substituted");

            // The values that had to land, named rather than counted.
            Assert.Contains(
                @"$hvciKey = 'HKLM:\SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity'",
                script, StringComparison.Ordinal);
            Assert.Contains("Write-Status 'running' ''", script, StringComparison.Ordinal);
            Assert.Contains("Write-Status 'failed' $detail", script, StringComparison.Ordinal);
            Assert.Contains("Write-Status 'rebooting'", script, StringComparison.Ordinal);
            Assert.Contains("Write-Status 'ok'", script, StringComparison.Ordinal);
        }
    }

    // The sidecar is the only channel this run has, and both ends have to name
    // the same file. The script used to rebuild the path from $env:TEMP while
    // the tray polled Path.GetTempPath(): the same file only while both sides
    // run as the same user, and NOT under "run as a different administrator"
    // on a standard-user PC, where every run then reported "did not report a
    // result" and bcdedit's own words were lost. So the path the tray polls is
    // substituted into the script literally, and nothing in the script
    // recomputes it.
    [Fact]
    public void TheScriptReportsIntoTheExactFileTheTrayPolls()
    {
        var plan = SigningFix.BuildPlan(false, true, false, resuming: false);
        var script = SigningFix.BuildScript(plan, nonce: 7);

        Assert.Contains(
            "$statusFile = '" + SigningFix.StatusSidecarPath(7) + "'",
            script, StringComparison.Ordinal);
        Assert.DoesNotContain("$env:TEMP", script, StringComparison.Ordinal);
        Assert.DoesNotContain("Join-Path", script, StringComparison.Ordinal);
    }

    [Fact]
    public void TheFirmwareScriptAsksForTheFirmwareRestartAndTouchesNoPolicy()
    {
        var plan = SigningFix.BuildPlan(true, true, false, resuming: false);
        var script = SigningFix.BuildScript(plan, nonce: 1);

        Assert.Contains("shutdown.exe /r /fw /t 0", script, StringComparison.Ordinal);
        Assert.Contains("manage-bde.exe -protectors -disable", script, StringComparison.Ordinal);
        Assert.DoesNotContain("bcdedit", script, StringComparison.Ordinal);
        Assert.DoesNotContain("-Name Enabled", script, StringComparison.Ordinal);
    }

    [Fact]
    public void TheRevertScriptSuspendsFirstAndThenPutsTheValuesBack()
    {
        var plan = SigningFix.BuildRevertPlan(
            testSigningOn: true, hvciOn: false, priorHvci: SystemConfigChecker.HvciState.On);
        var script = SigningFix.BuildScript(plan, nonce: 1);

        var suspend = script.IndexOf("manage-bde.exe -protectors -disable", StringComparison.Ordinal);
        var bcdedit = script.IndexOf("bcdedit.exe /set testsigning off", StringComparison.Ordinal);
        var hvci = script.IndexOf("-Name Enabled -Value 1", StringComparison.Ordinal);
        var shutdown = script.IndexOf("shutdown.exe /r /t 0", StringComparison.Ordinal);

        Assert.True(suspend >= 0 && bcdedit > suspend && hvci > bcdedit && shutdown > hvci,
            $"order was suspend={suspend} bcdedit={bcdedit} hvci={hvci} shutdown={shutdown}");
        Assert.DoesNotContain("testsigning on", script, StringComparison.Ordinal);
        Assert.DoesNotContain("-Value 0", script, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryRunnablePlanProducesAScriptThatEndsInExactlyOneShutdown()
    {
        foreach (var plan in AllPlans())
        {
            if (plan.Steps.Count == 0)
                continue;
            var script = SigningFix.BuildScript(plan, nonce: 1);

            var shutdowns = 0;
            var index = script.IndexOf("shutdown.exe", StringComparison.Ordinal);
            while (index >= 0)
            {
                shutdowns++;
                index = script.IndexOf("shutdown.exe", index + 1, StringComparison.Ordinal);
            }
            Assert.Equal(1, shutdowns);

            // The restart is reported in two writes, and the pair is what makes
            // "Confirmed" mean the restart was accepted. This used to pin
            // 'ok' BEFORE the shutdown, which is what let a refused restart -
            // /r /fw on firmware with no boot-to-firmware-UI support, /r under
            // a policy that blocks shutdowns - be reported as a successful one:
            // the poller broke out on 'ok' and the tray said the PC was
            // rebooting while the script was still finding out that it was not.
            //
            // So: 'rebooting' before the request, because Windows can tear the
            // process down the moment it is accepted, and 'ok' only after
            // shutdown.exe has returned 0. The refusal path is a Fail between
            // them, which overwrites 'rebooting' with 'failed'.
            var rebooting = script.IndexOf("Write-Status 'rebooting'", StringComparison.Ordinal);
            var request = script.IndexOf("shutdown.exe", StringComparison.Ordinal);
            var guard = script.IndexOf("if ($shutExit -ne 0)", request, StringComparison.Ordinal);
            var refused = script.IndexOf("Fail (", guard, StringComparison.Ordinal);
            var statusOk = script.IndexOf("Write-Status 'ok'", StringComparison.Ordinal);
            Assert.True(rebooting >= 0 && rebooting < request,
                $"rebooting={rebooting} shutdown={request}");
            Assert.True(guard > request && refused > guard,
                $"shutdown={request} guard={guard} refused={refused}");
            Assert.True(statusOk > refused, $"refused={refused} ok={statusOk}");
        }
    }

    [Fact]
    public void AScriptIsRefusedForAnyPlanThatWouldNotEndInARestart()
    {
        // The gate in front of the one elevated pass: a plan BuildPlan would
        // never produce does not get a script, so a caller that builds a record
        // by hand cannot run bcdedit or a reboot through this file.
        Assert.Throws<InvalidOperationException>(() => SigningFix.BuildScript(
            new SigningFixPlan(SigningFixState.Ready, [SigningStep.EnableTestSigning], "", null), 1));
        Assert.Throws<InvalidOperationException>(() => SigningFix.BuildScript(
            new SigningFixPlan(
                SigningFixState.Ready,
                [SigningStep.Reboot, SigningStep.EnableTestSigning],
                "",
                null),
            1));
        Assert.Throws<InvalidOperationException>(() => SigningFix.BuildScript(
            SigningFix.BuildPlan(false, false, true, false), 1));
        Assert.Throws<InvalidOperationException>(() => SigningFix.BuildScript(
            SigningFix.BuildPlan(true, true, false, resuming: true), 1));
    }

    // The state is part of the gate and not decoration. Unavailable means the
    // fix has already sent this user to firmware once and Secure Boot is still
    // on; a record in that state carrying a plausible step list is a caller
    // that built it by hand, and running it would be the reboot loop the state
    // exists to stop.
    [Fact]
    public void AScriptIsRefusedForAPlanWhoseStateIsNotRunnableEvenWhenItsStepsLookFine()
    {
        foreach (var state in new[] { SigningFixState.Unavailable, SigningFixState.NothingToDo })
        {
            var plan = new SigningFixPlan(
                state,
                [SigningStep.SuspendBitLocker, SigningStep.EnableTestSigning, SigningStep.Reboot],
                "",
                state == SigningFixState.Unavailable ? "Secure Boot is still on" : null);

            Assert.Throws<InvalidOperationException>(() => SigningFix.BuildScript(plan, 1));
        }
    }

    // Each step is idempotent on its own, so a repeat is not dangerous by
    // itself - but it is proof the plan did not come from BuildPlan, and a
    // plan of unknown origin is exactly what this file runs nothing for.
    [Fact]
    public void AScriptIsRefusedForAPlanThatRepeatsAStep()
    {
        Assert.Throws<InvalidOperationException>(() => SigningFix.BuildScript(
            new SigningFixPlan(
                SigningFixState.Ready,
                [SigningStep.SuspendBitLocker, SigningStep.SuspendBitLocker, SigningStep.Reboot],
                "",
                null),
            1));
    }

    // The sidecar's name crosses the elevation boundary - this process builds
    // it and hands it to the elevated script - so the nonce has to be a
    // positive number. Zero is the value a default-initialised counter has,
    // which is the one that would collide between two runs.
    [Fact]
    public void ANonPositiveNonceIsRefused()
    {
        foreach (long nonce in new long[] { 0, -1 })
            Assert.Throws<InvalidOperationException>(() => SigningFix.StatusSidecarPath(nonce));
    }

    // This script changes boot policy and nothing else, so it has no business
    // naming a driver installer, pnputil or a FLIP value - the same tripwire
    // DeviceEnable and DeviceRepair carry. Pinned as the property it protects:
    // the generated script names none of them.
    [Fact]
    public void TheScriptNamesNothingFromTheDriverInstallTripwire()
    {
        Assert.NotEmpty(DeviceEnable.ForbiddenNames);

        foreach (var plan in AllPlans())
        {
            if (plan.Steps.Count == 0)
                continue;
            var script = SigningFix.BuildScript(plan, nonce: 1);
            foreach (var name in DeviceEnable.ForbiddenNames)
                Assert.DoesNotContain(name, script, StringComparison.OrdinalIgnoreCase);
        }
    }
}
