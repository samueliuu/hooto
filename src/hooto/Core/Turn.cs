namespace Hooto.Core;

internal sealed class Turn
{
    internal enum StartKind { Manual, AutoStart, Continuation, Restart, Recovery }
    internal enum EndKind { None, Normal, Cancelled, EarlyEnded }
    internal enum DestinationKind { Continue, Close, Restart, Idle, SwitchMode, Exit }

    internal Turn(long id, Mode mode, StartKind start)
    {
        Id = id;
        Mode = mode;
        Start = start;
    }

    internal long Id { get; }
    internal Mode Mode { get; }
    internal StartKind Start { get; }
    internal bool ReadySeen { get; private set; }
    internal bool EndedSeen { get; private set; }
    internal bool EnterSent { get; set; }
    internal bool HasSpoken { get; private set; }
    internal bool Speaking { get; private set; }
    private bool Holding { get; set; }
    private bool AltPressed { get; set; }
    internal bool Manual { get; private set; }
    internal bool CanTimeOut => !Speaking && !Holding && !AltPressed && !Manual;
    internal TimeSpan? SilenceSince { get; private set; }
    internal TimeSpan? StartDeadline { get; set; }
    internal InputBusyReason? Busy { get; set; }
    internal TimeSpan? FinishDeadline { get; set; }
    internal TimeSpan? ReleaseDeadline { get; set; }
    internal bool Releasing => !EndedSeen && ReleaseDeadline.HasValue &&
        Destination is DestinationKind.Close or DestinationKind.Restart;
    internal bool SlowResult { get; set; }
    internal bool StopRequested { get; set; }
    internal bool StandbyPending { get; set; }
    internal EndKind Outcome { get; set; }
    internal DestinationKind Destination { get; set; }
    internal bool Continuing => Destination == DestinationKind.Continue;
    internal Mode? PendingMode { get; set; }

    internal bool MarkReady(bool speaking)
    {
        if (ReadySeen)
            return false;

        ReadySeen = true;
        if (speaking) MarkSpeaking();
        return true;
    }

    internal bool MarkEnded()
    {
        if (!ReadySeen || EndedSeen)
            return false;

        EndedSeen = true;
        return true;
    }

    internal void MarkSpeaking()
    {
        HasSpoken = true;
        Speaking = true;
        SilenceSince = null;
    }

    internal bool MarkSpeechEnded(TimeSpan now)
    {
        if (!Speaking)
            return false;

        Speaking = false;
        SilenceSince = now;
        return true;
    }

    internal void UpdateHold(Gesture gesture, TimeSpan now)
    {
        if (Holding && gesture == Gesture.HoldRelease && SilenceSince.HasValue)
            SilenceSince = now;
        Holding = gesture == Gesture.HoldStart;
    }

    internal bool RequestsFinish(AltGesture gesture)
    {
        bool tap = AltPressed && gesture == AltGesture.Tap;
        AltPressed = gesture == AltGesture.Press;
        if (!tap) return false;
        if (Manual) return true;
        Manual = true;
        return false;
    }

    internal void ResumeAutomatic(TimeSpan now)
    {
        if ((Manual || AltPressed) && SilenceSince.HasValue)
            SilenceSince = now;
        Manual = AltPressed = false;
    }

    internal void StopSpeech()
    {
        Speaking = false;
        Holding = false;
        Manual = AltPressed = false;
        SilenceSince = null;
    }

}
