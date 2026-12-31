using System.ComponentModel;
using Hooto.Core;

namespace Hooto.Runtime;

internal interface IFaultCode
{
    string Code { get; }
}

internal sealed class FaultLog(string path)
{
    private readonly Queue<string> recent = new();
    private TimeSpan? busySince;
    private (Operation Action, TimeSpan Sent)? stop;

    internal static string Code(Exception error) => error switch
    {
        IFaultCode failure => failure.Code,
        Win32Exception win => $"Win32:{win.NativeErrorCode}",
        _ => $"{error.GetType().Name}:0x{error.HResult:X8}"
    };

    internal void Observe(TimeSpan time, Snapshot before, Signal signal, Decision decision)
    {
        var state = decision.State;
        if (decision.Action is { Command: Command.Finish or Command.Cancel } stopping)
            stop = (stopping, time);
        if (signal is Ended ended && ended.Turn == stop?.Action.Turn)
            stop = null;
        if (signal is Faulted { FailureCode: { } code } fault && before == state)
        {
            Report($"t{fault.Turn} {code}");
            return;
        }
        if (signal is User { Gesture: Gesture.Activity }) return;
        if (before == state && decision.Action is null && signal is not (Completed or User or RightAlt))
            return;

        bool faulted = state.Phase == Phase.Fault && before.Phase != Phase.Fault;
        bool slow = state.Phase == Phase.Finishing && state.Recovering && !before.Recovering;
        if (state.Busy.HasValue) busySince ??= time;
        long waitedMs = (long)(time - (busySince ?? time)).TotalMilliseconds;
        string cause = signal switch
        {
            InputAvailability { Busy: { } busy } => $"InputBusy={busy}",
            InputAvailability => $"InputIdle waitedMs={waitedMs}",
            User user => user.Gesture.ToString(),
            RightAlt alt => $"Takeover.{alt.Gesture}",
            Completed completion => $"Ack#{completion.Id}={completion.Success}",
            Tick when faulted && before.Busy.HasValue => $"InputBusyTimeout={before.Busy} waitedMs={waitedMs}",
            Tick when faulted && before.Phase == Phase.Starting => "StartupTimeout",
            Tick when faulted || slow => "FinishTimeout",
            _ => signal.GetType().Name
        };
        string action = decision.Action is { } op ? $" {op.Command}#{op.Id}" : "";
        string line = $"{(long)time.TotalMilliseconds}ms t{state.Turn} {before.Phase}>{state.Phase} {cause}{action}";
        lock (recent)
        {
            if (recent.Count == 12) recent.Dequeue();
            recent.Enqueue(line);
            if (busySince.HasValue && state.Phase == Phase.Listening)
                Report($"{state.Mode} StartedAfterBusy");
            if (signal is Tick && before.Phase == Phase.Finishing && state.Phase is Phase.Off or Phase.Starting &&
                stop is { } pending && pending.Action.Turn == before.Turn)
                Report($"{before.Mode} t{before.Turn} {pending.Action.Command} EndUnconfirmed waitedMs={(long)(time - pending.Sent).TotalMilliseconds}");
            if (faulted || slow)
                Report($"{state.Mode} {signal.FailureCode ?? cause} recovering={state.Recovering}");
            if (state.Phase != Phase.Finishing) stop = null;
            if (state.Phase != Phase.Starting || state.Turn != before.Turn) busySince = null;
        }
    }

    internal void Report(string reason)
    {
        lock (recent)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var file = new FileInfo(path);
                if (file.Exists && file.Length >= 64 * 1024)
                    File.Move(path, path + ".1", overwrite: true);
                using var writer = File.AppendText(path);
                writer.WriteLine($"{DateTimeOffset.Now:O} v{typeof(FaultLog).Assembly.GetName().Version!.ToString(3)} {reason}");
                foreach (var line in recent) writer.WriteLine(line);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            { }
        }
    }
}
