namespace Hooto.Core;

public sealed class Session(Mode mode, Preferences preferences, TimeSpan doubleClick, bool prepareAudio = false)
{
    private static readonly TimeSpan StartingLimit = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan FinishingLimit = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan RecoveryDelay = TimeSpan.FromSeconds(2);

    private readonly TimeSpan _doubleClick = ValidateDoubleClick(doubleClick);
    private Phase _phase = Phase.Off;
    private Mode _mode = mode;
    private Preferences _preferences = preferences.Validate();
    private Turn? _turn;
    private Operation? _pending;
    private long _lastTurnId;
    private long _nextOperationId;
    private bool _exiting;
    private TimeSpan _lastActivity;
    private TimeSpan? _doubleClickUntil;
    private TimeSpan _hotkeyGroupUntil;
    private bool _pairHandled;
    private TimeSpan? _retryAt;

    public Snapshot State => new(_phase, _mode, _turn?.Id ?? _lastTurnId, _exiting, _preferences)
    {
        Busy = _phase == Phase.Starting ? _turn?.Busy : null,
        StandbyPending = _phase == Phase.Finishing && _turn is { StandbyPending: true },
        Recovering = _phase switch
        {
            Phase.Fault => _retryAt.HasValue,
            Phase.Finishing => _turn is { Continuing: true, SlowResult: true },
            Phase.Starting => _turn is { Continuing: true, Start: Turn.StartKind.Recovery },
            _ => false
        },
        Manual = _phase == Phase.Listening && _turn is { Manual: true },
        Closing = _phase is Phase.Starting or Phase.Listening or Phase.Finishing
            && _turn is { Destination: Turn.DestinationKind.Close or Turn.DestinationKind.Idle
                or Turn.DestinationKind.SwitchMode or Turn.DestinationKind.Exit }
    };
    public TimeSpan? Deadline => ComputeDeadline();
    internal bool SuppressPendingEnter => _pending?.Command == Command.Enter && _turn is { Continuing: false };

    public Decision Step(Signal signal, TimeSpan now)
    {
        if (_exiting)
            return Quiet();

        if (signal is Tick && _doubleClickUntil is { } until && now >= until)
            _doubleClickUntil = null;

        return signal switch
        {
            User user => HandleUser(user.Gesture, now),
            RightAlt alt => HandleRightAlt(alt, now),
            SelectMode selectMode => HandleSelectMode(selectMode.Mode, now),
            Configure configure => HandleConfigure(configure.Value, now),
            Tick _ => HandleTick(now),
            InputAvailability input => HandleAvailability(input, now),
            Ready ready => HandleReady(ready.Turn, ready.Speaking, now),
            Voice voice => HandleVoice(voice.Turn, voice.Speaking, now),
            Ended ended => HandleEnded(ended.Turn, ended.Early, now),
            Faulted faulted => HandleFaulted(faulted.Turn, now),
            Completed completed => HandleCompleted(completed.Turn, completed.Id, completed.Success, now),
            _ => Quiet()
        };
    }

    private Decision HandleUser(Gesture gesture, TimeSpan now) => gesture switch
    {
        Gesture.Hotkey or Gesture.HoldStart or Gesture.HoldRelease or Gesture.HoldAbort => HandleHotkey(gesture, now),
        Gesture.TrayToggle => HandleToggle(gesture, now),
        Gesture.AutoStart when _phase == Phase.Off => StartTurn(now, Turn.StartKind.AutoStart),
        Gesture.Exit => HandleExit(now),
        Gesture.Activity => HandleActivity(now),
        _ => Quiet()
    };

    private Decision HandleActivity(TimeSpan now)
    {
        if (_phase == Phase.Off || (_phase == Phase.Fault && !_retryAt.HasValue))
            return Quiet();

        _lastActivity = now;
        return Quiet();
    }

    private Decision HandleHotkey(Gesture gesture, TimeSpan now)
    {
        if (_phase is Phase.Starting or Phase.Listening && _turn is { Continuing: true } turn)
            turn.UpdateHold(gesture, now);
        return gesture == Gesture.Hotkey ? HandleToggle(gesture, now) : HandleActivity(now);
    }

