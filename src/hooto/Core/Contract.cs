namespace Hooto.Core;

public enum Phase { Off, Starting, Listening, Finishing, Fault }
public enum Mode { Universal, Hex }
public enum Command { PrepareAudio, Begin, Finish, Cancel, Enter }
public enum Cue { Ready, Closed, Fault }
public enum Gesture { Hotkey, TrayToggle, Exit, Activity, AutoStart, HoldStart, HoldRelease, HoldAbort }

public sealed record Preferences(bool Yolo = true, bool Sounds = true, int SilenceSeconds = 5, int IdleMinutes = 10,
    bool AltTakeover = false)
{
    public Preferences Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(SilenceSeconds, 3);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(SilenceSeconds, 10);
        ArgumentOutOfRangeException.ThrowIfLessThan(IdleMinutes, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(IdleMinutes, 60);
        return this;
    }
}

public abstract record Signal
{
    internal string? FailureCode { get; init; }
}
public sealed record User(Gesture Gesture) : Signal;
internal enum AltGesture { Press, Tap, Chord }
internal sealed record RightAlt(long Turn, AltGesture Gesture) : Signal;
public sealed record SelectMode(Mode Mode) : Signal;
public sealed record Configure(Preferences Value) : Signal;
public sealed record Tick : Signal;
internal enum InputBusyReason { WindowVisible, HexRecording, HexProcessing }
internal sealed record InputAvailability(long Turn, InputBusyReason? Busy) : Signal;
public sealed record Ready(long Turn, bool Speaking = false) : Signal;
public sealed record Voice(long Turn, bool Speaking) : Signal;
public sealed record Ended(long Turn, bool Early = false) : Signal;
public sealed record Faulted(long Turn) : Signal;
public sealed record Completed(long Turn, long Id, bool Success = true) : Signal;

public sealed record Operation(long Turn, long Id, Mode Mode, Command Command);
public sealed record Snapshot(Phase Phase, Mode Mode, long Turn, bool Exiting, Preferences Preferences)
{
    public bool StandbyPending { get; init; }
    public bool Recovering { get; init; }
    public bool Manual { get; init; }
    internal bool Closing { get; init; }
    internal InputBusyReason? Busy { get; init; }
}
public sealed record Decision(Snapshot State, Operation? Action = null, Cue? Sound = null);
