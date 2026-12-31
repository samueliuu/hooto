using Hooto.Core;
using static Hooto.Core.Command;

namespace Hooto.Tests;

public sealed class SessionTests
{
    private static Session New(Mode mode = Mode.Universal, bool yolo = true) =>
        new(mode, new Preferences(Yolo: yolo, IdleMinutes: 1), TimeSpan.FromMilliseconds(500));

    private static Decision Send(Session s, Signal e, int ms) => s.Step(e, TimeSpan.FromMilliseconds(ms));
    private static Operation Expect(Decision decision, Command command)
    {
        Assert.NotNull(decision.Action);
        Assert.Equal(command, decision.Action.Command);
        return decision.Action;
    }
    private static Completed Ack(Operation op) => new(op.Turn, op.Id);
    private static readonly User Ctrl = new(Gesture.Hotkey);

    private static Session Listening(Mode mode = Mode.Universal, bool yolo = true)
    {
        var s = New(mode, yolo);
        var begin = Expect(Send(s, Ctrl, 0), Begin);
        Assert.Equal(mode, begin.Mode);
        Assert.Null(Send(s, Ack(begin), 50).Sound);
        Assert.Equal(Cue.Ready, Send(s, new Ready(begin.Turn), 120).Sound);
        Assert.Equal(Phase.Listening, s.State.Phase);
        return s;
    }

    [Fact]
    public void SwitchingAppsWhileWaitingOrSpeakingDoesNotChangeTheTurnOrDelayFinish()
    {
        var s = Listening();
        long turn = s.State.Turn;
        var activity = new User(Gesture.Activity);
        foreach (int ms in new[] { 1000, 30000, 60000, 90000 })
        {
            Assert.Null(Send(s, activity, ms).Action);
            Assert.Equal(turn, s.State.Turn);
            Assert.Equal(TimeSpan.FromMilliseconds(ms + 60000), s.Deadline);
        }
        Send(s, new Voice(turn, true), 91000);
        Assert.Null(Send(s, activity, 92000).Action);
        Send(s, new Voice(turn, false), 93000);
        Assert.Null(Send(s, activity, 97999).Action);
        var stop = Expect(Send(s, new Tick(), 98000), Finish);
        Assert.Equal(turn, stop.Turn);
        Assert.Null(Send(s, Ack(stop), 98050).Action);
        var enter = Expect(Send(s, new Ended(turn), 99000), Enter);
        var next = Expect(Send(s, Ack(enter), 99010), Begin);
        Send(s, Ack(next), 99020);
        Send(s, new Ready(next.Turn), 99030);
        Assert.Null(Send(s, new Tick(), 105000).Action);
        Assert.Equal(Phase.Listening, s.State.Phase);
        Assert.Equal(next.Turn, s.State.Turn);
    }

    private static Operation FinishSpeaking(Session s)
    {
        Send(s, new Voice(s.State.Turn, true), 200);
        Send(s, new Voice(s.State.Turn, false), 1100);
        Assert.Null(Send(s, new Tick(), 6099).Action);
        return Expect(Send(s, new Tick(), 6100), Finish);
    }

    [Theory]
    [InlineData(Mode.Universal, true, true)]
    [InlineData(Mode.Universal, false, false)]
    [InlineData(Mode.Hex, true, false)]
    [InlineData(Mode.Hex, false, false)]
    public void EndOfTurnRespectsEnterOwner(Mode mode, bool yolo, bool sendEnter)
    {
        var s = Listening(mode, yolo);
        var stop = FinishSpeaking(s);
        Assert.Null(Send(s, Ack(stop), 6150).Action);
        Assert.Null(Send(s, new Ready(stop.Turn), 6200).Sound);
        var result = Send(s, new Ended(stop.Turn), 8600);
        if (sendEnter)
        {
            var enter = Expect(result, Enter);
            Assert.Null(Send(s, new Ended(stop.Turn), 8601).Action);
            result = Send(s, Ack(enter), 8650);
        }
        var next = Expect(result, Begin);
        Assert.True(next.Turn > stop.Turn);
        Assert.Null(Send(s, new Ended(stop.Turn), 8700).Action);
        Assert.Null(Send(s, Ack(stop), 8710).Action);
        Assert.Equal(Phase.Starting, s.State.Phase);
        Send(s, Ack(next), 8720);
        Assert.Null(Send(s, new Ready(next.Turn), 8730).Sound);
        Assert.Equal(Phase.Listening, s.State.Phase);
    }

    [Fact]
    public void ObservationBeforeCommandCompletionDoesNotDuplicateWork()
    {
        var s = New();
        var begin = Expect(Send(s, Ctrl, 0), Begin);
        Assert.Null(Send(s, new Ready(begin.Turn), 15).Sound);
        Assert.Equal(Cue.Ready, Send(s, Ack(begin), 40).Sound);
        Assert.Null(Send(s, new Ready(begin.Turn), 120).Sound);
        var stop = FinishSpeaking(s);
        Assert.Null(Send(s, new Ended(stop.Turn), 6120).Action);
        Expect(Send(s, Ack(stop), 6150), Enter);
        Assert.Null(Send(s, Ack(stop), 6200).Action);
    }

    [Fact]
    public void NoSpeechDoesNotFinishAndSpeechResetsSilence()
    {
        var s = Listening();
        long turn = s.State.Turn;
        Assert.Null(Send(s, new Tick(), 6000).Action);
        Send(s, new Voice(turn, true), 6200);
        Send(s, new Voice(turn, false), 7000);
        Send(s, new Voice(turn, true), 11999);
        Assert.Null(Send(s, new Tick(), 12000).Action);
        Assert.Null(Send(s, new Tick(), 80000).Action);
        Send(s, new Voice(turn, false), 80100);
        Expect(Send(s, new Tick(), 85100), Finish);
    }