    private Decision HandleRightAlt(RightAlt alt, TimeSpan now)
    {
        if (!_preferences.AltTakeover || _phase != Phase.Listening ||
            _turn is not { Continuing: true } turn || turn.Id != alt.Turn)
            return Quiet();

        _lastActivity = now;
        return turn.RequestsFinish(alt.Gesture) ? FinishNormally(turn, now) : Quiet();
    }

    private Decision HandleToggle(Gesture gesture, TimeSpan now)
    {
        bool repeat = gesture == Gesture.Hotkey && _phase != Phase.Fault && now < _hotkeyGroupUntil;
        _hotkeyGroupUntil = gesture == Gesture.Hotkey ? now + _doubleClick : default;
        if (repeat && _pairHandled)
            return Quiet();
        _pairHandled = repeat;

        if (_retryAt.HasValue)
        {
            _retryAt = null;
            _turn = null;
            _phase = Phase.Off;
            return Quiet();
        }

        if (_phase is Phase.Off or Phase.Fault)
            return StartTurn(now, Turn.StartKind.Manual);

        var turn = _turn;
        if (turn is null || turn.Destination is Turn.DestinationKind.Exit
            or Turn.DestinationKind.SwitchMode or Turn.DestinationKind.Idle)
            return Quiet();

        _lastActivity = now;
        if (turn.Destination == Turn.DestinationKind.Close)
        {
            // The old recording may still be closing. Reopen only when it has ended.
            RequestTerminal(Turn.DestinationKind.Restart, null);
        }
        else
        {
            RequestTerminal(Turn.DestinationKind.Close, null);
            if (gesture == Gesture.Hotkey && !repeat)
                _doubleClickUntil = _hotkeyGroupUntil;
        }
        return Progress(now);
    }

    private Decision HandleExit(TimeSpan now)
    {
        if (_phase == Phase.Off)
        {
            _exiting = true;
            _doubleClickUntil = null;
            return Quiet();
        }

        if (_phase == Phase.Fault)
        {
            _retryAt = null;
            _phase = Phase.Off;
            _turn = null;
            _pending = null;
            _doubleClickUntil = null;
            _exiting = true;
            return Quiet();
        }

        RequestTerminal(Turn.DestinationKind.Exit, null);
        return Progress(now);
    }

    private Decision HandleSelectMode(Mode newMode, TimeSpan now)
    {
        if (newMode == _mode)
            return Quiet();

        if (_phase == Phase.Off)
        {
            _mode = newMode;
            return Quiet();
        }

        if (_phase == Phase.Fault)
        {
            _retryAt = null;
            _mode = newMode;
            _phase = Phase.Off;
            _turn = null;
            _pending = null;
            _doubleClickUntil = null;
            return Quiet();
        }

        _lastActivity = now;
        RequestTerminal(Turn.DestinationKind.SwitchMode, newMode);
        return Progress(now);
    }

    private Decision HandleConfigure(Preferences value, TimeSpan now)
    {
        if (_preferences.AltTakeover && !value.AltTakeover && _phase == Phase.Listening)
        {
            _turn!.ResumeAutomatic(now);
            _lastActivity = now;
        }
        _preferences = value.Validate();
        return Quiet();
    }

    private Decision HandleAvailability(InputAvailability input, TimeSpan now)
    {
        if (_pending is not { Command: Command.Begin } begin || begin.Turn != input.Turn)
            return Quiet();

        var turn = _turn!;
        if (turn.Busy.HasValue && input.Busy is null)
            turn.StartDeadline = now + StartingLimit;
        turn.Busy = input.Busy;
        return Progress(now);
    }

    private Decision HandleReady(long turnId, bool speaking, TimeSpan now)
    {
        if (!IsActiveTurn(turnId) || _pending?.Command == Command.PrepareAudio)
            return Quiet();

        var turn = _turn!;
        if (!turn.MarkReady(speaking))
            return Quiet();

        if (speaking)
            _lastActivity = now;

        if (_phase == Phase.Starting && turn.ReadySeen && _pending is null)
            return ProgressAfterOwnership(now);

        return Quiet();
    }

