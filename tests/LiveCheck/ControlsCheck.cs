using System.Diagnostics;
using Hooto.Core;
using Hooto.Tray;
using Hooto.Windows;

sealed class ControlsCheck : Form
{
    private readonly Label prompt = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
    private readonly PictureBox picture = new() { Dock = DockStyle.Left, Width = 110, SizeMode = PictureBoxSizeMode.CenterImage };
    private readonly Face face = new();
    private readonly Stopwatch watch = Stopwatch.StartNew();
    private readonly Session session = new(Mode.Universal, new(), TimeSpan.FromMilliseconds(SystemInformation.DoubleClickTime));
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 50 };
    private readonly RawInputWindow input;
    private FaceState state;
    private bool activity, finished;
    private int starts;

    internal ControlsCheck()
    {
        Text = "hooto  ·  键鼠测试（不录音、不发键）";
        Font = new Font("Microsoft YaHei UI", 13);
        ClientSize = new Size(635, 148);
        StartPosition = FormStartPosition.CenterScreen;
        Controls.AddRange([prompt, picture]);
        prompt.Text = "请先移动鼠标，然后按一下右 Ctrl。";
        input = new RawInputWindow(HandleGesture);
        timer.Tick += (_, _) =>
        {
            if (finished) return;
            input.FlushActivity(true);
            Step(new Tick());
            var old = picture.Image;
            picture.Image = face.Frame(state, watch.Elapsed.TotalSeconds).ToBitmap();
            old?.Dispose();
            if (watch.Elapsed.TotalSeconds > 90) Close();
        };
        timer.Start();
    }

    private void HandleGesture(Gesture gesture)
    {
        if (finished) return;
        if (gesture == Gesture.Activity && !activity)
        {
            activity = true;
            Console.WriteLine("Physical activity received");
            if (starts == 0) prompt.Text = "已检测到活动。请按一下右 Ctrl 开启。";
        }
        if (gesture == Gesture.Hotkey) Console.WriteLine("Right Ctrl tap");
        Step(new User(gesture));
    }

    private void Step(Signal signal)
    {
        var before = session.State.Phase;
        var decision = session.Step(signal, watch.Elapsed);
        state = TrayApp.Appearance(decision.State, state);
        if (decision.Action is { } op)
        {
            Console.WriteLine($"simulated {op.Command} turn={op.Turn}");
            Step(new Completed(op.Turn, op.Id));
            Step(op.Command == Command.Begin ? new Ready(op.Turn) : new Ended(op.Turn));
        }
        if (before != Phase.Listening && decision.State.Phase == Phase.Listening)
        {
            starts++;
            prompt.Text = starts == 1 ? "已开启。快速按两下右 Ctrl，测试取消重说。"
                : "已重新开录。现在按一下右 Ctrl 关闭。";
        }
        if (before != Phase.Off && decision.State.Phase == Phase.Off)
        {
            finished = true;
            Console.WriteLine($"closed starts={starts} activity={activity}");
            picture.Image?.Dispose();
            picture.Image = face.Frame(FaceState.Off, 0.8).ToBitmap();
            prompt.Text = "已关闭。测试结束。";
            timer.Stop();
            _ = Finish();
        }
    }

    private async Task Finish()
    {
        await Task.Delay(1300);
        if (!IsDisposed) Close();
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        timer.Dispose();
        input.Dispose();
        picture.Image?.Dispose();
        face.Dispose();
        base.OnFormClosed(e);
    }
}
