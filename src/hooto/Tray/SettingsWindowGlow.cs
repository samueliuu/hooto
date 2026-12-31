using Hooto.Settings;
using Id = Hooto.Tray.SettingsControl;

namespace Hooto.Tray;

internal sealed partial class SettingsWindow
{
    private readonly Bitmap wheel = Hue.Ring();
    private static readonly Id[] ColorSlots =
        [Id.GlowTeal, Id.GlowSky, Id.GlowViolet, Id.GlowBerry, Id.GlowGold, Id.GlowRandom];

    private static void BuildColorPicker(SettingsLayout layout)
    {
        var button = layout.Rect(Id.GlowColor);
        const int pitch = 29;
        var menu = new RectangleF(button.Right - 155, button.Bottom + 3, pitch * ColorSlots.Length + 16, 42);
        layout.Popup = menu;
        for (int i = 0; i < ColorSlots.Length; i++)
        {
            var rect = new RectangleF(menu.X + 8 + pitch * i, menu.Y + 5, pitch, 32);
            layout.Entries.Add(new MenuEntry(ColorSlots[i], rect));
        }
    }

    private void PickColor(int slot)
    {
        var glow = _view.Options.Glow;
        if (slot == GlowOptions.RandomSlot) glow = glow with { RandomRgb = Hue.Draw(glow.Rgb) };
        _actions.Glow?.Invoke(glow with { Selected = slot });
    }
}
