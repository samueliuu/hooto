using System.Drawing.Drawing2D;
using Shortcut = Hooto.Settings.Shortcut;

namespace Hooto.Tray;

internal sealed class ShortcutDialog : Form, IMessageFilter
{
    private readonly WindowEdge edge;
    private readonly Label hint;
    private readonly Button save;
    private readonly Shortcut other;
    private readonly bool chinese;
    private readonly HashSet<Keys> down = [];
    private Shortcut? candidate;
    internal Shortcut? Value { get; private set; }

    internal ShortcutDialog(bool chinese, Shortcut other, bool dark)
    {
        this.chinese = chinese;
        this.other = other;
        Text = chinese ? "设置快捷键" : "Set shortcut";
        FormBorderStyle = FormBorderStyle.None;
        DoubleBuffered = true;
        MinimizeBox = MaximizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleDimensions = new SizeF(96,96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(336,164);
        var colors = Palette.For(dark);
        BackColor = colors.Soft;
        ForeColor = colors.Ink;
        var title = new DialogLabel(colors) { Bounds = new Rectangle(18,10,280,26), Text = Text,
            TextAlign = ContentAlignment.MiddleLeft };
        Point anchor = default;
        title.MouseDown += (_, e) => anchor = e.Location;
        title.MouseMove += (_, e) =>
        {
            if (e.Button == MouseButtons.Left && title.Capture)
                Location = new Point(Left + e.X - anchor.X, Top + e.Y - anchor.Y);
        };
        var close = new ActionButton(colors) { Bounds = new Rectangle(295,9,28,28), Text = "×",
            TabStop = false, AccessibleName = chinese ? "关闭" : "Close", DialogResult = DialogResult.Cancel };
        hint = new DialogLabel(colors) { Bounds = new Rectangle(18,44,300,54), TextAlign = ContentAlignment.MiddleCenter,
            BackColor = colors.Paper, Text = chinese ? "请按下一个键或组合键" : "Press a key or key combination" };
        save = new ActionButton(colors, true) { Bounds = new Rectangle(232,114,86,32), Enabled=false,
            DialogResult = DialogResult.OK, Text = chinese ? "保存" : "Save" };
        var cancel = new ActionButton(colors) { Bounds = new Rectangle(136,114,86,32), DialogResult = DialogResult.Cancel,
            Text = chinese ? "取消" : "Cancel" };
        Controls.AddRange([title, hint, save, cancel, close]);
        edge = new WindowEdge(this);
        CancelButton = cancel;
        AcceptButton = save;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) edge.Dispose();
        base.Dispose(disposing);
    }

    private sealed class DialogLabel(Palette colors) : Label
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(colors.Soft);
            bool center = TextAlign == ContentAlignment.MiddleCenter;
            if (center)
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using var path = new GraphicsPath();
                float diameter = 16 * DeviceDpi / 96f;
                path.AddRoundedRectangle(new Rectangle(0,0,Width-1,Height-1), new SizeF(diameter,diameter));
                using var brush = new SolidBrush(colors.Paper);
                g.FillPath(brush,path);
                using var pen = new Pen(colors.Stroke);
                g.DrawPath(pen,path);
            }
            FontSet.DrawLabel(g,Text,Font,ClientRectangle,colors.Ink,
                center ? TextFormatFlags.HorizontalCenter : TextFormatFlags.Left);
        }
    }

    private sealed class ActionButton(Palette colors, bool primary = false) : Button
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(colors.Soft);
            bool hover = ClientRectangle.Contains(PointToClient(Cursor.Position));
            var color = !Enabled ? colors.TabBackground : primary ? colors.SwitchOn :
                hover ? colors.Hover : TabStop ? colors.Paper : colors.Soft;
            if (Enabled && primary && hover) color = Palette.Blend(color, Color.Black, .12f);
            using var path = new GraphicsPath();
            float diameter = 14 * DeviceDpi / 96f;
            path.AddRoundedRectangle(new Rectangle(1,1,Width-2,Height-2), new SizeF(diameter,diameter));
            using var brush = new SolidBrush(color);
            g.FillPath(brush,path);
            if (Focused && ShowFocusCues)
            {
                using var pen = new Pen(colors.Ink);
                g.DrawPath(pen,path);
            }
            FontSet.DrawLabel(g,Text,Font,ClientRectangle,!Enabled ? colors.Dim : primary ? Color.White : colors.Ink,
                TextFormatFlags.HorizontalCenter);
        }
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Application.AddMessageFilter(this);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        Application.RemoveMessageFilter(this);
        base.OnFormClosed(e);
    }

    protected override void OnDeactivate(EventArgs e)
    {
        down.Clear();
        candidate = null;
        base.OnDeactivate(e);
    }

    public bool PreFilterMessage(ref Message m)
    {
        // Local to this modal dialog. Never capture another application's keystrokes.
        if (ActiveForm != this || m.Msg is not (0x100 or 0x101 or 0x104 or 0x105)) return false;
        var key = (Keys)(int)m.WParam;
        if (key is Keys.Escape or Keys.Tab or Keys.Enter) return false;
        bool extended = (m.LParam & 0x1000000) != 0;
        key = key switch
        {
            Keys.ControlKey => extended ? Keys.RControlKey : Keys.LControlKey,
            Keys.Menu => extended ? Keys.RMenu : Keys.LMenu,
            Keys.ShiftKey => ((m.LParam >> 16) & 255) == 0x36 ? Keys.RShiftKey : Keys.LShiftKey,
            _ => key
        };
        if (m.Msg is 0x100 or 0x104)
        {
            if (!down.Add(key)) return true;
            var modifiers = Keys.None;
            foreach (var held in down)
                if (held != key)
                    modifiers |= held switch
                    {
                        Keys.LControlKey or Keys.RControlKey => Keys.Control,
                        Keys.LMenu or Keys.RMenu => Keys.Alt,
                        Keys.LShiftKey or Keys.RShiftKey => Keys.Shift,
                        _ => Keys.None
                    };
            candidate = new Shortcut(key, modifiers);
            Value = null;
            save.Enabled = false;
            hint.Text = candidate.Label(chinese);
        }
        else if (down.Remove(key) && down.Count == 0 && candidate is { } captured)
        {
            if (!captured.IsValid)
                hint.Text = chinese ? "请换一个键或组合键" : "Choose another shortcut";
            else if (captured.Conflicts(other))
                hint.Text = chinese ? "与另一个快捷键冲突，请重试" : "Shortcut conflict. Try another key.";
            else
            {
                Value = captured;
                save.Enabled = true;
            }
        }
        return true;
    }
}