    private Decision HandleVoice(long turnId, bool speaking, TimeSpan now)
    {
        if (!IsActiveTurn(turnId))
            return Quiet();

        var turn = _turn!;
        if (_phase == Phase.Finishing || !turn.ReadySeen)
            return Quiet();

        if (speaking)
        {
            turn.MarkSpeaking();
            _lastActivity = now;
        }
        else if (turn.MarkSpeechEnded(now))
        {
            _lastActivity = now;
        }

        return Quiet();
    }

    private Decision HandleEnded(long turnId, bool early, TimeSpan now)
    {
        if (!IsActiveTurn(turnId))
            return Quiet();

        var turn = _turn!;
        if (!turn.MarkEnded())
            return Quiet();
        if (early) turn.Outcome = Turn.EndKind.EarlyEnded;

        if (_phase == Phase.Starting)
        {
            if (turn.ReadySeen && _pending is null)
                return ProgressAfterOwnership(now);

            return Quiet();
        }

        if (_phase == Phase.Listening)
        {
            if (turn.Speaking)
                _lastActivity = now;

            turn.StopSpeech();
            turn.Outcome = Turn.EndKind.EarlyEnded;
            _phase = Phase.Finishing;
            return ProgressFinishing(now);
        }

        if (_phase == Phase.Finishing)
            return ProgressFinishing(now);

        return Quiet();
    }

    private Decision HandleFaulted(long turnId, TimeSpan now)
    {
        if (!IsActiveTurn(turnId))
            return Quiet();

        return EnterFault(now);
    }

    private Decision HandleCompleted(long turnId, long id, bool success, TimeSpan now)
    {
        if (!IsActiveTurn(turnId))
            return Quiet();

        if (_pending is not { } pending || pending.Turn != turnId || pending.Id != id)
            return Quiet();

        _pending = null;
        if (pending.Command == Command.PrepareAudio && success)
            return Emit(Command.Begin, now);
        if (!success && pending.Command == Command.Begin &&
            _turn is { ReadySeen: false, Destination: Turn.DestinationKind.Close })
            return FinishTurn(now);
        return success ? Progress(now) : EnterFault(now);
    }

    private Decision HandleTick(TimeSpan now)
    {
        if (_retryAt is { } retry && now >= retry)
        {
            _retryAt = null;
            if (_turn is { } failed && IdleDeadline(failed) is { } limit && now >= limit)
            {
                _turn = null;
                _phase = Phase.Off;
                return Quiet();
            }
            return StartTurn(now, Turn.StartKind.Recovery);
        }

        if (_phase is Phase.Off or Phase.Fault || _turn is not { } turn)
            return Quiet();

        if (_phase == Phase.Starting && turn.StartDeadline is { } start && now >= start)
        {
            if (!turn.ReadySeen && (turn.Destination == Turn.DestinationKind.Close ||
                (turn.Destination == Turn.DestinationKind.Restart && _pending is null)))
                return FinishTurn(now);
            return EnterFault(now);
        }

        if (_phase == Phase.Finishing && FinishDue(turn) is { } finish && now >= finish)
        {
            if (turn.Releasing) return FinishTurn(now);
            if (_pending is null && turn.Mode == Mode.Universal && !turn.EndedSeen &&
                turn.Destination == Turn.DestinationKind.Close)
                return ProgressFinishing(now);

            // Acknowledged stop, but the same recording window is still visible.
            if (_pending is null && turn.Continuing && turn.Outcome == Turn.EndKind.Normal
                && !turn.EndedSeen && !turn.SlowResult)
            {
                turn.SlowResult = true;
                turn.FinishDeadline = finish + FinishingLimit;
                return WithCue(Cue.Fault);
            }
            return EnterFault(now);
        }

        if (IdleDeadline(turn) is { } idle && now >= idle)
        {
            RequestTerminal(Turn.DestinationKind.Idle, null);
            return Progress(now);
        }

        if (SilenceDeadline(turn) is { } silence && now >= silence)
            return FinishNormally(turn, now);

        return Progress(now);
    }

    private Decision FinishNormally(Turn turn, TimeSpan now)
    {
        turn.Outcome = Turn.EndKind.Normal;
        turn.StopSpeech();
        _phase = Phase.Finishing;
        return Emit(Command.Finish, now);
    }

