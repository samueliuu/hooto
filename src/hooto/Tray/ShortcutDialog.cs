using Shortcut = Hooto.Settings.Shortcut;

namespace Hooto.Tray;

internal sealed class ShortcutDialog : SettingsDialog, IMessageFilter
{
    private readonly Shortcut other;
    private readonly bool chinese;
    private readonly HashSet<Keys> down = [];
    private Shortcut? candidate;
    internal Shortcut? Value { get; private set; }

    internal ShortcutDialog(bool chinese, Shortcut other, bool dark)
        : base(chinese, dark, chinese ? "设置快捷键" : "Set shortcut",
            chinese ? "请按下一个键或组合键" : "Press a key or key combination", canCancel: true)
    {
        this.chinese = chinese;
        this.other = other;
        accept.Enabled = false;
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
            accept.Enabled = false;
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
                accept.Enabled = true;
            }
        }
        return true;
    }
}
