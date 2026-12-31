using System.Diagnostics;
using System.Runtime.InteropServices;
using Hooto;
using Hooto.Core;
using Hooto.Input;
using Hooto.Runtime;
using Hooto.Windows;

sealed class LiveCheck : Form, IKeyboard
{
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    private readonly Label prompt = new() { Dock = DockStyle.Top, Height = 88,
        Text = "请先结束正在进行的听写。测试时请留在此窗口。\n点击开始后，等到提示再说一句，随后保持安静。" };
    private readonly TextBox target = new() { Dock = DockStyle.Fill, Multiline = true, AcceptsReturn = true };
    private readonly Button start = new() { Dock = DockStyle.Bottom, Height = 54, Text = "开始" };
    private readonly Stopwatch watch = new();
    private readonly WindowsKeys keyboard = new();
    private readonly TaskCompletionSource<bool> done = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Controller? controller;
    private nint host;
    private int readyCount, enters, filledLines;
    private long lastListeningTurn;
    private int Sentences => mode == Mode.Universal ? 2 : 1;
    private volatile bool lost;
    private readonly Mode mode;

    [STAThread]
    static int Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        if (args is ["window-check"]) return WindowCheck.Run();
        if (args is ["window-fixture"]) return WindowCheck.Fixture();
        if (args is ["tray"])
        {
            using var ui = new WindowsFormsSynchronizationContext();
            SynchronizationContext.SetSynchronizationContext(ui);
            if (Hooto.Settings.SettingsStore.ForUser().Load().AutoListen) return 3;
            using var tray = new Hooto.Tray.TrayApp(ui);
            using var timer = new System.Windows.Forms.Timer { Interval = 800 };
            var fields = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var menu = (Hooto.Tray.TrayMenu)typeof(Hooto.Tray.TrayApp).GetField("menu", fields)!.GetValue(tray)!;
            var icon = (NotifyIcon)typeof(Hooto.Tray.TrayApp).GetField("icon", fields)!.GetValue(tray)!;
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                Console.WriteLine($"tray={icon.Visible} text={icon.Text} icon={icon.Icon?.Width} menu={icon.ContextMenuStrip == menu}");
                menu.Items.OfType<ToolStripMenuItem>().Single(item => item.Text is "Quit hooto" or "退出 hooto").PerformClick();
            };
            timer.Start();
            Application.Run(tray);
            Console.WriteLine("Tray loop exited");
            return 0;
        }
        if (args is ["controls"])
        {
            Application.Run(new ControlsCheck());
            return 0;
        }
        if (args is ["inspect"])
        {
            using var ui = new WindowsFormsSynchronizationContext();
            int code = 1;
            ui.Post(async _ =>
            {
                try
                {
                    await using (var recording = await new RecordingWindows(ui).OpenAsync(() => { }))
                    {
                        recording.Arm();
                        Console.WriteLine("Window baseline captured");
                    }
                    Console.WriteLine("Observation detached");
                    code = 0;
                }
                catch (Exception e) { Console.WriteLine(e.Message); }
                finally { Application.ExitThread(); }
            }, null);
            Application.Run();
            return code;
        }
        if (args is not (["universal"] or ["hex"])) return 2;
        Application.Run(new LiveCheck(args[0] == "hex" ? Mode.Hex : Mode.Universal));
        return 0;
    }

    private LiveCheck(Mode selected)
    {
        mode = selected;
        Text = "hooto  ·  连续听写测试  ·  " + (selected == Mode.Hex ? "Hex" : "Universal");
        Font = new Font("Microsoft YaHei UI", 13);
        ClientSize = new Size(630, 284);
        Padding = new Padding(20);
        StartPosition = FormStartPosition.CenterScreen;
        Controls.AddRange([target, prompt, start]);
        target.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            var lines = target.Lines;
            if (lines.Length == enters + 1 && !string.IsNullOrWhiteSpace(lines[^1])) filledLines++;
            Log($"received Enter {++enters} filled={filledLines}");
        };
        target.TextChanged += (_, _) => Log($"length {target.TextLength}");
        start.Click += async (_, _) => await RunAsync();
        FormClosing += (_, e) =>
        {
            if (controller is null) return;
            e.Cancel = true;
            controller.Post(new User(Gesture.Exit));
        };
        Deactivate += (_, _) =>
        {
            if (controller is null) return;
            lost = true;
            controller.Post(new User(Gesture.Exit));
        };
        Shown += async (_, _) =>
        {
            await Task.Delay(120000);
            if (controller is null && !IsDisposed) Close();
        };
    }

    private void Log(string message) => Console.WriteLine($"{watch.ElapsedMilliseconds,6} ms {message}");

    public Task WaitForReleaseAsync(CancellationToken token) => keyboard.WaitForReleaseAsync(token);
    public Task TapAsync(Key key, CancellationToken token)
    {
        if (lost || GetForegroundWindow() != host) throw new InvalidOperationException("Focus lost.");
        Log($"inject {key}");
        return keyboard.TapAsync(key, token);
    }

    private void ShowState(Snapshot state, Cue? cue)
    {
        Log($"turn {state.Turn} {state.Phase} {cue}");
        if (state.Exiting || state.Phase == Phase.Fault)
        {
            done.TrySetResult(!lost && state.Phase == Phase.Off && readyCount == Sentences + 1);
            return;
        }
        if (state.Phase == Phase.Listening && state.Turn != lastListeningTurn)
        {
            lastListeningTurn = state.Turn;
            int count = ++readyCount;
            BeginInvoke(() =>
            {
                if (count > Sentences)
                {
                    prompt.Text = "已重新开麦。请保持安静，程序即将自动关闭。";
                    controller?.Post(new User(Gesture.Exit));
                    return;
                }
                var phrase = count == 1 ? "今天天气不错" : "明天我们去公园散步";
                prompt.Text = $"第 {count} / {Sentences} 句，请说「{phrase}」。\n说完后保持安静，留在此窗口等下一条提示。";
            });
        }
        else if (state.Phase == Phase.Finishing && readyCount <= Sentences)
            BeginInvoke(() => prompt.Text = "已请求结束本句，正在等待输入法处理。");
    }

    private async Task RunAsync()
    {
        if (target.TextLength != 0) { prompt.Text = "请先手动移走输入的内容，再点开始。"; return; }
        host = Handle;
        start.Enabled = false;
        target.Focus();
        if (!target.Focused || GetForegroundWindow() != host) { start.Enabled = true; return; }
        watch.Start();
        prompt.Text = "正在准备输入法，请稍候…";
        controller = DesktopController.Create(mode, new(), TimeSpan.FromMilliseconds(SystemInformation.DoubleClickTime),
            ShowState, this);
        bool ok = false;
        try
        {
            await controller.DispatchAsync(new User(Gesture.TrayToggle));
            ok = await done.Task.WaitAsync(TimeSpan.FromSeconds(60));
        }
        catch (TimeoutException)
        {
            Log("timeout");
            controller.Post(new User(Gesture.Exit));
            await Task.WhenAny(done.Task, Task.Delay(10000));
        }
        finally { await controller.DisposeAsync(); controller = null; }
        ok = ok && !lost && enters == Sentences && filledLines == Sentences;
        Log($"released ready={readyCount} length={target.TextLength} enters={enters} filled={filledLines} focusLost={lost} pass={ok}");
        prompt.Text = ok ? "连续听写完成，已关闭收音。" : "测试结束，请检查输入法状态。";
        await Task.Delay(1800);
        Close();
    }
}
