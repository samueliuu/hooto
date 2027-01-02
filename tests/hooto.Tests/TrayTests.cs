using System.Runtime.InteropServices;
using Hooto.Core;
using Hooto.Lighting;
using Hooto.Settings;
using Shortcut = Hooto.Settings.Shortcut;
using Hooto.Tray;

namespace Hooto.Tests;

public sealed class TrayTests
{
    [Theory]
    [InlineData(true, 113, 3.84, 46, 60)]
    [InlineData(false, 76, 0.8, 56, 72)]
    public void EyesKeepTheirOvalShapeAndBlink(bool listening, int x, double seconds, int width, int height)
    {
        using var face = new Face();
        var state = listening ? FaceState.On : FaceState.Off;
        using var bitmap = new Bitmap(256, 256);
        using var g = Graphics.FromImage(bitmap);
        var bounds = new Rectangle(0, 0, 256, 256);
        bool White(int col, int row) => bitmap.GetPixel(col, row) is { A: > 128, G: > 180 };
        int EyeHeight(int col) => Enumerable.Range(0, 256).Count(row => White(col, row));
        void CheckOpenEye()
        {
            Assert.Equal(width, Enumerable.Range(x - 32, 64).Count(col => White(col, 128)));
            Assert.Equal(height, EyeHeight(x));
        }
        face.DrawStill(g, state, bounds);
        CheckOpenEye();
        g.Clear(Color.Transparent);
        face.Draw(g, state, seconds, bounds);
        CheckOpenEye();
        g.Clear(Color.Transparent);
        face.Draw(g, state, 2.8, bounds);
        Assert.InRange(EyeHeight(listening ? 71 : 46), 1, height / 4);
    }

    [Fact]
    public async Task SettingsWindowKeepsRedBrandIconAcrossTrayStates()
    {
        await Sta(() =>
        {
            var view = new SettingsView(Options.Default, true, true, FaceState.Off, "右 Ctrl", "右 Alt", true,
                new UsageView(TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, []));
            using var form = new SettingsWindow(view,
                new SettingsActions(_ => { }, _ => { }, _ => { }, _ => { }, (_,_) => { }, () => { }, _ => { }));
            Assert.True(form.ShowInTaskbar);
            var icon = Assert.IsType<Icon>(form.Icon);
            using var image = icon.ToBitmap();
            Color At(double x, double y) => image.GetPixel((int)(x * image.Width), (int)(y * image.Height));
            var forehead = At(.5, .3);
            Assert.True(forehead.R > 190 && forehead.G < 60, $"Expected hooto red, got {forehead}");
            Assert.True(At(.44, .5).G > 210 && At(.72, .5).G > 210, "Both eyes should look right.");
            Assert.True(At(.5, .09).A < 10, "The static brand icon should have no halo.");
            using var face = new Face();
            using var still = new Bitmap(image.Width, image.Height);
            using (var g = Graphics.FromImage(still))
                face.DrawStill(g, FaceState.On, new Rectangle(Point.Empty, image.Size));
            for (int y = 0; y < image.Height; y++)
            for (int x = 0; x < image.Width; x++)
            {
                var expected = still.GetPixel(x, y);
                var actual = image.GetPixel(x, y);
                Assert.Equal(expected.A, actual.A);
                if (expected.A == 255) Assert.Equal(expected, actual);
            }
            foreach (var state in Enum.GetValues<FaceState>())
            {
                form.RefreshState(view with { Face = state });
                Assert.Same(icon, form.Icon);
            }
        });
    }

    [Fact]
    public async Task SettingsFaceMovesWithTheTrayWithoutAnimatingTheRestOfThePage()
    {
        await Sta(() =>
        {
            var view = new SettingsView(Options.Default, true, true, FaceState.Off, "右 Ctrl", "右 Alt", true,
                new UsageView(TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, []));
            using var form = new SettingsWindow(view,
                new SettingsActions(_ => { }, _ => { }, _ => { }, _ => { }, (_,_) => { }, () => { }, _ => { }));
            _ = form.Handle;
            Bitmap RenderAt(double seconds)
            {
                form.AnimateFace(seconds);
                var image = new Bitmap(form.Width, form.Height);
                form.DrawToBitmap(image, form.ClientRectangle);
                return image;
            }
            foreach (var state in Enum.GetValues<FaceState>())
            {
                form.RefreshState(view with { Face = state });
                using var left = RenderAt(2.64);
                using var right = RenderAt(3.92);
                bool changed = false;
                for (int y = 0; y < left.Height; y++)
                for (int x = 0; x < left.Width; x++)
                {
                    if (left.GetPixel(x,y) == right.GetPixel(x,y)) continue;
                    Assert.True(x < 39 * form.DeviceDpi / 96f && y < 39 * form.DeviceDpi / 96f);
                    changed = true;
                }
                Assert.Equal(state != FaceState.Fault, changed);
            }
        });
    }

    [Fact]
    public async Task CompactTrayFollowsLanguageAndStateWithoutChangingSettings()
    {
        await Sta(() =>
        {
            var commands = new List<string>();
            var state = new MenuState(true, FaceState.Off, "右 Ctrl", TimeSpan.Zero);
            using var face = new Face();
            using var menu = new TrayMenu(face, () => state,
                () => commands.Add("toggle"), () => commands.Add("settings"), () => commands.Add("quit"));
            Assert.Equal(new[] { "hooto", "开始听写", "设置", "退出 hooto" },
                menu.Items.Cast<ToolStripItem>().Select(item => item.Text));
            Assert.False(menu.Items[0].Enabled);
            state = new MenuState(false, FaceState.On, "F9", TimeSpan.FromMinutes(5));
            menu.RefreshState();
            Assert.Equal("F9", menu.Items[1].AccessibleDescription);
            Assert.Equal(new[] { "hooto", "Stop dictation", "Settings", "Quit hooto" },
                menu.Items.Cast<ToolStripItem>().Select(item => item.Text));
            Assert.Empty(commands);
            foreach (ToolStripItem entry in menu.Items) entry.PerformClick();
            Assert.Equal(new[] { "toggle", "settings", "quit" }, commands);
            state = state with { Face = FaceState.Fault };
            menu.RefreshState();
            Assert.Equal("Start dictation", menu.Items[1].Text);
        });
    }

