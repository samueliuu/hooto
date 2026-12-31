using System.Diagnostics;
using System.Runtime.InteropServices;
using Hooto.Windows;

internal static class WindowCheck
{
    private static readonly Size[] Samples = [new(468, 435), new(450, 280), new(236, 60), new(720, 180), new(313, 93)];
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint hwnd, int command);
    [DllImport("user32.dll")] private static extern int GetWindowRgnBox(nint hwnd, out Rectangle box);
    private const int ShowNoActivate = 4;
    private sealed class Popup : Form
    {
        protected override CreateParams CreateParams
        {
            get
            {
                var parameters = base.CreateParams;
                const int noActivate = 0x08000000, toolWindow = 0x80;
                parameters.ExStyle |= noActivate | toolWindow;
                return parameters;
            }
        }
        internal void Replace() => RecreateHandle();
        internal Popup()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            Bounds = new Rectangle(SystemInformation.VirtualScreen.Left - 2000, -1000, 313, 93);
        }
    }

    internal static int Fixture()
    {
        using var unrelated = new Popup();
        using var bubble = new Popup();
        ShowWindow(unrelated.Handle, ShowNoActivate);
        bool other = true;
        int round = 0;
        using var pump = new WindowsFormsSynchronizationContext();
        pump.Post(async _ =>
        {
            while (await Task.Run(Console.ReadLine) is { } command)
            {
                switch (command)
                {
                    case "show":
                        bubble.Size = Samples[round++];
                        ShowWindow(bubble.Handle, ShowNoActivate);
                        break;
                    case "replace": bubble.Replace(); break;
                    case "move": bubble.Bounds = new Rectangle(bubble.Left - 500, -700, 73, 27); break;
                    case "other": other = !other; ShowWindow(unrelated.Handle, other ? ShowNoActivate : 0); break;
                    case "hide": ShowWindow(bubble.Handle, 0); break;
                }
                Console.WriteLine(bubble.Handle);
            }
            Application.ExitThread();
        }, null);
        Application.Run();
        return 0;
    }

    internal static int Run()
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true
        };
        if (Path.GetFileNameWithoutExtension(start.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(typeof(WindowCheck).Assembly.Location);
        start.ArgumentList.Add("window-fixture");
        using var fixture = Process.Start(start)!;
        using var ui = new WindowsFormsSynchronizationContext();
        int result = 1;
        ui.Post(async _ =>
        {
            try
            {
                await Check(ui, fixture);
                result = 0;
            }
            catch (Exception error) { Console.Error.WriteLine(error); }
            finally
            {
                fixture.StandardInput.Close();
                Application.ExitThread();
            }
        }, null);
        Application.Run();
        if (!fixture.WaitForExit(3000)) return 1;
        return result;
    }

    private static async Task Check(SynchronizationContext ui, Process fixture)
    {
        async Task<nint> Send(string command)
        {
            await fixture.StandardInput.WriteLineAsync(command);
            var line = await fixture.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(3));
            return nint.Parse(line!);
        }

        await Send("ready");
        WindowId? known = null;
        for (int i = 0; i < Samples.Length; i++)
        {
            if (i >= 2 && await Send("replace") == known?.Handle) throw new Exception("Fixture retained its handle.");
            int events = 0;
            await using var observer = new RecordingWindow(ui, known, id => known = id, () => events++);
            if (i == 1) observer.SetBubbleHidden(true);
            observer.Arm();
            if (observer.Visible) throw new Exception("Adopted an existing popup.");
            var handle = await Send("show");
            if (i == 1 && GetWindowRgnBox(handle, out _) != 1) throw new Exception("Cached bubble flashed.");
            var timer = Stopwatch.StartNew();
            while (!observer.Visible && timer.ElapsedMilliseconds < 2500) await Task.Delay(20);
            if (known?.Handle != handle || known?.Process != fixture.Id || !observer.Visible)
                throw new Exception($"Fixture match failed. target={known?.Handle == handle}, owner={known?.Process == fixture.Id}, " +
                    $"visible={WindowSurvey.VisibleWindows(false).Any(w => w.Handle == handle)}, " +
                    $"eligible={WindowSurvey.VisibleWindows(true).Any(w => w.Handle == handle)}, events={events}.");
            observer.SetBubbleHidden(true);
            if (!observer.Visible || GetWindowRgnBox(handle, out _) != 1) throw new Exception("Clip failed.");
            observer.SetBubbleHidden(false);
            if (!observer.Visible || GetWindowRgnBox(handle, out _) == 1) throw new Exception("Restore failed.");
            await Send("other");
            await Send("move");
            if (!observer.Visible) throw new Exception("Lost the active popup.");
            observer.SetBubbleHidden(true);
            await Send("hide");
            await Task.Delay(60);
            if (observer.Visible || events == 0) throw new Exception("Missing end or event.");
            Console.WriteLine($"Turn {i+1} {Samples[i]}: matched, resized, hidden, events={events}");
        }
        if (known is { } last && GetWindowRgnBox(last.Handle, out _) == 1)
            throw new Exception("Bubble still clipped after release.");
    }
}
