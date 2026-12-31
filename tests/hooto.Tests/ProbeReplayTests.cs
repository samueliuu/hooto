using Hooto.Core;

namespace Hooto.Tests;

public sealed class ProbeReplayTests
{
    // Times relative to the stop request, from tests/README.md#timing.
    [Theory]
    [InlineData(Mode.Universal, true, 807, 2484)]
    [InlineData(Mode.Hex, true, 288, 389)]
    [InlineData(Mode.Hex, false, 105, 118)]
    public void WaitForInputMethodEvenWhenCharactersAlreadyAppeared(
        Mode mode, bool yolo, int textAt, int idleAt)
    {
        var s = new Session(mode, new Preferences(Yolo: yolo), TimeSpan.FromMilliseconds(500));
        var commands = new List<Command>();
        Operation? At(int ms, Signal signal)
        {
            var result = s.Step(signal, TimeSpan.FromMilliseconds(ms));
            if (result.Action is { } operation) commands.Add(operation.Command);
            return result.Action;
        }

        var begin = At(0, new User(Gesture.TrayToggle))!;
        At(40, new Completed(begin.Turn, begin.Id));
        At(120, new Ready(begin.Turn));
        At(200, new Voice(begin.Turn, true));
        At(2000, new Voice(begin.Turn, false));
        var stop = At(7000, new Tick())!;
        At(7050, new Completed(stop.Turn, stop.Id));
        At(7000 + textAt, new Tick());
        Assert.Equal([Command.Begin, Command.Finish], commands);
        var action = At(7000 + idleAt, new Ended(stop.Turn))!;
        At(7000 + idleAt + 1, new Ended(stop.Turn));
        if (mode == Mode.Universal)
        {
            At(7000 + idleAt + 40, new Completed(action.Turn, action.Id));
            Assert.Equal([Command.Begin, Command.Finish, Command.Enter, Command.Begin], commands);
        }
        else
        {
            Assert.Equal([Command.Begin, Command.Finish, Command.Begin], commands);
        }
    }
}