    [Theory]
    [InlineData(0, "0m", "00:00")]
    [InlineData(59, "0m", "00:59")]
    [InlineData(60, "1m", "01:00")]
    [InlineData(313, "5m", "05:13")]
    [InlineData(3600, "1h 00m", "01:00:00")]
    [InlineData(3901, "1h 05m", "01:05:01")]
    [InlineData(90061, "25h 01m", "25:01:01")]
    public void OnlyListeningShowsSeconds(int seconds, string standby, string listening)
    {
        var t = TimeSpan.FromSeconds(seconds);
        Assert.Equal(standby, TrayMenu.Duration(t, FaceState.Off));
        Assert.Equal(listening, TrayMenu.Duration(t, FaceState.On));
    }

    [Fact]
    public void UpgradePreservesControlsAndChangesOnlyNewFile()
    {
        string dir = Path.Combine(AppContext.BaseDirectory, "test-data", Guid.NewGuid().ToString());
        string oldPath = Path.Combine(dir, "old.json");
        var previous = new Options(Mode.Hex, new Preferences(false, false, 8, 30, true), true, Hotkey.Pause);
        new SettingsStore(oldPath).Save(previous);
        var store = new SettingsStore(Path.Combine(dir, "new.json"), oldPath);
        var fromOld = store.Load();
        Assert.Equal(Keys.Pause, fromOld.Control.Key);
        Assert.Equal(Shortcut.DictationDefault, fromOld.Dictation);
        var edited = fromOld.Bind(true, new Shortcut(Keys.F9)).Bind(false, new Shortcut(Keys.Space, Keys.Control | Keys.Shift))
            with { Chinese = false };
        store.Save(edited);
        Assert.Equal(edited, store.Load());
        Assert.Equal(previous, new SettingsStore(oldPath).Load());
    }

    [Fact]
    public async Task SettingsClicksFollowTheRenderedTargetsAndProtectHexYolo()
    {
        await Sta(() =>
        {
            var start = new DateTime(2026, 12, 30, 2, 30, 0);
            var end = start.AddHours(8);
            var view = new SettingsView(Options.Default, true, true, FaceState.Off, "右 Ctrl", "右 Alt", true,
                new UsageView(TimeSpan.Zero, TimeSpan.FromMinutes(4), TimeSpan.FromMinutes(4),
                    [new(start, start.AddMinutes(3), true), new(end.AddMinutes(-4), end, false)]));
            var signals = new List<Signal>();
            var calls = new List<string>();
            GlowOptions? glow = null;
            var mouse = new List<MouseKey>();
            using var form = new SettingsWindow(view, new SettingsActions(signals.Add,
                x => calls.Add($"login {x}"), x => calls.Add($"listen {x}"), x => calls.Add($"language {x}"),
                (c,d) => calls.Add($"key {c} {d}"), () => calls.Add("version"), theme => calls.Add(theme.ToString()), value => glow = value, mouse.Add));
            void Click(SettingsControl id)
            {
                var layout = form.LayoutState;
                if (!layout.Rects.TryGetValue(id, out var r))
                    r = layout.Entries.Single(m => m.Id == id).Bounds;
                var location = new PointF(r.Left + r.Width / 2, r.Top + r.Height / 2);
                var target = form.Hit(location);
                if (target != SettingsControl.None) form.InvokeItem(target);
            }
            Assert.False(form.LayoutState.Rects.ContainsKey(SettingsControl.GlowSwitch));
            foreach (var id in new[] {SettingsControl.MouseMiddle, SettingsControl.MouseX1, SettingsControl.MouseX2, SettingsControl.MouseNone})
            {
                Click(SettingsControl.MouseControl);
                Click(id);
            }
            Assert.Equal(new[] {MouseKey.Middle, MouseKey.X1, MouseKey.X2, MouseKey.None}, mouse);
            Assert.Empty(signals);
            Click(SettingsControl.ManualSwitch);
            Click(SettingsControl.YoloSwitch);
            Click(SettingsControl.PausePreset8);
            Click(SettingsControl.IdlePreset30);
            Click(SettingsControl.ModeHex);
            var initial = view.Options.Preferences;
            Assert.Equal(new Signal[] { new Configure(initial with { AltTakeover = true }),
                new Configure(initial with { Yolo = false }), new Configure(initial with { SilenceSeconds = 8 }),
                new Configure(initial with { IdleMinutes = 30 }), new SelectMode(Mode.Hex) }, signals);
            form.RefreshState(view with { Options = view.Options with { Mode = Mode.Hex } });
            Click(SettingsControl.YoloSwitch);
            Assert.Equal(5, signals.Count);
            Click(SettingsControl.ControlKey);
            Click(SettingsControl.ShortcutCustom);
            Click(SettingsControl.DictationKey);
            Click(SettingsControl.ShortcutDefault);
            var footer = form.LayoutState.Rect(SettingsControl.FooterLanguage);
            Click(SettingsControl.TabGeneral);
            Assert.NotEqual(footer.Top, form.LayoutState.Rect(SettingsControl.FooterLanguage).Top);
            Click(SettingsControl.GlowSwitch);
            Assert.Equal(view.Options.Glow with { Enabled = false }, glow);
            var chart = form.LayoutState.Chart;
            Assert.Equal(end.TimeOfDay, chart.Now);
            Assert.True(chart.Start <= start.TimeOfDay);
            Assert.Equal(2, chart.Spans.Count);
            Assert.Contains(chart.Bands, x => x.Offline);
            Click(SettingsControl.SoundSwitch);
            Assert.Equal(new Configure(initial with { Sounds = false }), signals.Last());
            Click(SettingsControl.StartupSwitch);
            Click(SettingsControl.AutoListenSwitch);
            Click(SettingsControl.FooterLanguage);
            Click(SettingsControl.LanguageEnglish);
            Click(SettingsControl.FooterVersion);
            Assert.Equal(new[] { "key True False", "key False True", "login False", "listen True",
                "language False", "version" }, calls);
        });
    }

