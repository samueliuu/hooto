using System.Drawing.Drawing2D;

namespace Hooto.Tray;

internal class SettingsDialog : Form
{
    private readonly WindowEdge edge;
    private readonly FontSet fonts;
    private Palette colors;
    protected readonly Label hint;
    protected readonly Button accept;
    private readonly TextBox? details;

    internal SettingsDialog(bool chinese, bool dark, string? caption, string message, bool canCancel,
        string? action = null, string? notes = null)
    {
        Text = caption ?? "hooto";
        fonts = new FontSet(english: !chinese);
        FormBorderStyle = FormBorderStyle.None;
        DoubleBuffered = true;
        MinimizeBox = MaximizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleDimensions = new SizeF(96,96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(336,164);
        colors = Palette.For(dark);
        BackColor = colors.Soft;
        ForeColor = colors.Ink;
        var title = new DialogLabel(this) { Bounds = new Rectangle(40,1,255,43), Text = caption ?? "",
            TextAlign = ContentAlignment.MiddleLeft };
        Point anchor = default;
        title.MouseDown += (_, e) => anchor = e.Location;
        title.MouseMove += (_, e) =>
        {
            if (e.Button == MouseButtons.Left && title.Capture)
                Location = new Point(Left + e.X - anchor.X, Top + e.Y - anchor.Y);
        };
        var close = new ActionButton(this) { Bounds = new Rectangle(295,9,28,28), Text = "×",
            TabStop = false, AccessibleName = chinese ? "关闭" : "Close", DialogResult = DialogResult.Cancel };
        hint = new DialogLabel(this) { Bounds = new Rectangle(18,44,300,54), TextAlign = ContentAlignment.MiddleCenter,
            BackColor = colors.Paper, Text = message };
        accept = new ActionButton(this, true) { Bounds = new Rectangle(canCancel ? 136 : 232,114,86,32),
            DialogResult = DialogResult.OK, Text = canCancel ? (chinese ? "保存" : "Save") : (chinese ? "确定" : "OK") };
        Controls.AddRange([title, hint, accept, close]);
        AcceptButton = accept;
        CancelButton = close;
        if (canCancel)
        {
            var cancel = new ActionButton(this) { Bounds = new Rectangle(232,114,86,32), DialogResult = DialogResult.Cancel,
                Text = chinese ? "取消" : "Cancel" };
            Controls.Add(cancel);
            CancelButton = cancel;
            if (action != null)
            {
                accept.Text = action;
                accept.SetBounds(18,114,145,32);
                cancel.SetBounds(173,114,145,32);
            }
            if (notes != null)
            {
                ClientSize = new Size(336,344);
                hint.Height = 234;
                details = new TextBox { Bounds = new Rectangle(28,56,280,210), Multiline = true,
                    ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.None,
                    BackColor = colors.Paper, ForeColor = colors.Ink, Font = fonts.Body,
                    Text = notes, TabStop = false };
                Controls.Add(details);
                details.BringToFront();
                accept.Top = cancel.Top = 294;
                ActiveControl = cancel;
            }
        }
        edge = new WindowEdge(this);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Owner is SettingsWindow settings) settings.DrawFace(e.Graphics, DeviceDpi / 96f);
    }

    internal void ApplyPalette(Palette palette)
    {
        colors = palette;
        BackColor = colors.Soft;
        ForeColor = colors.Ink;
        hint.BackColor = colors.Paper;
        if (details != null)
        {
            details.BackColor = colors.Paper;
            details.ForeColor = colors.Ink;
        }
        Invalidate(true);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            fonts.Dispose();
            edge.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed class DialogLabel(SettingsDialog dialog) : Label
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            var colors = dialog.colors;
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
                using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                using var ink = new SolidBrush(colors.Ink);
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                g.DrawString(Text, Font, ink, Rectangle.Inflate(ClientRectangle, -DeviceDpi / 10, 0), format);
            }
            else
            {
                float scale = DeviceDpi / 96f;
                g.ScaleTransform(scale,scale);
                FontSet.DrawLabel(g,"hooto",dialog.fonts.Brand,new(0,0,60,43),colors.Ink);
                float centerX = (dialog.ClientSize.Width / 2f - Left) / scale;
                FontSet.DrawLabel(g,Text,dialog.fonts.Body,new(centerX-64,0,128,43),colors.Ink,
                    TextFormatFlags.HorizontalCenter);
            }
        }
    }

    private sealed class ActionButton(SettingsDialog dialog, bool primary = false) : Button
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            var colors = dialog.colors;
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
}
