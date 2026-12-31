using System.Drawing.Drawing2D;
using Hooto.Settings;
namespace Hooto.Tray;

internal sealed partial class SettingsWindow
{
    void PaintPicker(Graphics g)
    {
        var c = _palette; float s = _scale;
        var state = g.Save(); g.SmoothingMode = SmoothingMode.AntiAlias;
        RectangleF R(float x, float y, float w, float h) => new(x * s, y * s, w * s, h * s);
        void Dot(float x, float y, float r, int color)
        {
            using var b = new SolidBrush(Color.FromArgb(unchecked((int)0xff000000) | color));
            g.FillEllipse(b, R(x - r, y - r, 2 * r, 2 * r));
        }
        int index = _view.Options.Glow.Slot, roll = _view.Options.Glow.RandomRgb ?? -1;
        for (int i = 0; i < _layout.Entries.Count; i++)
        {
            var item = _layout.Entries[i];
            float x = item.Bounds.X + item.Bounds.Width / 2, y = item.Bounds.Y + item.Bounds.Height / 2;
            if (i == index || item.Id == _hover || item.Id == _focus)
            {
                using var pen = new Pen(index == i ? c.Ink : c.Dim, s * 1.25f);
                g.DrawEllipse(pen, R(x - 12, y - 12, 24, 24));
            }
            if (i < GlowOptions.RandomSlot) Dot(x, y, 8.5f, GlowOptions.Presets[i].Color);
            else
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(wheel, R(x - 11, y - 11, 22, 22));
                if (roll >= 0) Dot(x, y, 7.25f, roll);
                using var pen = new Pen(c.Ink, s);
                if (roll < 0) g.DrawRoundedRectangle(pen, R(x - 5, y - 5, 10, 10), new SizeF(3 * s, 3 * s));
                int ink = roll >= 0 ? 0xffffff : c.Ink.ToArgb();
                for (int k = -1; k <= 1; k++) Dot(x + 2.6f * k, y - 2.6f * k, 1.0f, ink);
            }
        }
        g.Restore(state);
    }
}