    [Fact]
    public async Task AppearanceMenuWorksOnBothPagesWithoutChangingDictation()
    {
        await Sta(() =>
        {
            var view = new SettingsView(Options.Default, true, true, FaceState.Off, "右 Ctrl", "右 Alt", true,
                new UsageView(TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, []));
            var choices = new List<AppTheme>();
            using var form = new SettingsWindow(view, new SettingsActions(_ => Assert.Fail(), _ => Assert.Fail(),
                _ => Assert.Fail(), _ => Assert.Fail(), (_,_) => Assert.Fail(), () => Assert.Fail(), choices.Add));
            using var face = new Face();
            using var menu = new TrayMenu(face, () => new MenuState(view.Chinese, view.Face, view.ControlKey,
                TimeSpan.Zero, view.Dark), () => Assert.Fail(), () => Assert.Fail(), () => Assert.Fail());
            foreach (bool general in new[] { false, true })
            {
                form.SelectGeneral(general);
                view = view with { Chinese = !general };
                form.RefreshState(view);
                var size = form.Size;
                var footer = form.LayoutState;
                var button = footer.Rect(SettingsControl.FooterTheme);
                Assert.True(button.Left > footer.Rect(SettingsControl.FooterLanguage).Right);
                Assert.True(button.Right < footer.Rect(SettingsControl.FooterVersion).Left);
                foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light, AppTheme.System })
                {
                    form.InvokeItem(form.Hit(new PointF(button.X+5, button.Y+5)));
                    var option = form.LayoutState.Entries.Single(x => x.Id.ToString() == "Theme" + theme).Bounds;
                    form.InvokeItem(form.Hit(new PointF(option.X+10, option.Y+12)));
                    Assert.Equal(theme, Assert.Single(choices));
                    choices.Clear();
                    Assert.Empty(form.LayoutState.Entries);
                    var options = view.Options with { Theme = theme };
                    view = view with { Options = options, Dark = options.IsDark(general) };
                    form.RefreshState(view);
                    menu.RefreshState();
                    var palette = Palette.For(view.Dark);
                    Assert.Equal(palette.Soft, form.BackColor);
                    Assert.Equal(palette.Paper, menu.BackColor);
                    Assert.Equal(size, form.Size);
                }
            }
        });
    }

    [Theory]
    [InlineData(false, 1f)]
    [InlineData(true, 1.25f)]
    [InlineData(false, 1.5f)]
    [InlineData(true, 2f)]
    public void WindowEdgeHasSoftCornersAndLeavesContentClear(bool menu, float scale)
    {
        const int pad = 64;
        using var edge = WindowEdge.Render(new Size(200,150), Color.White, menu, scale, pad);
        Assert.Equal(0, edge.GetPixel(pad+100,pad+75).A);
        Assert.Equal(255, edge.GetPixel(pad+100,pad).A);
        Assert.InRange(edge.GetPixel(pad+100,pad+151).A, 1, 100);
        Assert.Contains(Enumerable.Range(0, 34), x => edge.GetPixel(pad+x,pad).A is > 60 and < 255);
        Assert.Equal(0, edge.GetPixel(0,0).A);
    }

    [Fact]
    public async Task SettingsFitEachPageAndKeepControlsAndActionsAligned()
    {
        await Sta(() =>
        {
            var initial = Options.Default;
            var view = new SettingsView(initial, true, true, FaceState.Off, "右 Ctrl", "右 Alt", true,
                new UsageView(TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, []));
            using var form = new SettingsWindow(view,
                new SettingsActions(_ => { }, _ => { }, _ => { }, _ => { }, (_,_) => { }, () => { }, _ => { }));
            var width = form.Width;
            foreach (bool chinese in new[] { true, false })
            foreach (bool general in new[] { true, false })
            {
                form.SelectGeneral(general);
                form.RefreshState(view with { Chinese = chinese });
                var layout = form.LayoutState;
                Assert.Equal(width, form.Width);
                Assert.InRange(form.Height/layout.Scale-layout.Rect(SettingsControl.FooterVersion).Bottom,5,7);
                if (general)
                {
                    Assert.True(layout.Rect(SettingsControl.GlowSwitch).Top > layout.Rect(SettingsControl.SoundSwitch).Bottom);
                    Assert.True(layout.Rect(SettingsControl.GlowSwitch).Bottom < layout.Rect(SettingsControl.StartupSwitch).Top);
                    Assert.True(layout.UpdatesSheet.Bottom < layout.Rect(SettingsControl.FooterLanguage).Top);
                    continue;
                }
                var mouse = layout.Rect(SettingsControl.MouseControl);
                Assert.Equal(mouse.Size, layout.Rect(SettingsControl.ControlKey).Size);
                Assert.Equal(mouse.Size, layout.Rect(SettingsControl.DictationKey).Size);
                Assert.Equal(mouse.X, layout.Rect(SettingsControl.DictationKey).X);
                Assert.True(layout.Rect(SettingsControl.ControlKey).Right < layout.Rect(SettingsControl.MouseControl).Left);
                Assert.True(layout.Rect(SettingsControl.DictationKey).Bottom < layout.Rect(SettingsControl.ManualSwitch).Top);
                Assert.True(layout.Rect(SettingsControl.ManualSwitch).Bottom < layout.Rect(SettingsControl.PausePreset3).Top);
                Assert.True(layout.Sheet3.Bottom < layout.Rect(SettingsControl.FooterLanguage).Top);
                Assert.True(layout.Rect(SettingsControl.IdlePreset5).Left > 135);
                foreach (var id in new[]{SettingsControl.PauseEdit, SettingsControl.IdleEdit})
                {
                    form.InvokeItem(id);
                    Assert.NotNull(form.LayoutState.DurationEdit);
                    Assert.True(form.LayoutState.DurationEdit.Input.Left > 170);
                    form.InvokeItem(SettingsControl.CustomCancel);
                    Assert.Null(form.LayoutState.DurationEdit);
                }
            }
        });
    }

    [Fact]
    public void AltTakeoverRoundTripsAndDefaultsToOffForLegacySettings()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "test-data", Guid.NewGuid().ToString(), "settings.json");
        var store = new SettingsStore(path);
        var saved = new Options(Mode.Universal, new Preferences(false, true, 6, 15, AltTakeover: true), true, Hotkey.Pause);
        store.Save(saved);
        Assert.True(store.Load().Preferences.AltTakeover);
        Assert.Equal(saved, store.Load());

        File.WriteAllText(path, """{"Mode":"Hex","Preferences":{"Yolo":false,"SilenceSeconds":7},"AutoListen":true}""");
        var legacy = store.Load();
        Assert.False(legacy.Preferences.AltTakeover);
        Assert.False(legacy.Preferences.Yolo);
        Assert.Equal(7, legacy.Preferences.SilenceSeconds);
        Assert.True(legacy.AutoListen);
    }

    [Fact]
    public void AutoUpdatePersistsAndDefaultsToOnWhenUnspecified()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "test-data", Guid.NewGuid().ToString(), "settings.json");
        var store = new SettingsStore(path);
        Assert.True(Options.Default.AutoUpdate);
        Assert.True(store.Load().AutoUpdate);

        var saved = Options.Default with { AutoUpdate = false };
        store.Save(saved);
        Assert.False(store.Load().AutoUpdate);

        File.WriteAllText(path, """{"Mode":"Hex","Preferences":{"Yolo":false},"AutoListen":true}""");
        var legacy = store.Load();
        Assert.True(legacy.AutoUpdate);
        Assert.True(legacy.AutoListen);
    }

    [Fact]
    public Task AutoUpdateSwitchTogglesByMouseAndKeyboardAndShowsItsState() => Sta(() =>
    {
        var view = new SettingsView(Options.Default with { AutoUpdate = false }, true, false, FaceState.Off, "右 Ctrl", "右 Alt", true,
            new UsageView(default, default, default, []));
        var changes = new List<bool>();
        using var form = new SettingsWindow(view, new SettingsActions(_ => Assert.Fail(), _ => Assert.Fail(),
            _ => Assert.Fail(), _ => Assert.Fail(), (_, _) => Assert.Fail(), () => Assert.Fail(), _ => Assert.Fail(),
            null, null, value =>
            {
                changes.Add(value);
                view = view with { Options = view.Options with { AutoUpdate = value } };
            }));
        form.SelectGeneral(true);

        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var down = typeof(SettingsWindow).GetMethod("OnMouseDown", flags)!;
        var up = typeof(SettingsWindow).GetMethod("OnMouseUp", flags)!;
        var key = typeof(SettingsWindow).GetMethod("ProcessCmdKey", flags)!;

        Bitmap Render()
        {
            var bitmap = new Bitmap(form.Width, form.Height);
            form.DrawToBitmap(bitmap, form.ClientRectangle);
            return bitmap;
        }
        bool WhiteAt(Bitmap image, float x, float y)
        {
            var pixel = image.GetPixel((int)MathF.Round(x * form.LayoutState.Scale), (int)MathF.Round(y * form.LayoutState.Scale));
            return pixel.R > 240 && pixel.G > 240 && pixel.B > 240;
        }

        var rect = form.LayoutState.Rect(SettingsControl.AutoUpdateSwitch);
        Assert.Equal(form.LayoutState.Rect(SettingsControl.AutoListenSwitch).Size, rect.Size);
        Assert.True(form.LayoutState.UpdatesSheet.Contains(rect));
        Assert.True(form.LayoutState.UpdatesSheet.Bottom < form.LayoutState.Rect(SettingsControl.FooterLanguage).Top);
        Assert.Equal(SettingsControl.AutoUpdateSwitch, form.Hit(new PointF(rect.Left + 2, rect.Top + rect.Height / 2)));
        Assert.Contains(SettingsControl.AutoUpdateSwitch, form.LayoutState.FocusOrder);

        using (var off = Render())
        {
            Assert.True(WhiteAt(off, rect.Left + 9.5f, rect.Top + 9.5f));
            Assert.False(WhiteAt(off, rect.Right - 9.5f, rect.Top + 9.5f));
        }

        var center = new Point((int)MathF.Round((rect.X + rect.Width / 2) * form.LayoutState.Scale),
            (int)MathF.Round((rect.Y + rect.Height / 2) * form.LayoutState.Scale));
        down.Invoke(form, [new MouseEventArgs(MouseButtons.Left, 1, center.X, center.Y, 0)]);
        up.Invoke(form, [new MouseEventArgs(MouseButtons.Left, 1, center.X, center.Y, 0)]);
        Assert.Equal(new[] { true }, changes);
        form.RefreshState(view);

        using (var on = Render())
        {
            Assert.False(WhiteAt(on, rect.Left + 9.5f, rect.Top + 9.5f));
            Assert.True(WhiteAt(on, rect.Right - 9.5f, rect.Top + 9.5f));
        }

        int tabs = form.LayoutState.FocusOrder.IndexOf(SettingsControl.AutoUpdateSwitch) + 1;
        for (int i = 0; i < tabs; i++) key.Invoke(form, [new Message(), Keys.Tab]);
        key.Invoke(form, [new Message(), Keys.Enter]);
        Assert.Equal(new[] { true, false }, changes);
    });

    [Fact]
    public async Task TrayFramesMatchTheThreeStatesAndSoundsLoad()
    {
        await Sta(() =>
        {
            using var face = new Face();
            using var off = face.Frame(FaceState.Off, 0.8).ToBitmap();
            using var on = face.Frame(FaceState.On, 0.8).ToBitmap();
            using var animated = face.Frame(FaceState.On, 2.64).ToBitmap();
            Assert.InRange(animated.GetPixel(32, 6).A, 30, 160);
            using var error = face.Frame(FaceState.Fault, 0.8).ToBitmap();
            var center = off.GetPixel(off.Width / 2, off.Height / 2);
            Assert.True(center.A > 240 && center.R < 10);
            var red = on.GetPixel(on.Width / 2, on.Height / 2);
            Assert.True(red.R > 200 && red.G < 30);
            var yellow = error.GetPixel(error.Width / 4, error.Height / 2);
            Assert.True(yellow.R > 210 && yellow.G > 120 && yellow.B < 110);
            Assert.Same(face.Frame(FaceState.Fault, 0), face.Frame(FaceState.Fault, 7));
            foreach (var cue in Enum.GetValues<Cue>())
            {
                using var player = new System.Media.SoundPlayer(Path.Combine(AppContext.BaseDirectory, "Tray", "Sounds", $"{cue}.wav"));
                player.Load();
                Assert.True(player.IsLoadCompleted);
            }
        });
    }

    [Fact]
    public Task ColorPickerOnlyHintsTheDiceAndClearsItOnDismiss() => Sta(() =>
    {
        var view = new SettingsView(Options.Default, true, false, FaceState.Off, "Right Ctrl", "Right Alt", true,
            new UsageView(default, default, default, []));
        using var form = new SettingsWindow(view, new SettingsActions(_ => Assert.Fail(), _ => Assert.Fail(),
            _ => Assert.Fail(), _ => Assert.Fail(), (_, _) => Assert.Fail(), () => Assert.Fail(), _ => Assert.Fail(),
            value => view = view with { Options = view.Options with { Glow = value } }));
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var move = typeof(SettingsWindow).GetMethod("OnMouseMove", flags)!;
        var tip = (ToolTip)typeof(SettingsWindow).GetField("tip", flags)!.GetValue(form)!;
        Assert.False(form.LayoutState.Rects.ContainsKey(SettingsControl.GlowColor));
        form.SelectGeneral(true);
        foreach (bool zh in new[] { true, true, false })
        {
            form.RefreshState(view with { Chinese = zh });
            form.InvokeItem(SettingsControl.GlowColor);
            foreach (var item in form.LayoutState.Entries)
            {
                var r = item.Bounds;
                var scale = form.LayoutState.Scale;
                move.Invoke(form, [new MouseEventArgs(MouseButtons.None, 0,
                    (int)((r.X + r.Width / 2) * scale), (int)((r.Y + r.Height / 2) * scale), 0)]);
                if (item.Id == SettingsControl.GlowRandom)
                    Assert.Equal(zh ? "点击随机换色，右击换色不收起" : "Click for a random color, or right-click to keep open", tip.GetToolTip(form));
                else Assert.True(string.IsNullOrEmpty(tip.GetToolTip(form)));
            }
            form.InvokeItem(SettingsControl.GlowRandom);
            Assert.NotNull(view.Options.Glow.RandomRgb);
            Assert.True(string.IsNullOrEmpty(tip.GetToolTip(form)));
        }
    });

    [Fact]
    public Task GlowStyleDoesNotToggleTheLightOrChangeItsColor() => Sta(() =>
    {
        var original = new GlowOptions(false, GlowOptions.RandomSlot, 0x518782);
        var view = new SettingsView(Options.Default with { Glow = original }, false, false, FaceState.Off,
            "Right Ctrl", "Right Alt", true, new UsageView(default, default, default, []));
        int changes = 0;
        using var form = new SettingsWindow(view, new SettingsActions(_ => Assert.Fail(), _ => Assert.Fail(),
            _ => Assert.Fail(), _ => Assert.Fail(), (_, _) => Assert.Fail(), () => Assert.Fail(), _ => Assert.Fail(),
            value => { ++changes; view = view with { Options = view.Options with { Glow = value } }; }));
        form.SelectGeneral(true);
        void Click(SettingsControl id)
        {
            var rect = form.LayoutState.Rect(id);
            var point = new PointF(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
            Assert.Null(form.LayoutState.Popup);
            Assert.Equal(id, form.Hit(point));
            Assert.Contains(id, form.LayoutState.FocusOrder);
            form.InvokeItem(id);
            form.RefreshState(view);
        }
        Click(SettingsControl.FullEdge);
        Click(SettingsControl.FullEdge);
        Assert.Equal(1, changes);
        Assert.Equal(original with { Style = GlowStyle.FullEdge }, view.Options.Glow);
        Click(SettingsControl.GlowSwitch);
        Assert.Equal(original with { Enabled = true, Style = GlowStyle.FullEdge }, view.Options.Glow);
        Click(SettingsControl.TopPulse);
        Assert.Equal(original with { Enabled = true }, view.Options.Glow);
    });

    [Fact]
    public Task PickerHasFivePresetsAndOneDiceWithoutAnEditor() => Sta(() =>
    {
        var initial = Options.Default;
        var view = new SettingsView(initial, true, false, FaceState.Off, "Right Ctrl", "Right Alt", true,
            new UsageView(default, default, default, []));
        SettingsWindow? window = null;
        using var form = window = new SettingsWindow(view, new SettingsActions(_ => Assert.Fail(),
            _ => Assert.Fail(), _ => Assert.Fail(), _ => Assert.Fail(), (_, _) => Assert.Fail(),
            () => Assert.Fail(), _ => Assert.Fail(), value =>
            {
                view = view with { Options = view.Options with { Glow = value } };
                window!.RefreshState(view);
            }));
        form.SelectGeneral(true);
        Assert.DoesNotContain(form.Controls.OfType<TextBox>(), x => x.CharacterCasing == CharacterCasing.Upper);
        static PointF Center(RectangleF r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);
        var layout = form.LayoutState;
        var controls = new[] { SettingsControl.TopPulse, SettingsControl.FullEdge,
            SettingsControl.GlowColor, SettingsControl.GlowSwitch };
        var row = Center(layout.Rect(SettingsControl.GlowSwitch)).Y;
        foreach (var id in controls)
        {
            var point = Center(layout.Rect(id));
            Assert.Equal(row, point.Y);
            Assert.Equal(id, form.Hit(point));
        }
        void Choose(int i)
        {
            form.InvokeItem(SettingsControl.GlowColor);
            var opened = form.LayoutState;
            Assert.Equal(6, opened.Entries.Count);
            Assert.NotNull(opened.Popup);
            var entry = opened.Entries[i];
            Assert.True(opened.Popup.Value.Contains(entry.Bounds));
            var target = form.Hit(Center(entry.Bounds));
            Assert.Equal(entry.Id, target);
            form.InvokeItem(target);
            Assert.Null(form.LayoutState.Popup);
            Assert.Equal(i, view.Options.Glow.Slot);
        }
        form.InvokeItem(SettingsControl.FullEdge);
        form.InvokeItem(SettingsControl.GlowSwitch);
        foreach (var i in Enumerable.Range(0, 6)) Choose(i);
        var roll = view.Options.Glow;
        Assert.Equal(GlowOptions.RandomSlot, roll.Selected);
        Choose(GlowOptions.RandomSlot);
        Assert.NotEqual(roll.Rgb, view.Options.Glow.Rgb);
        Assert.Equal(GlowStyle.FullEdge, view.Options.Glow.Style);
        Assert.False(view.Options.Glow.Enabled);
        form.InvokeItem(SettingsControl.GlowColor);
        void RightClick(int index)
        {
            var point = Center(form.LayoutState.Entries[index].Bounds);
            var e = new MouseEventArgs(MouseButtons.Right, 1, (int)(point.X * layout.Scale), (int)(point.Y * layout.Scale), 0);
            foreach (string method in new[] { "OnMouseDown", "OnMouseUp" })
                typeof(SettingsWindow).GetMethod(method, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .Invoke(form, [e]);
            Assert.NotNull(form.LayoutState.Popup);
            Assert.Equal(index, view.Options.Glow.Slot);
        }
        RightClick(2);
        RightClick(GlowOptions.RandomSlot);
        int previous = view.Options.Glow.Rgb;
        RightClick(GlowOptions.RandomSlot);
        Assert.NotEqual(previous, view.Options.Glow.Rgb);
        Assert.Equal(SettingsControl.None, form.Hit(Center(layout.Rect(SettingsControl.GlowSwitch))));
        form.SelectGeneral(false);
        Assert.Null(form.LayoutState.Popup);
    });

    [Theory]
    [InlineData("hardware")]
    [InlineData("software")]
    [InlineData("beacon")]
    public Task ShowingGlowRestoresNativeTopmostStyle(string kind) => Sta(() =>
    {
        [DllImport("user32")] static extern int GetWindowLongW(nint hwnd, int index);
        [DllImport("user32")] static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int w, int h, uint flags);
        const int exStyle = -20, topmost = 0x8;
        var desktop = SystemInformation.VirtualScreen;
        var area = new Rectangle(desktop.Left - 800, desktop.Top - 600, 641, 361);
        using Form light = kind switch
        {
            "beacon" => new Beacon(area),
            "software" => new SoftwareWave(area),
            _ => new Glass(area)
        };
        if (light is Glass) Assert.True(Native.SetLayeredWindowAttributes(light.Handle, 0, 255, 2));
        if (light is SoftwareWave wave)
            foreach (double t in new[] { .3, 3, 4, 20, 27 })
                wave.Draw(GlowMotion.At(t, GlowStyle.TopPulse, .8), 0x00997e);

        // Reproduce a native window losing its topmost bit while WinForms still requests it.
        Assert.True(SetWindowPos(light.Handle, -2, 0, 0, 0, 0, 0x13));
        Assert.Equal(0, GetWindowLongW(light.Handle, exStyle) & topmost);
        if (light is Beacon lamp) lamp.Set(1, 35);
        else light.Show();
        Application.DoEvents();
        Assert.Equal(topmost, GetWindowLongW(light.Handle, exStyle) & topmost);
    });

    [Fact]
    public Task UniversalModeButtonFollowsTheLanguageAndKeepsHexOnTheRight() => Sta(() =>
    {
        var view = new SettingsView(Options.Default, true, true, FaceState.Off, "右 Ctrl", "右 Alt", true,
            new UsageView(default, default, default, []));
        using var form = new SettingsWindow(view, new SettingsActions(_ => { }, _ => { }, _ => { }, _ => { },
            (_, _) => { }, () => { }, _ => { }));
        Assert.Equal("通用", form.UniversalCaption);
        var chinese = form.LayoutState.Rect(SettingsControl.ModeUniversal);
        Assert.True(chinese.Right < form.LayoutState.Rect(SettingsControl.ModeHex).Left);
        form.RefreshState(view with { Chinese = false });
        Assert.Equal("Universal", form.UniversalCaption);
        var english = form.LayoutState.Rect(SettingsControl.ModeUniversal);
        Assert.True(chinese.Width < english.Width, $"Chinese {chinese.Width}, English {english.Width}");
        Assert.True(english.Right < form.LayoutState.Rect(SettingsControl.ModeHex).Left);
        form.RefreshState(view);
        Assert.Equal("通用", form.UniversalCaption);
        Assert.Equal(chinese, form.LayoutState.Rect(SettingsControl.ModeUniversal));
    });

    [Fact]
    public Task GlowStyleIconsShowLocalizedHoverTooltips() => Sta(() =>
    {
        var view = new SettingsView(Options.Default, true, true, FaceState.Off, "右 Ctrl", "右 Alt", true,
            new UsageView(TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, []));
        using var form = new SettingsWindow(view, new SettingsActions(_ => { }, _ => { }, _ => { }, _ => { },
            (_, _) => { }, () => { }, _ => { }));
        form.SelectGeneral(true);
        form.RefreshState(view);
        var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var move = typeof(SettingsWindow).GetMethod("OnMouseMove", flags, null,
            new[] { typeof(MouseEventArgs) }, null)!;
        var leave = typeof(SettingsWindow).GetMethod("OnMouseLeave", flags, null,
            new[] { typeof(EventArgs) }, null)!;
        var tip = (ToolTip)typeof(SettingsWindow).GetField("tip", flags)!.GetValue(form)!;
        void MoveTo(SettingsControl id)
        {
            var rect = form.LayoutState.Rect(id);
            float scale = form.LayoutState.Scale;
            var point = new Point((int)MathF.Round((rect.Left + rect.Width / 2) * scale),
                (int)MathF.Round((rect.Top + rect.Height / 2) * scale));
            move.Invoke(form, [new MouseEventArgs(MouseButtons.None, 0, point.X, point.Y, 0)]);
        }

        MoveTo(SettingsControl.TopPulse);
        Assert.Equal("顶部呼吸", tip.GetToolTip(form));
        MoveTo(SettingsControl.FullEdge);
        Assert.Equal("四周环绕", tip.GetToolTip(form));
        MoveTo(SettingsControl.TopPulse);
        Assert.Equal("顶部呼吸", tip.GetToolTip(form));
        Assert.True(tip.OwnerDraw);
        MoveTo(SettingsControl.FooterVersion);
        Assert.Equal("点击检查更新", tip.GetToolTip(form));
        leave.Invoke(form, [EventArgs.Empty]);
        Assert.True(string.IsNullOrEmpty(tip.GetToolTip(form)));
        view = view with { Chinese = false };
        form.RefreshState(view);
        MoveTo(SettingsControl.FooterVersion);
        Assert.Equal("Click to check for updates", tip.GetToolTip(form));
        MoveTo(SettingsControl.FullEdge);
        Assert.Equal("Full Edge", tip.GetToolTip(form));
        MoveTo(SettingsControl.TopPulse);
        Assert.Equal("Top Pulse", tip.GetToolTip(form));
    });

    [Theory]
    [InlineData(true, 3, 10)]
    [InlineData(false, 1, 60)]
    public Task DurationPopupEditsOnlyItsOwnDraft(bool pause, int min, int max) => Sta(() =>
    {
        var view = new SettingsView(Options.Default, true, false, FaceState.Off, "右 Ctrl", "右 Alt", true,
            new UsageView(default, default, default, []));
        var changes = new List<Signal>();
        using var form = new SettingsWindow(view, new SettingsActions(changes.Add, _ => Assert.Fail(),
            _ => Assert.Fail(), _ => Assert.Fail(), (_, _) => Assert.Fail(), () => Assert.Fail(), _ => Assert.Fail()));
        var edit = pause ? SettingsControl.PauseEdit : SettingsControl.IdleEdit;
        var preset = pause ? SettingsControl.PausePreset5 : SettingsControl.IdlePreset10;
        var original = form.LayoutState;
        form.InvokeItem(edit);
        var menu = form.LayoutState;
        Assert.Equal(original.Rect(preset), menu.Rect(preset));
        Assert.True(menu.Popup!.Value.Top > original.Rect(edit).Bottom);
        Assert.All(menu.Entries, row => Assert.True(menu.Popup.Value.Contains(row.Bounds)));
        var input = Assert.Single(form.Controls.OfType<TextBox>());
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        void Wheel(Control target, int delta, int x, int y) =>
            typeof(Control).GetMethod("OnMouseWheel", flags)!.Invoke(target,
                [new HandledMouseEventArgs(MouseButtons.None, 0, x, y, delta)]);
        input.Text = "6";
        Wheel(form, 120, 2, 2);
        Wheel(input, 60, 2, 2);
        Assert.Equal("6", input.Text);
        Wheel(input, 60, 2, 2);
        Assert.Equal("7", input.Text);
        Wheel(form, -120, input.Left + 3, input.Top + 3);
        Assert.Equal("6", input.Text);
        form.InvokeItem(SettingsControl.CustomMore);
        Assert.Equal("7", input.Text);
        form.InvokeItem(SettingsControl.CustomLess);
        Assert.Equal("6", input.Text);
        Wheel(input, 120 * 60, 2, 2);
        Assert.Equal(max.ToString(), input.Text);
        Wheel(input, -120 * 60, 2, 2);
        Assert.Equal(min.ToString(), input.Text);
        form.InvokeItem(SettingsControl.CustomCancel);
        form.InvokeItem(edit);
        Assert.Equal(pause ? "5" : "10", input.Text);
        var key = typeof(SettingsWindow).GetMethod("ProcessCmdKey", flags)!;
        key.Invoke(form, [new Message(), Keys.Escape]);
        Assert.Null(form.LayoutState.Popup);
        Assert.Empty(changes);
        form.InvokeItem(edit);
        input.Text = "7";
        if (pause) key.Invoke(form, [new Message(), Keys.Enter]);
        else form.InvokeItem(SettingsControl.CustomApply);
        var p = view.Options.Preferences;
        Assert.Equal(pause ? p with { SilenceSeconds = 7 } : p with { IdleMinutes = 7 },
            Assert.IsType<Configure>(Assert.Single(changes)).Value);
        Assert.Null(form.LayoutState.Popup);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task SettingsDialogsUseTheAppPaletteAndKeepSaveLeftOfCancel(bool dark) => Sta(() =>
    {
        using var shortcut = new ShortcutDialog(true, Shortcut.ControlDefault, dark);
        using var notice = new SettingsDialog(true, dark, null, "已是最新版本。", false);
        foreach (var dialog in new[] { shortcut, notice })
        {
            Assert.Equal(Palette.For(dark).Soft, dialog.BackColor);
            Assert.Equal(Palette.For(dark).Ink, dialog.ForeColor);
            Assert.Equal(DialogResult.OK, dialog.AcceptButton!.DialogResult);
            Assert.Equal(DialogResult.Cancel, dialog.CancelButton!.DialogResult);
        }
        Assert.True(((Button)shortcut.AcceptButton!).Right < ((Button)shortcut.CancelButton!).Left);
        Assert.False(((Button)shortcut.AcceptButton).Enabled);
        Assert.Equal("确定", ((Button)notice.AcceptButton!).Text);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task UpdateDialogsUseTheSettingsThemeAndKeepNotesAboveActions(bool dark) => Sta(() =>
    {
        using var manual = new SettingsDialog(true, dark, null, "当前目录无写入权限，请手动更新。", true, "前往下载页");
        using var offer = new SettingsDialog(false, dark, "v1.0.0", "", true, "Update and restart", "Bug fixes");
        foreach (var dialog in new[] { manual, offer })
        {
            var accept = (Button)dialog.AcceptButton!;
            var cancel = (Button)dialog.CancelButton!;
            Assert.True(accept.Right < cancel.Left);
            Assert.Equal(accept.Size, cancel.Size);
            Assert.True(dialog.ClientRectangle.Contains(cancel.Bounds));
            Assert.Equal(Palette.For(dark).Soft, dialog.BackColor);
            dialog.ApplyPalette(Palette.For(!dark));
            Assert.Equal(Palette.For(!dark).Soft, dialog.BackColor);
        }
        var notes = Assert.Single(offer.Controls.OfType<TextBox>());
        Assert.True(notes.ReadOnly);
        Assert.Equal("Bug fixes", notes.Text);
        Assert.True(notes.Bottom < ((Button)offer.AcceptButton!).Top);
        Assert.Equal(Palette.For(!dark).Paper, notes.BackColor);
        Assert.Equal(Palette.For(!dark).Ink, notes.ForeColor);
    });

    [Fact]
    public Task BothDialogHeadersMirrorTheSettingsFaceAndAnimation() => Sta(() =>
    {
        var view = new SettingsView(Options.Default, true, true, FaceState.Off, "右 Ctrl", "右 Alt", true,
            new UsageView(default, default, default, []));
        using var settings = new SettingsWindow(view,
            new SettingsActions(_ => { }, _ => { }, _ => { }, _ => { }, (_,_) => { }, () => { }, _ => { }));
        using var shortcut = new ShortcutDialog(true, Shortcut.ControlDefault, false) { Owner = settings };
        using var notice = new SettingsDialog(true, false, null, "hooto", false) { Owner = settings };
        foreach (var dialog in new[] { shortcut, notice })
        {
            var title = dialog.Controls.OfType<Label>().Single(x => x.TextAlign == ContentAlignment.MiddleLeft);
            Assert.Equal(dialog == shortcut ? "设置快捷键" : "", title.Text);
            var area = SettingsWindow.FaceArea(dialog.DeviceDpi / 96f);
            int[] Pixels(Form window)
            {
                using var bitmap = new Bitmap(window.Width, window.Height);
                window.DrawToBitmap(bitmap, window.ClientRectangle);
                return (from y in Enumerable.Range(area.Y, area.Height)
                        from x in Enumerable.Range(area.X, area.Width)
                        select bitmap.GetPixel(x, y).ToArgb()).ToArray();
            }
            foreach (var state in Enum.GetValues<FaceState>())
            {
                settings.RefreshState(view with { Face = state });
                settings.AnimateFace(.8);
                var first = Pixels(dialog);
                Assert.Equal(Pixels(settings), first);
                settings.AnimateFace(3.84);
                var next = Pixels(dialog);
                Assert.Equal(Pixels(settings), next);
                Assert.Equal(state == FaceState.Fault, first.SequenceEqual(next));
            }
        }
    });

    private static Task Sta(Action check)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { check(); done.SetResult(); }
            catch (Exception error) { done.SetException(error); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }
}
