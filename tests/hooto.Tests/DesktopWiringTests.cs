using System.ComponentModel;
using Hooto.Core;
using Hooto.Input;
using Hooto.Runtime;

namespace Hooto.Tests;

public sealed class DesktopWiringTests
{
    private static Controller Create(Mode mode, SynchronizationContext? ui)
    {
        var previous = SynchronizationContext.Current;
        try
        {
            SynchronizationContext.SetSynchronizationContext(ui);
            return DesktopController.Create(mode, new(), TimeSpan.FromMilliseconds(500), (_, _) => { });
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    [Fact]
    public void DesktopRequiresTheUiContext()
    {
        var error = Assert.Throws<InvalidOperationException>(() => Create(Mode.Universal, null));
        Assert.Equal("Create on the running Windows Forms message loop.", error.Message);
    }

    [Theory]
    [InlineData(Mode.Universal)]
    [InlineData(Mode.Hex)]
    public async Task DesktopStartsIdleAndCanExitWithoutDictating(Mode mode)
    {
        await using var controller = Create(mode, new SynchronizationContext());
        var idle = await controller.DispatchAsync(new Tick());
        Assert.Equal(mode, idle.Mode);
        Assert.Equal(Phase.Off, idle.Phase);
        Assert.NotNull(controller.Diagnostics);
        Assert.True((await controller.DispatchAsync(new User(Gesture.Exit))).Exiting);
    }

    [Fact]
    public void DiagnosticsKeepInputCodesWithoutLoggingExceptionMessages()
    {
        Assert.Equal("RecordingWindowMissing", FaultLog.Code(new InputFailure(InputProblem.RecordingWindowMissing)));
        Assert.Equal("RecordingWindowOwnerMismatch", FaultLog.Code(new InputFailure(InputProblem.RecordingWindowOwnerMismatch)));
        Assert.Equal("RecordingWindowLost", FaultLog.Code(new InputFailure(InputProblem.RecordingWindowLost)));
        Assert.Equal("ModifierHeld", FaultLog.Code(new InputFailure(InputProblem.ModifierHeld)));
        Assert.Equal("Win32:5", FaultLog.Code(new Win32Exception(5, "private")));
        Assert.Equal("InvalidOperationException:0x80131509", FaultLog.Code(new InvalidOperationException("private")));
    }
}
