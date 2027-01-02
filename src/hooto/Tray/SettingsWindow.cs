using Hooto.Settings;
using Hooto.Core;
using Id = Hooto.Tray.SettingsControl;

namespace Hooto.Tray;

internal sealed partial class SettingsWindow : Form
{
    private SettingsView _view;
    private readonly SettingsActions _actions;
    private readonly FontSet zhFonts = new();
    private readonly FontSet enFonts = new(english: true);
    private FontSet _fonts => IsChinese ? zhFonts : enFonts;
    private readonly Face _face = new();
    private readonly Icon brandIcon = new(typeof(SettingsWindow), "hooto.ico");
    private readonly Dictionary<Font, Font> scaled = [];
    private readonly WindowEdge edge;
    private Palette _palette = null!;
    private SettingsLayout _layout = new();
    private float _scale;
    private SettingsPage _page;
    private PopupKind _popup;
    private int wheelRemainder;
    private bool EditingDuration => _popup is PopupKind.PauseDuration or PopupKind.IdleDuration;
    private (int Current, int Min, int Max) Duration => _popup == PopupKind.PauseDuration
        ? (_view.Options.Preferences.SilenceSeconds, 3, 10)
        : (_view.Options.Preferences.IdleMinutes, 1, 60);
    private readonly TextBox input = new() { BorderStyle = BorderStyle.None, MaxLength = 2,
        TextAlign = HorizontalAlignment.Center, Visible = false };
    private Id _hover, _focus, pressed;
    private MouseButtons pressedButton;
    private ChartBand? _hoverBand;
    private readonly ToolTip tip = new() { InitialDelay = 320, ReshowDelay = 100, AutoPopDelay = 7500 };
    private TooltipKind hintKind;
    private const TextFormatFlags TipFormat = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
    private string DurationHint => _popup == PopupKind.PauseDuration
        ? Tr("请输入 3 到 10 秒","Enter 3 to 10 seconds")
        : Tr("请输入 1 到 60 分钟","Enter 1 to 60 minutes");
    private Point? drag;

    private bool IsChinese => _view.Chinese;
    private bool MouseOnlyHold => _view.Options.MouseKey != MouseKey.None && !_view.CanHold;
    private bool CanHold => _view.CanHold || MouseOnlyHold;
    private string MouseLabel(MouseKey key) => key switch
    {
        MouseKey.Middle => Tr("中键", "Middle button"),
        MouseKey.X1 => Tr("侧键 1", "Side button 1"),
        MouseKey.X2 => Tr("侧键 2", "Side button 2"),
        _ => Tr("未设置", "Not set")
    };
    private string MouseCaption => (_view.Options.MouseKey, IsChinese) switch
    {
        (MouseKey.Middle, false) => "Middle",
        (MouseKey.X1, false) => "Side 1",
        (MouseKey.X2, false) => "Side 2",
        _ => MouseLabel(_view.Options.MouseKey)
    };
    private string Tr(string zh, string en) => IsChinese ? zh : en;
    internal string UniversalCaption => Tr("通用", "Universal");
    private string VersionText => _view.UpdateStatus ?? "v" + Updates.Release.Current;