    private Decision Progress(TimeSpan now)
    {
        if (_turn is not { } turn)
            return Quiet();

        if (_phase == Phase.Starting)
        {
            if (!turn.Continuing && (_pending?.Command == Command.PrepareAudio || turn.Busy.HasValue))
                return FinishTurn(now);

            if (turn.ReadySeen && _pending is null)
                return ProgressAfterOwnership(now);

            return Quiet();
        }

        if (_phase == Phase.Listening)
        {
            if (turn.StopRequested && _pending is null)
            {
                turn.Outcome = Turn.EndKind.Cancelled;
                turn.StopSpeech();
                _phase = Phase.Finishing;
                return Emit(Command.Cancel, now);
            }

            return Quiet();
        }

        if (_phase == Phase.Finishing)
            return ProgressFinishing(now);

        return Quiet();
    }

    private Decision ProgressAfterOwnership(TimeSpan now)
    {
        var turn = _turn!;

        turn.StartDeadline = null;
        if (turn.EndedSeen)
        {
            turn.Outcome = Turn.EndKind.EarlyEnded;
            _phase = Phase.Finishing;
            return ProgressFinishing(now);
        }

        if (turn.StopRequested)
        {
            turn.Outcome = Turn.EndKind.Cancelled;
            turn.StopSpeech();
            _phase = Phase.Finishing;
            return Emit(Command.Cancel, now);
        }
        _phase = Phase.Listening;
        return turn.Start is Turn.StartKind.Manual or Turn.StartKind.Restart ? WithCue(Cue.Ready) : Quiet();
    }

    private Decision ProgressFinishing(TimeSpan now)
    {
        var turn = _turn!;
        if (_pending is not null)
            return Quiet();

        bool waitingForTap = turn.Destination == Turn.DestinationKind.Close
            && _doubleClickUntil is { } until && now < until;
        if (!turn.EndedSeen)
        {
            // Acknowledged stop: abandon only our observation. Any restart still checks for idle.
            if (turn.Mode == Mode.Universal && !waitingForTap &&
                turn.Destination is Turn.DestinationKind.Close or Turn.DestinationKind.Restart)
                turn.ReleaseDeadline ??= now + StartingLimit;

            if (turn.Destination == Turn.DestinationKind.Close && !waitingForTap && !turn.StandbyPending)
            {
                turn.StandbyPending = true;
                return WithCue(Cue.Closed);
            }

            if (turn.Mode == Mode.Universal && waitingForTap && turn.FinishDeadline is { } deadline && deadline <= now)
                turn.FinishDeadline = _doubleClickUntil;
            return Quiet();
        }

        var shouldEnter = turn.Outcome == Turn.EndKind.Normal
            && turn.Mode == Mode.Universal
            && _preferences.Yolo
            && turn.HasSpoken
            && turn.Continuing
            && !turn.EnterSent;

        if (shouldEnter)
            return Emit(Command.Enter, now);

        turn.FinishDeadline = null;

        if (waitingForTap)
            return Quiet();

        return FinishTurn(now);
    }

    private Decision StartTurn(TimeSpan now, Turn.StartKind start)
    {
        bool opening = start is Turn.StartKind.Manual or Turn.StartKind.AutoStart;
        if (opening)
            _lastActivity = now;

        _turn = new Turn(++_lastTurnId, _mode, start);
        _phase = Phase.Starting;
        _pending = null;
        _doubleClickUntil = null;
        bool needsAudio = prepareAudio && (opening || start == Turn.StartKind.Recovery);
        return Emit(needsAudio ? Command.PrepareAudio : Command.Begin, now);
    }

    private Decision FinishTurn(TimeSpan now)
    {
        var turn = _turn!;
        var destination = turn.Destination;
        var pendingMode = turn.PendingMode;
        _turn = null;
        _pending = null;
        _doubleClickUntil = null;

        switch (destination)
        {
            case Turn.DestinationKind.Continue:
                return StartTurn(now, Turn.StartKind.Continuation);
            case Turn.DestinationKind.Restart:
                return StartTurn(now, turn.StandbyPending ? Turn.StartKind.Manual : Turn.StartKind.Restart);
            case Turn.DestinationKind.Close:
                _phase = Phase.Off;
                return turn.ReadySeen && !turn.StandbyPending ? WithCue(Cue.Closed) : Quiet();
            case Turn.DestinationKind.SwitchMode:
                _mode = pendingMode ?? _mode;
                _phase = Phase.Off;
                return Quiet();
            case Turn.DestinationKind.Idle:
                _phase = Phase.Off;
                return Quiet();
            case Turn.DestinationKind.Exit:
                _phase = Phase.Off;
                _exiting = true;
                return Quiet();
            default:
                _phase = Phase.Off;
                return Quiet();
        }
    }

