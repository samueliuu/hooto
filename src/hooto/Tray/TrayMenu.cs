using System.Drawing.Drawing2D;

namespace Hooto.Tray;

internal sealed record MenuState(bool Chinese, FaceState Face, string Key, TimeSpan Elapsed, bool Dark = false,
    double AnimationSeconds = 0, bool Recovering = false);

internal sealed class TrayMenu : ContextMenuStrip
{
    private readonly Face face;
    private readonly WindowEdge edge;
    private readonly Func<MenuState> read;
    private MenuState state;
    private Palette colors = Palette.For(false);
    private int width;
    private readonly Font brand = new("Segoe UI", 11, FontStyle.Bold);
    private readonly Font body = new("Microsoft YaHei UI", 9);
    private readonly Font small = new("Segoe UI", 9);

    internal TrayMenu(Face face, Func<MenuState> read, Action toggle, Action settings, Action quit)
    {
        this.face = face;
        this.read = read;
        state = read();
        ShowImageMargin = ShowCheckMargin = false;
        DropShadowEnabled = false;
        Renderer = new ToolStripSystemRenderer();
        edge = new WindowEdge(this,menu:true);
        Items.Add(new Entry(this, 0) { Enabled = false });
        Items.Add(new Entry(this, 1, toggle));
        Items.Add(new Entry(this, 2, settings));
        Items.Add(new Entry(this, 3, quit));
        ConfigureLayout();
        RefreshState();
    }

    private void ConfigureLayout()
    {
        width = Math.Max(212, 116 + (int)Math.Ceiling(TextRenderer.MeasureText(state.Key, small).Width * 96d / DeviceDpi));
        int inset = ScalePx(6);
        foreach (Entry entry in Items)
        {
            entry.Margin = new Padding(inset, entry.Index == 0 ? inset - 2 : 0, 0, entry.Index == 3 ? inset - 2 : 0);
            entry.Size = new Size(ScalePx(width), ScalePx(entry.Index is 1 or 2 ? 40 : 35));
        }
        AutoSize = false;
        Size = new Size(ScalePx(width) + 2 * inset, Items.Cast<Entry>().Sum(x => x.Height) + 2 * inset);
    }

    private int ScalePx(int value) => (int)Math.Round(value * DeviceDpi / 96d);

    internal static string Duration(TimeSpan t, FaceState face)
    {
        int hours = (int)t.TotalHours;
        if (face != FaceState.On)
            return hours > 0 ? $"{hours}h {t.Minutes:00}m" : $"{t.Minutes}m";
        return hours > 0 ? $"{hours:00}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes:00}:{t.Seconds:00}";
    }

    internal void RefreshState()
    {
        var next = read();
        bool layout = state.Key != next.Key;
        state = next;
        if (colors.Dark != next.Dark) colors = Palette.For(next.Dark);
        if (BackColor != colors.Paper) BackColor = colors.Paper;
        bool live = next.Face == FaceState.On || next.Recovering;
        bool zh = next.Chinese;
        Items[0].Text = "hooto";
        Items[1].Text = zh ? (live ? "停止听写" : "开始听写") : (live ? "Stop dictation" : "Start dictation");
        Items[2].Text = zh ? "设置" : "Settings";
        Items[3].Text = zh ? "退出 hooto" : "Quit hooto";
        Items[1].AccessibleDescription = state.Key;
        if (layout) ConfigureLayout();
        Invalidate();
    }

    protected override void OnOpening(System.ComponentModel.CancelEventArgs e)
    {
        RefreshState();
        ConfigureLayout();
        base.OnOpening(e);
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        ConfigureLayout();
        // Keep the interactive menu directly under its click-through outline.
        BringToFront();
    }

    private static GraphicsPath Round(float x, float y, float w, float h, float r)
    {
        var path = new GraphicsPath();
        path.AddRoundedRectangle(new RectangleF(x, y, w, h), new System.Drawing.SizeF(2*r, 2*r));
        return path;
    }