    internal SettingsWindow(SettingsView view, SettingsActions actions)
    {
        _view = view;
        _actions = actions;
        FormBorderStyle = FormBorderStyle.None;
        AutoScaleMode = AutoScaleMode.None;
        MaximizeBox = false;
        DoubleBuffered = true;
        Text = "hooto";
        Icon = brandIcon;
        ApplyPalette(view.Dark);
        tip.OwnerDraw = true;
        tip.Popup += (_, e) =>
        {
            string text = e.AssociatedControl == input ? DurationHint : tip.GetToolTip(this) ?? "";
            var size = TextRenderer.MeasureText(text, ScaledFont(_fonts.Tooltip), new Size((int)(300 * _scale), int.MaxValue), TipFormat);
            e.ToolTipSize = size + new Size((int)(18 * _scale), (int)(12 * _scale));
        };
        tip.Draw += (_, e) =>
        {
            var r = e.Bounds;
            e.Graphics.Clear(_palette.Paper);
            ControlPaint.DrawBorder(e.Graphics, r, _palette.Keyline, ButtonBorderStyle.Solid);
            r.Inflate(-(int)(9 * _scale), -(int)(6 * _scale));
            TextRenderer.DrawText(e.Graphics, e.ToolTipText, ScaledFont(_fonts.Tooltip), r, _palette.Ink, TipFormat);
        };
        input.KeyPress += (_, e) => e.Handled = !char.IsControl(e.KeyChar) && !char.IsAsciiDigit(e.KeyChar);
        input.TextChanged += (_, _) => { if (input.Visible) tip.Hide(input); };
        input.MouseDown += (_, _) => { _focus = Id.None; Invalidate(); };
        input.MouseWheel += (_, e) => DurationWheel(e, new Point(input.Left + e.X, input.Top + e.Y));
        MouseWheel += (_, e) => DurationWheel(e, e.Location);
        Controls.Add(input);
        FitDpi(DeviceDpi);
        edge = new WindowEdge(this);
    }

    private void ApplyPalette(bool dark)
    {
        _palette = Palette.For(dark);
        BackColor = _palette.Soft;
        input.BackColor = _palette.Paper;
        input.ForeColor = _palette.Ink;
        foreach (var dialog in OwnedForms.OfType<SettingsDialog>()) dialog.ApplyPalette(_palette);
    }

    private Font ScaledFont(Font font)
    {
        if (_scale == 1) return font;
        if (scaled.TryGetValue(font, out var existing)) return existing;
        return scaled[font] = new Font(font.FontFamily, font.Size * _scale, font.Style, GraphicsUnit.Pixel);
    }

    private void FitDpi(int dpi)
    {
        _scale = dpi / 96f;
        foreach (var font in scaled.Values) font.Dispose();
        scaled.Clear();
        input.Font = ScaledFont(_fonts.Body);
        Redraw();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        FitDpi(e.DeviceDpiNew);
    }

    private void Redraw()
    {
        RebuildLayout();
        var size = new Size((int)Math.Round(WindowWidth * _scale), (int)Math.Round(WindowHeight * _scale));
        if (ClientSize != size)
        {
            ClientSize = size;
            if (Visible && WindowState == FormWindowState.Normal)
            {
                var area = Screen.FromControl(this).WorkingArea;
                if (Bottom > area.Bottom) Top = Math.Max(area.Top, area.Bottom - Height);
            }
        }
        if (_layout.DurationEdit is { } edit)
        {
            var rect = edit.Input;
            input.SetBounds((int)((rect.X+3)*_scale), (int)(rect.Y*_scale+(rect.Height*_scale-input.PreferredHeight)/2),
                (int)((rect.Width-6)*_scale),input.PreferredHeight);
        }
        Invalidate();
    }

    internal void RefreshState(SettingsView view)
    {
        if (_view.Chinese != view.Chinese || _view.UpdateStatus != view.UpdateStatus || _view.DictationKey != view.DictationKey ||
            _view.Options.MouseKey != view.Options.MouseKey || _view.ControlKey != view.ControlKey)
            Hint(TooltipKind.None);
        if (view.Dark != _palette.Dark) ApplyPalette(view.Dark);
        bool faceChanged = _view.Face != view.Face;
        _view = view;
        if (faceChanged) RefreshDialogFaces();
        input.Font = ScaledFont(_fonts.Body);
        Redraw();
    }

    internal void SelectGeneral(bool general)
    {
        Dismiss();
        _page = general ? SettingsPage.General : SettingsPage.Dictation;
        _hover = _focus = Id.None;
        _hoverBand = null;
        Redraw();
    }

    private bool MenuOpen => _popup != PopupKind.None;

    private void Dismiss()
    {
        Hint(TooltipKind.None);
        if (_popup == PopupKind.GlowColors || EditingDuration) _hover = _focus = Id.None;
        if (input.Visible) tip.Hide(input);
        _popup = PopupKind.None;
        wheelRemainder = 0;
        input.Visible = false;
    }