    [Fact]
    public void HoldDoesNotInventSpeechOrStartAnEmptyTurn()
    {
        var s = New();
        Send(s, new User(Gesture.HoldStart), 0);
        Assert.Null(Send(s, new User(Gesture.HoldRelease), 1000).Action);
        Assert.Equal(Phase.Off, s.State.Phase);

        s = Listening();
        Send(s, new User(Gesture.HoldStart), 400);
        Assert.Null(s.Deadline);
        Assert.Null(Send(s, new Tick(), 70000).Action);
        Assert.Null(Send(s, new User(Gesture.HoldRelease), 71000).Sound);
        Assert.Null(Send(s, new Tick(), 77000).Action);
        Assert.Equal(TimeSpan.FromMilliseconds(131000), s.Deadline);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FirstAltTakesOverBeforeOrDuringSpeechAndOnlyTheNextTapFinishes(bool alreadySpeaking)
    {
        var s = Listening();
        long turn = s.State.Turn;
        Send(s, new Configure(new(AltTakeover: true, IdleMinutes: 1)), 150);
        if (alreadySpeaking) Send(s, new Voice(turn, true), 200);
        Assert.Null(Send(s, new RightAlt(turn, AltGesture.Press), 300).Action);
        var manual = Send(s, new RightAlt(turn, AltGesture.Tap), 400);
        Assert.True(manual.State.Manual);
        Assert.Null(manual.Action);
        Assert.Null(manual.Sound);
        if (!alreadySpeaking) Send(s, new Voice(turn, true), 500);
        Send(s, new Voice(turn, false), 1000);
        Send(s, new User(Gesture.HoldStart), 2000);
        Send(s, new User(Gesture.HoldRelease), 3000);
        Assert.Null(s.Deadline);
        Assert.Null(Send(s, new Tick(), 70000).Action);
        Assert.Null(Send(s, new RightAlt(turn, AltGesture.Press), 70100).Action);
        var stop = Expect(Send(s, new RightAlt(turn, AltGesture.Tap), 70200), Finish);
        Assert.Equal(turn, stop.Turn);
        Send(s, Ack(stop), 70300);
        var enter = Expect(Send(s, new Ended(turn), 71000), Enter);
        var next = Expect(Send(s, Ack(enter), 71001), Begin);
        Send(s, Ack(next), 71050);
        Assert.False(Send(s, new Ready(next.Turn, true), 71100).State.Manual);
        Send(s, new RightAlt(turn, AltGesture.Tap), 71200);
        Send(s, new Voice(next.Turn, false), 72000);
        Expect(Send(s, new Tick(), 77000), Finish);
    }

    [Fact]
    public void AltChordOrDisabledTakeoverKeepsTheOriginalPause()
    {
        var s = Listening();
        long turn = s.State.Turn;
        Send(s, new Voice(turn, true), 200);
        Send(s, new Voice(turn, false), 300);
        Send(s, new RightAlt(turn, AltGesture.Press), 400);
        Assert.False(Send(s, new RightAlt(turn, AltGesture.Tap), 500).State.Manual);
        Send(s, new Configure(new(AltTakeover: true)), 600);
        Send(s, new RightAlt(turn, AltGesture.Press), 5299);
        Assert.Null(Send(s, new Tick(), 5300).Action);
        Send(s, new RightAlt(turn, AltGesture.Chord), 5350);
        Assert.False(s.State.Manual);
        Expect(Send(s, new Tick(), 5350), Finish);
    }

    [Fact]
    public void TurningOffTakeoverRestartsThePauseWithoutCuttingOffTheCurrentPhrase()
    {
        var s = Listening();
        long turn = s.State.Turn;
        Send(s, new Configure(new(AltTakeover: true)), 150);
        Send(s, new Voice(turn, true), 200);
        Send(s, new RightAlt(turn, AltGesture.Press), 300);
        Send(s, new RightAlt(turn, AltGesture.Tap), 400);
        Send(s, new Voice(turn, false), 500);
        Assert.False(Send(s, new Configure(new()), 10500).State.Manual);
        Assert.Null(Send(s, new Tick(), 15499).Action);
        Expect(Send(s, new Tick(), 15500), Finish);
    }

    [Fact]
    public void SilenceDuringHoldStartsCountingOnlyAtRelease()
    {
        var s = Listening();
        long turn = s.State.Turn;
        Send(s, new Voice(turn, true), 200);
        Send(s, new User(Gesture.HoldStart), 400);
        Send(s, new Voice(turn, false), 1000);
        Assert.Null(s.Deadline);
        Assert.Null(Send(s, new Tick(), 12000).Action);
        Send(s, new Configure(new(SilenceSeconds: 3)), 12100);
        Assert.Null(s.Deadline);
        Assert.Null(Send(s, new User(Gesture.HoldRelease), 13000).Action);
        Assert.Equal(TimeSpan.FromMilliseconds(16000), s.Deadline);
        Assert.Null(Send(s, new Tick(), 15999).Action);
        Expect(Send(s, new Tick(), 16000), Finish);
    }

    [Fact]
    public void SpeechAcrossReleaseKeepsTheOriginalTurnOpen()
    {
        var s = Listening();
        long turn = s.State.Turn;
        Send(s, new User(Gesture.HoldStart), 300);
        Send(s, new Voice(turn, true), 800);
        Send(s, new User(Gesture.HoldRelease), 4000);
        Assert.Null(s.Deadline);
        Assert.Null(Send(s, new Tick(), 10000).Action);
        Send(s, new Voice(turn, false), 12000);
        Assert.Equal(TimeSpan.FromMilliseconds(17000), s.Deadline);
        Assert.Equal(turn, Expect(Send(s, new Tick(), 17000), Finish).Turn);
    }

    [Fact]
    public void ChordRestoresOriginalDeadlineAndTapStillCancels()
    {
        var s = Listening();
        long turn = s.State.Turn;
        Send(s, new Voice(turn, true), 200);
        Send(s, new Voice(turn, false), 500);
        Send(s, new User(Gesture.HoldStart), 5200);
        Send(s, new User(Gesture.HoldAbort), 5300);
        Assert.Equal(TimeSpan.FromMilliseconds(5500), s.Deadline);
        Send(s, new User(Gesture.HoldStart), 5499);
        Assert.Null(Send(s, new Tick(), 5500).Action);
        Expect(Send(s, Ctrl, 5560), Cancel);
    }

    [Theory]
    [InlineData(Mode.Universal, 1209)]
    [InlineData(Mode.Hex, 9)]
    public void SingleTapCancelsImmediatelyAndClosesOnce(Mode mode, int delay)
    {
        var s = Listening(mode);
        var cancel = Expect(Send(s, Ctrl, 1000), Cancel);
        Send(s, Ack(cancel), 1002);
        if (delay > 500)
        {
            var feedback = Send(s, new Tick(), 1500);
            Assert.Equal(Cue.Closed, feedback.Sound);
            Assert.Equal(Phase.Finishing, feedback.State.Phase);
            Assert.Null(feedback.Action);
        }
        var result = Send(s, new Ended(cancel.Turn), 1000 + delay);
        if (delay < 500)
        {
            Assert.Null(result.Action);
            Assert.Null(result.Sound);
            Assert.Equal(Phase.Finishing, result.State.Phase);
            Assert.Null(Send(s, new Tick(), 1499).Action);
            result = Send(s, new Tick(), 1500);
        }
        Assert.Null(result.Action);
        Assert.Equal(Phase.Off, result.State.Phase);
        Assert.Equal(delay < 500 ? Cue.Closed : (Cue?)null, result.Sound);
        Assert.Null(s.Deadline);
        Assert.Null(Send(s, new Tick(), 2500).Sound);
        var restart = Expect(Send(s, Ctrl, 3000), Begin);
        Send(s, Ack(restart), 3050);
        Assert.Equal(Cue.Ready, Send(s, new Ready(restart.Turn), 3100).Sound);
    }

    [Theory]
    [InlineData(Mode.Universal, false)]
    [InlineData(Mode.Hex, true)]
    public void DoubleTapCancelsOnceAndAnnouncesOnlyTheNextReady(Mode mode, bool quickEnd)
    {
        var s = Listening(mode);
        var cancel = Expect(Send(s, Ctrl, 1000), Cancel);
        Send(s, Ack(cancel), 1005);
        var end = new Ended(cancel.Turn);
        if (quickEnd)
        {
            var waiting = Send(s, end, 1010);
            Assert.Null(waiting.Action);
            Assert.Null(waiting.Sound);
            Assert.Equal(Phase.Finishing, waiting.State.Phase);
        }
        var result = Send(s, Ctrl, 1200);
        if (!quickEnd)
        {
            Assert.Null(result.Action);
            Assert.Null(Send(s, new Tick(), 1500).Action);
            result = Send(s, end, 2209);
        }
        var next = Expect(result, Begin);
        Assert.Null(result.Sound);
        Assert.Equal(Phase.Starting, result.State.Phase);
        Assert.Null(Send(s, new Ready(next.Turn), 2300).Sound);
        Assert.Equal(Cue.Ready, Send(s, Ack(next), 2340).Sound);
        Assert.Null(Send(s, new Ready(next.Turn), 2350).Sound);
        Assert.Equal(Phase.Listening, s.State.Phase);
        Assert.Null(Send(s, end, 2400).Action);
        Assert.Null(Send(s, new Tick(), 2500).Action);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AcknowledgedStopClosesQuietlyAtCloseGraceBound(bool cancel)
    {
        var s = Listening();
        Operation stop;
        int closeAt;
        if (cancel)
        {
            stop = Expect(Send(s, Ctrl, 1000), Cancel);
            Send(s, Ack(stop), 1005);
            closeAt = 1000;
        }
        else
        {
            stop = FinishSpeaking(s);
            Send(s, Ack(stop), 6150);
            closeAt = 6200;
            Assert.Null(Send(s, Ctrl, closeAt).Sound);
        }

        var beforeConfirm = Send(s, new Tick(), closeAt + 499);
        Assert.Equal(Phase.Finishing, beforeConfirm.State.Phase);
        Assert.False(beforeConfirm.State.StandbyPending);
        Assert.Null(beforeConfirm.Sound);
        Assert.Null(beforeConfirm.Action);

        var confirmed = Send(s, new Tick(), closeAt + 500);
        Assert.Equal(Phase.Finishing, confirmed.State.Phase);
        Assert.True(confirmed.State.StandbyPending);
        Assert.Equal(Cue.Closed, confirmed.Sound);
        Assert.Null(confirmed.Action);
        var graceEnd = closeAt + 3500;
        Assert.Equal(TimeSpan.FromMilliseconds(graceEnd), s.Deadline);

        var steady = Send(s, new Tick(), graceEnd - 1);
        Assert.Equal(Phase.Finishing, steady.State.Phase);
        Assert.True(steady.State.StandbyPending);
        Assert.Null(steady.Sound);
        Assert.Null(steady.Action);

        var closed = Send(s, new Tick(), graceEnd);
        Assert.Equal(Phase.Off, closed.State.Phase);
        Assert.False(closed.State.StandbyPending);
        Assert.Null(closed.Sound);
        Assert.Null(closed.Action);
        Assert.Null(s.Deadline);

        Assert.Null(Send(s, new Ended(stop.Turn), graceEnd + 1).Action);
        var quiet = Send(s, new Tick(), graceEnd + 1000);
        Assert.Null(quiet.Action);
        Assert.Null(quiet.Sound);
        var restart = Expect(Send(s, Ctrl, graceEnd + 1001), Begin);
        Assert.True(restart.Turn > stop.Turn);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReopenQueuedDuringCloseGraceStartsFreshTurnAtEndedOrBound(bool endFirst)
    {
        var s = Listening();
        var cancel = Expect(Send(s, Ctrl, 1000), Cancel);
        Send(s, Ack(cancel), 1005);
        Assert.Equal(Cue.Closed, Send(s, new Tick(), 1500).Sound);

        var queued = Send(s, Ctrl, 2000);
        Assert.Null(queued.Action);
        Assert.Null(queued.Sound);
        Assert.True(queued.State.StandbyPending);
        Assert.Equal(TimeSpan.FromMilliseconds(4500), s.Deadline);

        Decision started;
        if (endFirst)
        {
            started = Send(s, new Ended(cancel.Turn), 3000);
        }
        else
        {
            Assert.Null(Send(s, new Tick(), 4499).Action);
            started = Send(s, new Tick(), 4500);
        }

        var begin = Expect(started, Begin);
        Assert.Null(started.Sound);
        Assert.True(begin.Turn > cancel.Turn);
        Assert.Equal(Phase.Starting, started.State.Phase);
        Assert.False(started.State.StandbyPending);
        if (!endFirst)
            Assert.Null(Send(s, new Ended(cancel.Turn), 4510).Action);
        Assert.Null(Send(s, Ack(begin), 4520).Action);
        Assert.Equal(Cue.Ready, Send(s, new Ready(begin.Turn), 4530).Sound);
    }

    [Fact]
    public void DoubleTapBeforeStandbyStillBoundsTheOldObservation()
    {
        var s = Listening();
        var cancel = Expect(Send(s, Ctrl, 1000), Cancel);
        Send(s, Ctrl, 1150);
        Send(s, Ack(cancel), 1200);
        var restart = Send(s, new Tick(), 4200);
        Assert.Equal(Phase.Starting, restart.State.Phase);
        Assert.Null(restart.Sound);
        var begin = Expect(restart, Begin);
        Assert.True(begin.Turn > cancel.Turn);
        Assert.Null(Send(s, new Ended(cancel.Turn), 4201).Action);
    }

    [Fact]
    public void ReleaseExpiryDoesNotSplitANewDoubleTap()
    {
        var s = Listening();
        var cancel = Expect(Send(s, Ctrl, 1000), Cancel);
        Send(s, Ack(cancel), 1100);
        Send(s, Ctrl, 1150);
        Send(s, Ctrl, 4000);
        var pending = Send(s, new Tick(), 4150);
        Assert.Null(pending.Sound);
        Assert.Equal(Phase.Finishing, pending.State.Phase);
        Assert.Equal(TimeSpan.FromMilliseconds(4500), s.Deadline);
        Assert.Null(Send(s, Ctrl, 4200).Sound);
        var restart = Send(s, new Tick(), 4201);
        Assert.Null(restart.Sound);
        Expect(restart, Begin);
    }

    [Fact]
    public void RepeatedTapsDoNotExtendCloseGraceAndCanCancelQueuedReopen()
    {
        var s = Listening();
        var cancel = Expect(Send(s, Ctrl, 1000), Cancel);
        Send(s, Ack(cancel), 1005);
        Assert.Equal(Cue.Closed, Send(s, new Tick(), 1500).Sound);
        var graceEnd = TimeSpan.FromMilliseconds(4500);

        foreach (var ms in new[] { 2000, 2100, 2200, 3000, 3100 })
        {
            var tap = Send(s, Ctrl, ms);
            Assert.Null(tap.Action);
            Assert.Null(tap.Sound);
            Assert.True(tap.State.StandbyPending);
            Assert.Equal(graceEnd, s.Deadline);
        }

        Assert.Equal(Phase.Finishing, Send(s, new Tick(), 4499).State.Phase);
        var closed = Send(s, new Tick(), 4500);
        Assert.Equal(Phase.Off, closed.State.Phase);
        Assert.False(closed.State.StandbyPending);
        Assert.Null(closed.Action);
        Assert.Null(closed.Sound);
        Assert.Null(s.Deadline);
        Assert.Null(Send(s, new Ended(cancel.Turn), 4501).Action);
    }

    [Fact]
    public void CloseConfirmationAcrossOriginalFinishDeadlineStillGetsFullGrace()
    {
        var s = Listening();
        var stop = FinishSpeaking(s);
        Send(s, Ack(stop), 6150);
        Assert.Null(Send(s, Ctrl, 20800).Sound);
        Assert.Equal(TimeSpan.FromMilliseconds(21100), s.Deadline);

        var waiting = Send(s, new Tick(), 21100);
        Assert.Equal(Phase.Finishing, waiting.State.Phase);
        Assert.False(waiting.State.StandbyPending);
        Assert.Null(waiting.Sound);
        Assert.Null(waiting.Action);
        Assert.Equal(TimeSpan.FromMilliseconds(21300), s.Deadline);

        var confirmed = Send(s, new Tick(), 21300);
        Assert.Equal(Phase.Finishing, confirmed.State.Phase);
        Assert.True(confirmed.State.StandbyPending);
        Assert.Equal(Cue.Closed, confirmed.Sound);
        Assert.Equal(TimeSpan.FromMilliseconds(24300), s.Deadline);

        var closed = Send(s, new Tick(), 24300);
        Assert.Equal(Phase.Off, closed.State.Phase);
        Assert.Null(closed.Sound);
        Assert.Null(closed.Action);
    }

    [Fact]
    public void HexCloseKeepsNormalFinishTimeout()
    {
        var s = Listening(Mode.Hex);
        var cancel = Expect(Send(s, Ctrl, 1000), Cancel);
        Send(s, Ack(cancel), 1005);
        var confirmed = Send(s, new Tick(), 1500);
        Assert.Equal(Cue.Closed, confirmed.Sound);
        Assert.True(confirmed.State.StandbyPending);
        Assert.Equal(TimeSpan.FromMilliseconds(16000), s.Deadline);

        Assert.Equal(Phase.Finishing, Send(s, new Tick(), 15999).State.Phase);
        var fault = Send(s, new Tick(), 16000);
        Assert.Equal(Phase.Fault, fault.State.Phase);
        Assert.Equal(Cue.Fault, fault.Sound);
        Assert.Null(fault.Action);
    }

    [Fact]
    public void UnacknowledgedCancelNeverStartsCloseGrace()
    {
        var s = Listening();
        Expect(Send(s, Ctrl, 1000), Cancel);
        var waiting = Send(s, new Tick(), 15999);
        Assert.Equal(Phase.Finishing, waiting.State.Phase);
        Assert.False(waiting.State.StandbyPending);
        Assert.Null(waiting.Sound);
        Assert.Equal(TimeSpan.FromMilliseconds(16000), s.Deadline);

        var fault = Send(s, new Tick(), 16000);
        Assert.Equal(Phase.Fault, fault.State.Phase);
        Assert.Equal(Cue.Fault, fault.Sound);
        Assert.Null(fault.Action);
    }

    [Fact]
    public void FailedCancelStillFaultsWithoutCloseGrace()
    {
        var s = Listening();
        var cancel = Expect(Send(s, Ctrl, 1000), Cancel);
        var fault = Send(s, new Completed(cancel.Turn, cancel.Id, false), 1005);
        Assert.Equal(Phase.Fault, fault.State.Phase);
        Assert.Equal(Cue.Fault, fault.Sound);
        Assert.Null(fault.Action);
    }

    [Fact]
    public void ExitDuringFinishingKeepsNormalFinishTimeout()
    {
        var s = Listening();
        var stop = FinishSpeaking(s);
        Send(s, Ack(stop), 6150);
        Assert.Null(Send(s, new User(Gesture.Exit), 6200).Action);
        Assert.Equal(TimeSpan.FromMilliseconds(21100), s.Deadline);
        Assert.Equal(Phase.Finishing, Send(s, new Tick(), 21099).State.Phase);

        var fault = Send(s, new Tick(), 21100);
        Assert.Equal(Phase.Fault, fault.State.Phase);
        Assert.True(fault.State.Exiting);
        Assert.Equal(Cue.Fault, fault.Sound);
    }

    [Fact]
    public void EarlyEndRearmsWithoutStoppingOrSending()
    {
        var s = Listening();
        Send(s, new Voice(s.State.Turn, true), 200);
        Expect(Send(s, new Ended(s.State.Turn), 800), Begin);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ClosingAfterStopSuppressesPendingEnterEvenIfReopened(bool reopen)
    {
        var s = Listening();
        var stop = FinishSpeaking(s);
        Send(s, Ack(stop), 6150);
        Assert.Null(Send(s, Ctrl, 6200).Action);
        if (reopen) Assert.Null(Send(s, Ctrl, 6250).Action);
        var result = Send(s, new Ended(stop.Turn), 6800);
        if (reopen) Expect(result, Begin);
        else
        {
            Assert.Null(result.Action);
            Assert.Equal(Phase.Off, result.State.Phase);
        }
    }

    [Fact]
    public void SwitchingModesWhileFinishingSuppressesEnterAndStaysOff()
    {
        var s = Listening();
        var stop = FinishSpeaking(s);
        Assert.Null(Send(s, new SelectMode(Mode.Hex), 6110).Action);
        Send(s, Ack(stop), 6150);
        var result = Send(s, new Ended(stop.Turn), 7000);
        Assert.Null(result.Action);
        Assert.Null(result.Sound);
        Assert.Equal(Phase.Off, result.State.Phase);
        Assert.Equal(Mode.Hex, result.State.Mode);
        Assert.Equal(Mode.Hex, Expect(Send(s, Ctrl, 9000), Begin).Mode);
    }

    [Fact]
    public void RapidTapsDuringAudioPreparationStayOffUntilAPause()
    {
        var s = new Session(Mode.Universal, new(), TimeSpan.FromMilliseconds(500), prepareAudio: true);
        var prepare = Expect(Send(s, Ctrl, 0), PrepareAudio);
        var close = Send(s, Ctrl, 100);
        Assert.Equal(Phase.Off, close.State.Phase);
        Assert.Null(close.Sound);
        Assert.Null(Send(s, Ack(prepare), 150).Action);
        for (int ms = 300; ms <= 1900; ms += 200)
        {
            var extra = Send(s, Ctrl, ms);
            Assert.Equal(Phase.Off, extra.State.Phase);
            Assert.Null(extra.Action);
            Assert.Null(extra.Sound);
        }
        Expect(Send(s, Ctrl, 2500), PrepareAudio);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(20)]
    public void RapidTapsWhileListeningRestartJustOnce(int taps)
    {
        var s = Listening();
        var cancel = Expect(Send(s, Ctrl, 1000), Cancel);
        Send(s, Ack(cancel), 1020);
        Send(s, Ctrl, 1100);
        Assert.Null(Send(s, Ctrl, 1200).Action);
        var next = Expect(Send(s, new Ended(cancel.Turn), 1250), Begin);
        Send(s, Ack(next), 1280);
        Assert.Equal(Cue.Ready, Send(s, new Ready(next.Turn), 1290).Sound);
        for (int i = 3; i < taps; i++)
        {
            Send(s, new User(Gesture.HoldStart), 990 + i * 100);
            var extra = Send(s, Ctrl, 1000 + i * 100);
            Assert.Null(extra.Action);
            Assert.Null(extra.Sound);
            Assert.Equal(Phase.Listening, extra.State.Phase);
            Assert.NotNull(s.Deadline);
        }
        Expect(Send(s, Ctrl, 1500 + taps * 100), Cancel);
    }

    [Fact]
    public void RapidTapsFromStandbyStayOffEvenIfRecordingStartsBeforeSecondTap()
    {
        var s = New();
        var begin = Expect(Send(s, Ctrl, 0), Begin);
        Send(s, Ack(begin), 40);
        Send(s, new Ready(begin.Turn), 95);
        var cancel = Expect(Send(s, Ctrl, 150), Cancel);
        Send(s, Ack(cancel), 160);
        Send(s, new Ended(begin.Turn), 200);
        Assert.Null(Send(s, Ctrl, 300).Action);
        Assert.Equal(Phase.Off, Send(s, new Tick(), 650).State.Phase);
        Assert.Null(Send(s, Ctrl, 750).Action);
        Expect(Send(s, Ctrl, 1250), Begin);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [InlineData(null)]
    public void CancelledStartStaysQuietWhetherBeginSucceedsFailsOrStalls(bool? success)
    {
        var s = new Session(Mode.Universal, new(), TimeSpan.FromMilliseconds(500), prepareAudio: true);
        var prepare = Expect(Send(s, Ctrl, 0), PrepareAudio);
        var begin = Expect(Send(s, Ack(prepare), 80), Begin);
        Send(s, Ctrl, 105);
        if (success.HasValue)
            Assert.Null(Send(s, new Completed(begin.Turn, begin.Id, success.Value), 120).Sound);
        Send(s, new Tick(), 605);
        var closed = Send(s, new Tick(), 3080);
        Assert.Equal(Phase.Off, closed.State.Phase);
        Assert.Null(closed.Sound);
        Assert.Null(closed.Action);
        Assert.Null(s.Deadline);
        Expect(Send(s, Ctrl, 3100), PrepareAudio);
    }

    [Fact]
    public void FreshTapAfterCancelledStartupCanReopenBeforeTheOldDeadline()
    {
        var s = New();
        var first = Expect(Send(s, Ctrl, 0), Begin);
        Send(s, Ack(first), 40);
        Send(s, Ctrl, 120);
        Send(s, new Tick(), 620);
        var reopen = Send(s, Ctrl, 850);
        if (reopen.Action is null) reopen = Send(s, new Tick(), 3000);
        var next = Expect(reopen, Begin);
        Assert.NotEqual(first.Turn, next.Turn);
        Send(s, Ack(next), 3040);
        Assert.Equal(Phase.Listening, Send(s, new Ready(next.Turn), 3100).State.Phase);
    }

    [Fact]
    public void IdleJustBeforeDeadlineStillAllowsTimeForTheRecordingToStart()
    {
        var s = New();
        var begin = Expect(Send(s, Ctrl, 0), Begin);
        Send(s, new InputAvailability(begin.Turn, InputBusyReason.WindowVisible), 10);
        Send(s, new InputAvailability(begin.Turn, null), 2990);
        Assert.Equal(Phase.Starting, Send(s, new Tick(), 3000).State.Phase);
        Send(s, Ack(begin), 3030);
        Assert.Equal(Phase.Listening, Send(s, new Ready(begin.Turn), 3120).State.Phase);
    }

    [Fact]
    public void CancellingWhileBusyDiscardsTheLateIdleNotification()
    {
        var s = New();
        var begin = Expect(Send(s, Ctrl, 0), Begin);
        Send(s, new InputAvailability(begin.Turn, InputBusyReason.WindowVisible), 20);
        var closed = Send(s, Ctrl, 660);
        Assert.Equal(Phase.Off, closed.State.Phase);
        Assert.Null(closed.Sound);
        Assert.Null(Send(s, new InputAvailability(begin.Turn, null), 900).Action);
        Assert.Null(s.Deadline);
    }

    [Fact]
    public void UncancelledStartStillReportsMissingRecording()
    {
        var s = New();
        var begin = Expect(Send(s, Ctrl, 0), Begin);
        Send(s, Ack(begin), 40);
        var result = Send(s, new Tick(), 3000);
        Assert.Equal(Phase.Fault, result.State.Phase);
        Assert.Equal(Cue.Fault, result.Sound);
    }

    [Fact]
    public void DoubleTapFromStandbyCancelsALateRecording()
    {
        var s = New();
        var begin = Expect(Send(s, Ctrl, 0), Begin);
        Send(s, Ack(begin), 40);
        Send(s, Ctrl, 100);
        Send(s, new Tick(), 600);
        var cancel = Expect(Send(s, new Ready(begin.Turn), 900), Cancel);
        Send(s, Ack(cancel), 910);
        Assert.Equal(Phase.Off, Send(s, new Ended(begin.Turn), 960).State.Phase);
        Assert.Null(Send(s, new Tick(), 3000).Action);
    }

    [Fact]
    public void ExitWhileStartingWaitsForOwnedRecording()
    {
        var s = New();
        var begin = Expect(Send(s, Ctrl, 0), Begin);
        Assert.Null(Send(s, new User(Gesture.Exit), 5).Action);
        Assert.Null(Send(s, Ack(begin), 45).Action);
        var ready = Send(s, new Ready(begin.Turn), 110);
        var cancel = Expect(ready, Cancel);
        Assert.Null(ready.Sound);
        Assert.False(Send(s, Ack(cancel), 160).State.Exiting);
        Assert.True(Send(s, new Ended(begin.Turn), 1000).State.Exiting);
    }

    [Fact]
    public void AutoStartIsQuietAndManualTrayTogglesAnnounceEachTransition()
    {
        var s = new Session(Mode.Universal, new(), TimeSpan.FromMilliseconds(500), prepareAudio: true);
        var tray = new User(Gesture.TrayToggle);
        var prepare = Expect(Send(s, new User(Gesture.AutoStart), 0), PrepareAudio);
        var begin = Expect(Send(s, Ack(prepare), 20), Begin);
        Send(s, Ack(begin), 60);
        Assert.Null(Send(s, new Ready(begin.Turn), 100).Sound);
        Assert.Equal(Phase.Listening, s.State.Phase);
        var cancel = Expect(Send(s, tray, 200), Cancel);
        Assert.Equal(Cue.Closed, Send(s, Ack(cancel), 230).Sound);
        Assert.Null(Send(s, new Ended(cancel.Turn), 360).Sound);
        prepare = Expect(Send(s, tray, 450), PrepareAudio);
        begin = Expect(Send(s, Ack(prepare), 500), Begin);
        Send(s, Ack(begin), 540);
        Assert.Equal(Cue.Ready, Send(s, new Ready(begin.Turn), 600).Sound);
    }

    [Fact]
    public void IdleTimerSurvivesReopeningAndIgnoresSyntheticActivity()
    {
        var s = Listening();
        Send(s, new User(Gesture.Activity), 10000);
        var begin = Expect(Send(s, new Ended(s.State.Turn), 50000), Begin);
        Send(s, Ack(begin), 50050);
        Assert.Null(Send(s, new Ready(begin.Turn), 50100).Sound);
        Assert.Null(Send(s, new Tick(), 69999).Action);
        var cancel = Expect(Send(s, new Tick(), 70000), Cancel);
        Send(s, Ack(cancel), 70010);
        var closed = Send(s, new Ended(cancel.Turn), 70400);
        Assert.Equal(Phase.Off, closed.State.Phase);
        Assert.Null(closed.Sound);
        Assert.Null(Send(s, new User(Gesture.Activity), 71000).Action);
    }

    [Fact]
    public void ExitIsHonoredWhenTheDriverFailsDuringShutdown()
    {
        var s = Listening();
        var cancel = Expect(Send(s, new User(Gesture.Exit), 500), Cancel);
        var result = Send(s, new Completed(cancel.Turn, cancel.Id, false), 550);
        Assert.True(result.State.Exiting);
        Assert.Null(result.Action);
    }

    [Fact]
    public void InitialHiddenWindowDoesNotEndANewTurn()
    {
        var s = New();
        var begin = Expect(Send(s, Ctrl, 0), Begin);
        Send(s, new Ended(begin.Turn), 10);
        Send(s, Ack(begin), 40);
        var result = Send(s, new Ready(begin.Turn), 110);
        Assert.Equal(Phase.Listening, result.State.Phase);
        Assert.Equal(Cue.Ready, result.Sound);
        Assert.Null(result.Action);
    }

    [Fact]
    public void IdleCloseDoesNotKeepSchedulingExpiredIdleDeadline()
    {
        var s = Listening();
        Expect(Send(s, new Tick(), 60000), Cancel);
        Assert.Equal(TimeSpan.FromSeconds(75), s.Deadline);
    }

    [Fact]
    public void MouseEventAtDoubleClickDeadlineCannotStrandACompletedCancellation()
    {
        var s = Listening(Mode.Hex);
        var cancel = Expect(Send(s, Ctrl, 1000), Cancel);
        Send(s, Ack(cancel), 1010);
        Send(s, new Ended(cancel.Turn), 1020);
        var activity = Send(s, new User(Gesture.Activity), 1500);
        Assert.Null(activity.Action);
        Assert.Equal(TimeSpan.FromMilliseconds(1500), s.Deadline);
        var closed = Send(s, new Tick(), 1500);
        Assert.Equal(Phase.Off, closed.State.Phase);
        Assert.Equal(Cue.Closed, closed.Sound);
    }

    [Fact]
    public void AlreadyEndedStartDoesNotSendEscToApplication()
    {
        var s = New();
        var begin = Expect(Send(s, Ctrl, 0), Begin);
        Send(s, new Ready(begin.Turn), 10);
        Send(s, new Ended(begin.Turn), 15);
        Send(s, new User(Gesture.TrayToggle), 20);
        var result = Send(s, Ack(begin), 40);
        Assert.Null(result.Action);
        Assert.Equal(Phase.Off, result.State.Phase);
    }

    [Fact]
    public void FailedEnterIsNeverReplayedWhenDictationRecovers()
    {
        var s = Listening();
        var stop = FinishSpeaking(s);
        Send(s, Ack(stop), 6150);
        var enter = Expect(Send(s, new Ended(stop.Turn), 6200), Enter);
        var result = Send(s, new Completed(enter.Turn, enter.Id, false), 6210);
        Assert.Equal(Phase.Fault, result.State.Phase);
        Assert.Null(result.Action);
        Assert.Null(Send(s, Ack(enter), 6300).Action);
        var next = Expect(Send(s, new Tick(), 8210), Begin);
        Assert.NotEqual(enter.Turn, next.Turn);
        Assert.Null(Send(s, Ack(enter), 8300).Action);
    }

    [Fact]
    public void ConfigurationAppliesToThisTurnAndMutesAllCues()
    {
        var s = New();
        Send(s, new Configure(new Preferences(Yolo: false, Sounds: false, SilenceSeconds: 3)), 0);
        var begin = Expect(Send(s, new User(Gesture.TrayToggle), 10), Begin);
        Send(s, Ack(begin), 60);
        Assert.Null(Send(s, new Ready(begin.Turn, Speaking: true), 100).Sound);
        Send(s, new Voice(begin.Turn, false), 500);
        var stop = Expect(Send(s, new Tick(), 3500), Finish);
        Send(s, Ack(stop), 3550);
        var next = Expect(Send(s, new Ended(begin.Turn), 3700), Begin);
        Assert.Null(Send(s, new Faulted(next.Turn), 3800).Sound);
        Assert.Equal(Phase.Fault, s.State.Phase);
    }

    [Fact]
    public void CloseBeforeEndKeepsTextWithoutPressingEnter()
    {
        var s = Listening();
        var stop = FinishSpeaking(s);
        Send(s, Ack(stop), 6150);
        Assert.Null(Send(s, new User(Gesture.TrayToggle), 6250).Action);
        var result = Send(s, new Ended(stop.Turn), 6500);
        Assert.Null(result.Action);
        Assert.Equal(Phase.Off, result.State.Phase);
    }

    [Fact]
    public void SlowResultWaitsForRealEndThenSendsOnceAndContinues()
    {
        var s = Listening();
        var stop = FinishSpeaking(s);
        Send(s, Ack(stop), 6150);
        var result = Send(s, new Tick(), 21200);
        Assert.Equal(Phase.Finishing, result.State.Phase);
        Assert.Equal(Cue.Fault, result.Sound);
        Assert.Null(result.Action);
        Assert.Null(Send(s, new Tick(), 22500).Sound);
        var enter = Expect(Send(s, new Ended(stop.Turn), 24100), Enter);
        Assert.Null(Send(s, new Ended(stop.Turn), 24101).Action);
        var next = Expect(Send(s, Ack(enter), 24110), Begin);
        Assert.NotEqual(stop.Turn, next.Turn);
        Assert.Null(Send(s, new Ended(stop.Turn), 24150).Action);
    }

    [Fact]
    public void TransientFaultReopensOnceWithoutReplayingTheLastSentence()
    {
        var s = Listening();
        var old = s.State.Turn;
        Assert.Equal(Cue.Fault, Send(s, new Faulted(old), 4000).Sound);
        Assert.Null(Send(s, new Ended(old), 4100).Action);
        var retry = Expect(Send(s, new Tick(), 6000), Begin);
        Assert.True(retry.Turn > old);
        Assert.Null(Send(s, new Faulted(old), 6100).Action);
        var failed = Send(s, new Completed(retry.Turn, retry.Id, false), 6200);
        Assert.Equal(Phase.Fault, failed.State.Phase);
        Assert.Null(failed.Sound);
        Assert.Null(s.Deadline);
        Assert.Null(Send(s, new Tick(), 99999).Action);
        Expect(Send(s, Ctrl, 100000), Begin);
    }

    [Fact]
    public void SwitchingOffDuringRecoveryCancelsRetry()
    {
        var s = Listening();
        Send(s, new Faulted(s.State.Turn), 4000);
        Assert.Equal(Phase.Off, Send(s, Ctrl, 4100).State.Phase);
        Assert.Null(Send(s, new Tick(), 20000).Action);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReadyThenImmediateFailureCannotLoop(bool speaking)
    {
        var s = Listening();
        Send(s, new Faulted(s.State.Turn), 4000);
        var restart = Expect(Send(s, new Tick(), 6000), Begin);
        Send(s, Ack(restart), 6040);
        Assert.Null(Send(s, new Ready(restart.Turn, speaking), 6100).Sound);
        var again = Send(s, new Faulted(restart.Turn), 6200);
        Assert.Equal(Phase.Fault, again.State.Phase);
        Assert.False(again.State.Recovering);
        Assert.Null(again.Sound);
        Assert.Null(s.Deadline);
    }

    [Fact]
    public void IdleLimitStillAppliesDuringRecovery()
    {
        var s = Listening();
        Send(s, new Faulted(s.State.Turn), 59000);
        var result = Send(s, new Tick(), 61000);
        Assert.Equal(Phase.Off, result.State.Phase);
        Assert.Null(result.Action);
    }

    [Fact]
    public void RealActivityDuringRecoveryResetsIdleTime()
    {
        var s = Listening();
        Send(s, new Faulted(s.State.Turn), 59000);
        Send(s, new User(Gesture.Activity), 59500);
        Expect(Send(s, new Tick(), 61000), Begin);
    }

    [Fact]
    public void RapidRetryGestureStillRestartsOnceAndCancelsTheScheduledRetry()
    {
        var s = Listening();
        Send(s, new Faulted(s.State.Turn), 4000);
        Assert.Equal(Phase.Off, Send(s, Ctrl, 4100).State.Phase);
        var start = Expect(Send(s, Ctrl, 4200), Begin);
        Assert.Null(Send(s, Ctrl, 4300).Action);
        Send(s, Ack(start), 4350);
        Send(s, new Ready(start.Turn), 4400);
        Assert.Null(Send(s, new Tick(), 6000).Action);
        Assert.Equal(Phase.Listening, s.State.Phase);
    }

    [Fact]
    public void SlowResultAfterCloseNeverSendsOrReopens()
    {
        var s = Listening();
        var stop = FinishSpeaking(s);
        Send(s, Ack(stop), 6150);
        Assert.True(Send(s, new Tick(), 21100).State.Recovering);
        Send(s, Ctrl, 22200);
        var result = Send(s, new Ended(stop.Turn), 23900);
        Assert.Equal(Phase.Off, result.State.Phase);
        Assert.Null(result.Action);
        Assert.Null(s.Deadline);
    }

    [Fact]
    public void LateEndAfterAbandoningTheOldObserverCannotSend()
    {
        var s = Listening();
        var stop = FinishSpeaking(s);
        Send(s, Ack(stop), 6150);
        Send(s, new Tick(), 21100);
        var expired = Send(s, new Tick(), 36100);
        Assert.Null(expired.Sound);
        Assert.Null(expired.Action);
        Assert.Null(Send(s, new Ended(stop.Turn), 36500).Action);
        var next = Expect(Send(s, new Tick(), 38100), Begin);
        Assert.NotEqual(stop.Turn, next.Turn);
    }
}