    private sealed class Entry : ToolStripMenuItem
    {
        private readonly TrayMenu parent;
        internal int Index { get; }
        internal Entry(TrayMenu menu, int index, Action? action = null)
        {
            parent = menu;
            Index = index;
            AutoSize = false;
            Margin = Padding = Padding.Empty;
            if (action != null) Click += (_, _) => action();
        }
        protected override void OnPaint(PaintEventArgs e) => parent.PaintEntry(e.Graphics, this);
    }

    private void PaintEntry(Graphics g, Entry item)
    {
        var i = item.Index;
        var w = item.Width;
        var h = item.Height;
        int P(int x) => ScalePx(x);
        int top = i == 2 ? P(5) : 0;
        int row = i is 1 or 2 ? h - P(5) : h;
        int cy = top + row / 2;
        bool live = state.Face == FaceState.On;
        var accent = live ? colors.Accent : colors.Dim;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var paper = new SolidBrush(colors.Paper);
        g.FillRectangle(paper,0,0,w,h);
        if (i == 0 || item.Selected)
        {
            using var path = Round(0,top,w,row,P(7));
            using var fill = new SolidBrush(i == 0 && live ?
                colors.Wash : colors.Soft);
            g.FillPath(fill,path);
        }
        void Label(string value, int x, Font font, Color color, bool right = false)
        {
            FontSet.DrawLabel(g,value,font,new Rectangle(P(x),top,w-P(x+10),row),color,
                right ? TextFormatFlags.Right : TextFormatFlags.Left);
        }
        if (i == 0)
        {
            var t = state.AnimationSeconds;
            int radius = P(live ? 12 : 9);
            face.Draw(g,state.Face,t,new Rectangle(P(19)-radius,cy-radius,2*radius,2*radius));
            Label("hooto",36,brand,colors.Ink);
            string duration = Duration(state.Elapsed, state.Face);
            Label(duration,70,small,accent,true);
            int edge = w - P(18) - TextRenderer.MeasureText(g,duration,small,Size.Empty,TextFormatFlags.NoPadding).Width;
            using var wave = new SolidBrush(live ? accent :
                Color.FromArgb((int)(181 - 58 * Math.Cos(t * 2 * Math.PI / 3.4)), accent));
            for (int j=0;j<5;j++)
            {
                if (!live)
                {
                    float dot = 2.6f * DeviceDpi / 96;
                    g.FillEllipse(wave,edge-P(j*4),cy-dot/2,dot,dot);
                    continue;
                }
                float waveHeight = 3+MathF.Abs(MathF.Sin((float)t*5+j*0.85f))*(j is 0 or 4 ? 5 : 10);
                float bar = waveHeight*DeviceDpi/96;
                g.FillRectangle(wave,edge-P(j*4),cy-bar/2,P(2),bar);
            }
            return;
        }
        if (i == 1)
        {
            using var divider = new Pen(colors.Stroke);
            g.DrawLine(divider,P(6),h-1,w-P(6),h-1);
            Label(state.Key,91,small,colors.Dim,true);
        }
        Label(item.Text ?? "",36,body,colors.Ink);
        var saved = g.Save();
        g.TranslateTransform(P(17),cy);
        g.ScaleTransform(DeviceDpi/96f,DeviceDpi/96f);
        using var p = new Pen(i == 1 ? colors.Ink : colors.Dim,1.25f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        if (i == 1 && live)
        {
            using var stop=Round(-5,-5,10,10,2);
            g.DrawPath(p,stop);
        }
        else if (i == 1) g.DrawPolygon(p,new Point[]{new(-4,-6),new(5,0),new(-4,6)});
        else if (i == 2)
        {
            foreach (int sign in new[]{-1,1})
            {
                int y = 3*sign, x = 3*sign;
                g.DrawLine(p,-6,y,x-2,y);
                g.DrawEllipse(p,x-2,y-2,4,4);
                g.DrawLine(p,x+2,y,6,y);
            }
        }
        else
        {
            g.DrawArc(p,-6,-6,12,12,-50,280);
            g.DrawLine(p,0,-7,0,0);
        }
        g.Restore(saved);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { edge.Dispose(); brand.Dispose(); body.Dispose(); small.Dispose(); }
        base.Dispose(disposing);
    }
}