    private void Edit(PopupKind kind)
    {
        _popup = kind;
        input.Text = Duration.Current.ToString();
        Redraw();
        input.Visible = true;
        input.Focus();
        input.SelectAll();
    }

    private void DurationWheel(MouseEventArgs e, Point point)
    {
        if (e is HandledMouseEventArgs { Handled: true } || _layout.DurationEdit is not { } edit ||
            !edit.Stepper.Contains(Logical(point))) return;
        if (e is HandledMouseEventArgs handled) handled.Handled = true;
        int steps = Math.DivRem(wheelRemainder + e.Delta, SystemInformation.MouseWheelScrollDelta, out wheelRemainder);
        if (steps != 0) StepDuration(steps);
    }

    private void StepDuration(int steps)
    {
        var (current, min, max) = Duration;
        if (int.TryParse(input.Text, out int value)) current = value;
        input.Text = Math.Clamp(current + steps, min, max).ToString();
        input.SelectionStart = input.TextLength;
        input.Focus();
    }

    private void ApplyDuration()
    {
        bool pause = _popup == PopupKind.PauseDuration;
        var (_, min, max) = Duration;
        if (!int.TryParse(input.Text, out int n) || n < min || n > max)
        {
            tip.Show(DurationHint, input, 0, input.Height+3, 2500);
            input.Focus();
            input.SelectAll();
            return;
        }
        var p = _view.Options.Preferences;
        Dismiss();
        _actions.Post(new Configure(pause ? p with { SilenceSeconds = n } : p with { IdleMinutes = n }));
        Redraw();
    }

    internal void InvokeItem(Id id)
    {
        var p = _view.Options.Preferences;
        var shortcut = _popup;
        if (EditingDuration)
        {
            switch (id)
            {
                case Id.CustomLess: StepDuration(-1); return;
                case Id.CustomMore: StepDuration(1); return;
                case Id.CustomInput: input.Focus(); input.SelectAll(); return;
                case Id.CustomApply: ApplyDuration(); return;
            }
        }
        Dismiss();
        if (shortcut == PopupKind.GlowColors)
        {
            int slot = Array.IndexOf(ColorSlots, id);
            if (slot >= 0) PickColor(slot);
            Redraw();
            return;
        }
        switch (id)
        {
            case Id.TabDictation: case Id.TabGeneral: SelectGeneral(id == Id.TabGeneral); return;
            case Id.Close: Close(); return;
            case Id.Minimize: WindowState = FormWindowState.Minimized; break;
            case Id.ControlKey: _popup = PopupKind.Control; break;
            case Id.MouseControl: _popup = PopupKind.Mouse; break;
            case Id.MouseNone: _actions.MouseControl?.Invoke(MouseKey.None); break;
            case Id.MouseMiddle: _actions.MouseControl?.Invoke(MouseKey.Middle); break;
            case Id.MouseX1: _actions.MouseControl?.Invoke(MouseKey.X1); break;
            case Id.MouseX2: _actions.MouseControl?.Invoke(MouseKey.X2); break;
            case Id.DictationKey: _popup = PopupKind.Dictation; break;
            case Id.ShortcutDefault: case Id.ShortcutCustom:
                Redraw();
                _actions.Shortcut(shortcut == PopupKind.Control, id == Id.ShortcutDefault); break;
            case Id.GlowColor: _popup = PopupKind.GlowColors; break;
            case Id.GlowSwitch:
                _actions.Glow?.Invoke(_view.Options.Glow with { Enabled = !_view.Options.Glow.Enabled });
                break;
            case Id.TopPulse: case Id.FullEdge:
                var style = id == Id.TopPulse ? GlowStyle.TopPulse : GlowStyle.FullEdge;
                if (_view.Options.Glow.Style != style)
                    _actions.Glow?.Invoke(_view.Options.Glow with { Style = style });
                break;
            case Id.ManualSwitch: _actions.Post(new Configure(p with { AltTakeover = !p.AltTakeover })); break;
            case Id.ModeHex: case Id.ModeUniversal:
                var mode = id == Id.ModeHex ? Mode.Hex : Mode.Universal;
                if (_view.Options.Mode != mode) _actions.Post(new SelectMode(mode));
                break;
            case Id.YoloSwitch when _view.Options.Mode == Mode.Universal:
                _actions.Post(new Configure(p with { Yolo = !p.Yolo })); break;
            case Id.PausePreset3: case Id.PausePreset5: case Id.PausePreset8:
                _actions.Post(new Configure(p with { SilenceSeconds = id == Id.PausePreset3 ? 3 : id == Id.PausePreset5 ? 5 : 8 })); break;
            case Id.IdlePreset5: case Id.IdlePreset10: case Id.IdlePreset30:
                _actions.Post(new Configure(p with { IdleMinutes = id == Id.IdlePreset5 ? 5 : id == Id.IdlePreset10 ? 10 : 30 })); break;
            case Id.PauseEdit: Edit(PopupKind.PauseDuration); return;
            case Id.IdleEdit: Edit(PopupKind.IdleDuration); return;
            case Id.SoundSwitch: _actions.Post(new Configure(p with { Sounds = !p.Sounds })); break;
            case Id.StartupSwitch: _actions.Login(!_view.Startup); break;
            case Id.AutoListenSwitch: _actions.AutoListen(!_view.Options.AutoListen); break;
            case Id.AutoUpdateSwitch: _actions.AutoUpdate?.Invoke(!_view.Options.AutoUpdate); break;
            case Id.FooterLanguage: _popup = PopupKind.Language; break;
            case Id.LanguageChinese: case Id.LanguageEnglish: _actions.Language(id == Id.LanguageChinese); break;
            case Id.FooterTheme: _popup = PopupKind.Theme; break;
            case Id.ThemeLight: _actions.Theme(AppTheme.Light); break;
            case Id.ThemeDark: _actions.Theme(AppTheme.Dark); break;
            case Id.ThemeSystem: _actions.Theme(AppTheme.System); break;
            case Id.FooterVersion: _actions.CheckUpdate(); break;
        }
        Redraw();
    }

