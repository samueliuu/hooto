using System.Diagnostics;
using Hooto.Audio;
using Hooto.Core;
using Hooto.Runtime;

sealed class Check : Form, IInputDriver
{
    readonly Label info = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
        Text = "只检测说话和停顿，不保存声音，不操作输入法。\n点击开始后，请按提示说两句话。" };
    readonly Button button = new() { Dock = DockStyle.Bottom, Height = 54, Text = "开始" };
    readonly Stopwatch watch = new();
    readonly TaskCompletionSource<string> result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    Controller? controller;
    bool running;

    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.Run(new Check());
    }

    Check()
    {
        Text = "hooto  ·  本地麦克风测试";
        Font = new Font("Microsoft YaHei UI", 13);
        ClientSize = new Size(590, 205);
        Padding = new Padding(20);
        StartPosition = FormStartPosition.CenterScreen;
        Controls.AddRange([info, button]);
        button.Click += async (_, _) =>
        {
            if (running) result.TrySetResult("已停止");
            else await TestAsync();
        };
        FormClosing += (_, e) =>
        {
            if (!running) return;
            e.Cancel = true;
            result.TrySetResult("已停止");
        };
        Shown += async (_, _) => { await Task.Delay(120000); if (!running && !IsDisposed) Close(); };
    }

    public Task ExecuteAsync(Operation op, CancellationToken token)
    {
        Console.WriteLine($"{watch.ElapsedMilliseconds} ms {op.Command}");
        if (op.Command == Command.Begin) controller!.Post(new Ready(op.Turn));
        if (op.Command == Command.Finish) result.TrySetResult("检测到说话，连续安静 5 秒后正常结束。");
        return Task.CompletedTask;
    }

    public ValueTask ReleaseAsync(long turn, bool faulted) => ValueTask.CompletedTask;

    async Task TestAsync()
    {
        running = true;
        watch.Start();
        button.Text = "停止";
        info.Text = "正在准备麦克风…";
        controller = new Controller(Mode.Universal, new(), TimeSpan.FromMilliseconds(500), this,
            (state, cue) =>
            {
                Console.WriteLine($"{watch.ElapsedMilliseconds} ms {state.Phase}");
                if (state.Phase == Phase.Fault) result.TrySetResult("麦克风或检测异常。");
                if (cue == Cue.Ready) BeginInvoke(() => info.Text =
                    "现在请说「今天天气不错」，停两秒，再说「我们去散步」。\n说完安静 5 秒，测试会自动结束。");
            }, microphone: new VoiceMonitor());
        await controller.DispatchAsync(new User(Gesture.TrayToggle));
        string outcome;
        try { outcome = await result.Task.WaitAsync(TimeSpan.FromSeconds(25)); }
        catch (TimeoutException) { outcome = "本轮没有检测到完整的说话和停顿。"; }
        finally { await controller.DisposeAsync(); }
        Console.WriteLine($"Released at {watch.ElapsedMilliseconds} ms. {outcome}");
        info.Text = outcome;
        button.Enabled = false;
        await Task.Delay(1800);
        running = false;
        Close();
    }
}