    private Decision Emit(Command command, TimeSpan now)
    {
        var turn = _turn!;
        var operation = new Operation(turn.Id, ++_nextOperationId, turn.Mode, command);
        _pending = operation;

        if (command is Command.Begin or Command.PrepareAudio)
            turn.StartDeadline = now + StartingLimit;
        else
        {
            turn.FinishDeadline = now + FinishingLimit;
            if (command == Command.Enter) turn.EnterSent = true;
        }

        return new Decision(State, operation);
    }

    private Decision EnterFault(TimeSpan now)
    {
        var retrying = _turn?.Start == Turn.StartKind.Recovery;
        var warned = retrying || _turn?.SlowResult == true;
        if (_turn is { Continuing: true } failed && !retrying &&
            (failed.ReadySeen || failed.Start is Turn.StartKind.Continuation or Turn.StartKind.Restart))
            _retryAt = now + RecoveryDelay;

        _exiting = _turn?.Destination == Turn.DestinationKind.Exit;
        _phase = Phase.Fault;
        _pending = null;
        _doubleClickUntil = null;

        if (_turn is { } turn)
        {
            turn.StartDeadline = null;
            turn.FinishDeadline = null;
            turn.StopSpeech();
        }

        return warned ? Quiet() : WithCue(Cue.Fault);
    }

    private void RequestTerminal(Turn.DestinationKind destination, Mode? pendingMode)
    {
        var turn = _turn;
        if (turn is null)
            return;

        if (turn.Destination == Turn.DestinationKind.Exit && destination != Turn.DestinationKind.Exit)
            return;

        turn.Destination = destination;
        if (destination == Turn.DestinationKind.SwitchMode)
            turn.PendingMode = pendingMode;

        turn.StopRequested = true;
        turn.StopSpeech();
        _doubleClickUntil = null;
    }

    private bool IsActiveTurn(long turnId) =>
        _phase is Phase.Starting or Phase.Listening or Phase.Finishing
        && _turn is { } turn
        && turn.Id == turnId;

    private TimeSpan? IdleDeadline(Turn turn) =>
        turn.Continuing && turn.CanTimeOut
            ? _lastActivity + TimeSpan.FromMinutes(_preferences.IdleMinutes) : null;

    private TimeSpan? SilenceDeadline(Turn turn) =>
        _phase == Phase.Listening && turn.CanTimeOut
            ? turn.SilenceSince + TimeSpan.FromSeconds(_preferences.SilenceSeconds) : null;

    private TimeSpan? FinishDue(Turn turn)
    {
        if (!turn.Releasing) return turn.FinishDeadline;
        // Let the current tap group decide close vs restart without extending the old observation again.
        return _doubleClickUntil > turn.ReleaseDeadline ? _doubleClickUntil : turn.ReleaseDeadline;
    }

    private TimeSpan? ComputeDeadline()
    {
        if (_phase == Phase.Fault) return _retryAt;
        if (_exiting || _phase == Phase.Off || _turn is not { } turn)
            return null;

        TimeSpan? deadline = null;

        void Consider(TimeSpan? candidate)
        {
            if (candidate is { } value && (deadline is not { } current || value < current))
                deadline = value;
        }

        if (_phase == Phase.Starting)
            Consider(turn.StartDeadline);

        if (_phase == Phase.Finishing)
            Consider(FinishDue(turn));

        Consider(SilenceDeadline(turn));
        Consider(IdleDeadline(turn));

        Consider(_doubleClickUntil);
        return deadline;
    }

    private Decision Quiet() => new(State);

    private Decision WithCue(Cue cue) =>
        new(State, null, _preferences.Sounds ? cue : null);

    private static TimeSpan ValidateDoubleClick(TimeSpan value)
    {
        if (value < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(value));

        return value;
    }
}