    private PointF Logical(Point point) => new(point.X/_scale,point.Y/_scale);

    internal SettingsLayout LayoutState => _layout;

    internal Id Hit(PointF point)
    {
        if (MenuOpen)
            return _layout.Entries
                .FirstOrDefault(entry => entry.Bounds.Contains(point)).Id;
        return _layout.Hits.FirstOrDefault(hit => hit.Enabled && hit.Bounds.Contains(point)).Id;
    }

    private void Hint(TooltipKind kind)
    {
        if (kind == hintKind) return;
        hintKind = kind;
        tip.SetToolTip(this, kind switch
        {
            TooltipKind.TopPulse => Tr("顶部呼吸","Top Pulse"),
            TooltipKind.FullEdge => Tr("四周环绕","Full Edge"),
            TooltipKind.GlowRandom => Tr("点击随机换色，右击换色不收起","Click for a random color, or right-click to keep open"),
            TooltipKind.Theme => Tr("外观","Appearance"),
            TooltipKind.Version => _view.UpdateStatus ?? Tr("点击检查更新","Click to check for updates"),
            TooltipKind.Dictation => _view.DictationKey,
            TooltipKind.Control => _view.ControlKey,
            TooltipKind.Mouse => MouseLabel(_view.Options.MouseKey),
            TooltipKind.Manual => Tr($"按一下 {_view.DictationKey}，本句改为手动。再按结束，下一句恢复自动。",
                $"Tap {_view.DictationKey} once to keep this sentence open. Tap again to end it. The next sentence ends automatically."),
            TooltipKind.Yolo => Tr("开启后，文字上屏就自动按回车。在聊天窗口里，这可能会直接发送消息。",
                "Press Enter automatically after dictation. This can send a message in chat."),
            TooltipKind.Hold when !CanHold => Tr("仅右 Ctrl 和鼠标键支持按住。","Only Right Ctrl and mouse buttons support Hold."),
            TooltipKind.Hold => (MouseOnlyHold ? Tr("仅鼠标键支持按住。","Only the mouse button supports Hold. ") : "") +
                Tr("按住时停顿不结束，松开后重新计时。","Hold to ignore pauses. Release to restart the pause timer."),
            TooltipKind.AutoUpdate => Tr("听写空闲且 30 秒无键鼠操作后自动静默升级；成功时托盘提示，失败保持静默。","Updates silently after 30s of idle time; success shows in the tray, failures stay quiet."),
            _ => null
        });
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        var point = Logical(e.Location);
        if (e.Button != MouseButtons.Left && (e.Button != MouseButtons.Right || _popup != PopupKind.GlowColors)) return;
        pressedButton = e.Button;
        pressed = Hit(point);
        _focus = Id.None;
        if (pressed != Id.None) return;
        if (e.Button == MouseButtons.Right || _layout.Popup?.Contains(point) == true) return;
        if (MenuOpen) { Dismiss(); Redraw(); return; }
        if (point.Y <= 44) drag = e.Location;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        drag = null;
        var id = pressed;
        pressed = Id.None;
        if (e.Button != pressedButton || id == Id.None || Hit(Logical(e.Location)) != id) return;
        if (e.Button == MouseButtons.Left) InvokeItem(id);
        else if (e.Button == MouseButtons.Right && _popup == PopupKind.GlowColors)
        {
            int slot = Array.IndexOf(ColorSlots, id);
            if (slot >= 0) PickColor(slot);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (drag is { } anchor && e.Button == MouseButtons.Left)
        {
            Location = new Point(Left+e.X-anchor.X, Top+e.Y-anchor.Y);
            return;
        }
        var point = Logical(e.Location);
        Id id = Hit(point);
        Cursor = id == Id.CustomInput ? Cursors.IBeam : id != Id.None && id != Id.HoldGesture ? Cursors.Hand : Cursors.Default;
        Hint(id == Id.GlowRandom ? TooltipKind.GlowRandom : MenuOpen ? TooltipKind.None :
            _layout.TooltipAnchors.FirstOrDefault(k => k.Value.Any(r => r.Contains(point))).Key);
        var band = _layout.Chart.Bands.FirstOrDefault(b => b.Area.Contains(point));
        if (_hover == id && _hoverBand == band) return;
        _hover = id;
        _hoverBand = band;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hoverBand = null;
        _hover = Id.None;
        Hint(TooltipKind.None);
        Invalidate();
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        if (!MenuOpen) return;
        Dismiss();
        Redraw();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape)
        {
            if (MenuOpen) { Dismiss(); Redraw(); }
            else Close();
            return true;
        }
        if (EditingDuration)
        {
            if (keyData is Keys.Up or Keys.Down) { StepDuration(keyData == Keys.Up ? 1 : -1); return true; }
            if (keyData == Keys.Enter && _focus is Id.None or Id.CustomInput) { ApplyDuration(); return true; }
        }
        if (_popup == PopupKind.GlowColors && keyData is Keys.Left or Keys.Right)
            keyData = keyData == Keys.Left ? Keys.Up : Keys.Down;
        if (keyData is Keys.Tab or (Keys.Shift | Keys.Tab) or Keys.Up or Keys.Down)
        {
            var order = MenuOpen ? _layout.Entries
                .Select(x => x.Id).ToList() : _layout.FocusOrder;
            int i = order.IndexOf(_focus);
            bool back = keyData == Keys.Up || keyData.HasFlag(Keys.Shift);
            _focus = order[(i < 0 ? (back ? order.Count-1 : 0) : i+order.Count+(back ? -1 : 1)) % order.Count];
            Invalidate();
            return true;
        }
        if ((keyData is Keys.Enter or Keys.Space) && _focus != Id.None)
        {
            InvokeItem(_focus);
            _focus = Id.None;
            return true;
        }
        return base.ProcessCmdKey(ref msg,keyData);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            wheel.Dispose();
            edge.Dispose();
            tip.Dispose();
            _face.Dispose();
            brandIcon.Dispose();
            zhFonts.Dispose();
            enFonts.Dispose();
            foreach (var font in scaled.Values) font.Dispose();
        }
        base.Dispose(disposing);
    }
}
