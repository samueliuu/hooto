using Hooto.Settings;

namespace Hooto.Tray;

internal sealed partial class SettingsWindow
{
    const int Dice = GlowOptions.RandomSlot;
    const float X0 = 143, Pitch = 28, Y = 319;
    readonly Bitmap wheel = Hue.Ring();
    int index => _view.Options.Glow.Slot;
    int roll => _view.Options.Glow.RandomRgb ?? -1;
    int over = -1;

    int SlotAt(PointF p) =>
        _page == SettingsPage.General && !MenuOpen && p.Y >= Y-18 && p.Y < Y+18 &&
        p.X >= X0 - Pitch / 2 && p.X < X0 + Pitch * (Dice + .5f)
            ? (int)((p.X - X0 + Pitch / 2) / Pitch) : -1;

    internal bool PickerDown(PointF p)
    {
        int id = SlotAt(p);
        if (id < 0) return false;
        Dismiss();
        PickerLeave();
        var glow = _view.Options.Glow;
        if (id == Dice) glow = glow with { RandomRgb = Hue.Draw(glow.Rgb) };
        _actions.Glow?.Invoke(glow with { Selected = id });
        Redraw();
        return true;
    }

    internal string? PickerHint(int id) =>
        id == Dice ? Tr("点击随机换色", "Click for a random color") : null;

    void PickerLeave()
    {
        over = -1;
        tip.SetToolTip(this, null);
        hintKind = TooltipKind.None;
        Invalidate();
    }

    bool PickerMove(PointF p)
    {
        int id = SlotAt(p);
        if (id != over)
        {
            over = id;
            _hover = SettingsControl.None;
            hintKind = TooltipKind.None;
            tip.SetToolTip(this, PickerHint(id));
            Invalidate();
        }
        if (id < 0) return false;
        Cursor = Cursors.Hand;
        return true;
    }
}
