using System.Drawing.Drawing2D;
using Hooto.Core;
using Hooto.Settings;
using Id = Hooto.Tray.SettingsControl;

namespace Hooto.Tray;

internal sealed partial class SettingsWindow
{
    private double faceSeconds;
    internal static Rectangle FaceArea(float scale) =>
        Rectangle.Ceiling(new RectangleF(8*scale, 8*scale, 29*scale, 29*scale));

    internal void DrawFace(Graphics g, float scale)
    {
        float size = _view.Face == FaceState.On ? 25 : 19;
        float offset = (45 - size) / 2;
        var bounds = new RectangleF(offset*scale, offset*scale, size*scale, size*scale);
        _face.Draw(g, _view.Face, faceSeconds, Rectangle.Round(bounds));
    }

    internal void AnimateFace(double seconds)
    {
        faceSeconds = seconds;
        if (Visible && WindowState != FormWindowState.Minimized && _view.Face != FaceState.Fault)
        {
            Invalidate(FaceArea(_scale));
            RefreshDialogFaces();
        }
    }

    private void RefreshDialogFaces()
    {
        foreach (var window in OwnedForms)
            if (window is SettingsDialog dialog) dialog.Invalidate(FaceArea(dialog.DeviceDpi / 96f));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        var c = _palette;
        var f = _fonts;
        var l = _layout;
        var prefs = _view.Options.Preferences;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(c.Soft);

        float D(float x) => x * _scale;
        RectangleF Pixels(RectangleF r) => new(D(r.X),D(r.Y),D(r.Width),D(r.Height));
        DrawFace(g, _scale);
        if (FaceArea(_scale).Contains(e.ClipRectangle)) return;

        void Panel(RectangleF rect, float radius, Color fill, Color? edge = null, float edgeWidth = 1)
        {
            using var shape = new GraphicsPath();
            shape.AddRoundedRectangle(Pixels(rect),new SizeF(D(radius*2),D(radius*2)));
            using var brush = new SolidBrush(fill);
            g.FillPath(brush,shape);
            if (edge is { } stroke)
            {
                using var pen = new Pen(stroke,Math.Max(1,D(edgeWidth)));
                g.DrawPath(pen,shape);
            }
        }
        void Dot(float x,float y,float radius,Color color)
        {
            using var brush = new SolidBrush(color);
            g.FillEllipse(brush,D(x-radius),D(y-radius),D(2*radius),D(2*radius));
        }
        void Line(float x,float y,float x2,float y2,Color color,float width=1)
        {
            using var pen = new Pen(color,D(width)) { StartCap=LineCap.Round, EndCap=LineCap.Round };
            g.DrawLine(pen,D(x),D(y),D(x2),D(y2));
        }
        void Label(string text,RectangleF rect,Font font,Color color,TextFormatFlags align=TextFormatFlags.Left)
        {
            FontSet.DrawLabel(g,text,ScaledFont(font),Pixels(rect),color,align);
        }
        void Center(string text, RectangleF rect, Font font, Color color) =>
            Label(text,rect,font,color,TextFormatFlags.HorizontalCenter);
        void Rule(float y) => Line(ContentLeft,y,ContentRight,y,c.Stroke);
        void Card(RectangleF r) => Panel(r,11,c.Paper,c.Stroke);
        void Arrow(float x,float y)
        {
            Line(x-3,y-1,x,y+2,c.Dim);
            Line(x,y+2,x+3,y-1,c.Dim);
        }
        void ThemeIcon(AppTheme theme, float x, float y)
        {
            using var pen = new Pen(c.Dim,D(1.3f)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            if (theme == AppTheme.System)
            {
                using var monitor = new GraphicsPath();
                monitor.AddRoundedRectangle(Pixels(new(x-7.5f,y-5.75f,15,10)),new SizeF(D(3),D(3)));
                g.DrawPath(pen,monitor);
                Line(x,y+4.5f,x,y+7,c.Dim,1.3f);
                Line(x-3,y+7,x+3,y+7,c.Dim,1.3f);
            }
            else if (theme == AppTheme.Light)
            {
                g.DrawEllipse(pen,Pixels(new(x-3.65f,y-3.65f,7.3f,7.3f)));
                for (int i=0;i<8;i++)
                {
                    float a=i*MathF.PI/4, dx=MathF.Cos(a), dy=MathF.Sin(a);
                    Line(x+dx*6,y+dy*6,x+dx*7.6f,y+dy*7.6f,c.Dim,1.3f);
                }
            }
            else
            {
                using var moon = new GraphicsPath();
                moon.AddArc(Pixels(new(x-6.5f,y-6.5f,13,13)), 14, 242);
                moon.AddBezier(D(x-1.6f),D(y-6.3f),D(x-3),D(y-.7f),D(x+1),D(y+3),D(x+6.3f),D(y+1.6f));
                moon.CloseFigure();
                g.DrawPath(pen,moon);
            }
        }
        void Row(string text,float y,Color? color=null) =>
            Label(text,new(ContentLeft,y-15,155,30),f.Body,color??c.Ink);
        bool Focus(Id id) => _hover == id || _focus == id;
        void Switch(Id id,string? text,bool on)
        {
            var r=l.Rect(id);
            if (text != null) Row(text,r.Y+r.Height/2);
            var color = on ? c.SwitchOn : c.Dim;
            if (Focus(id)) color=Palette.Blend(color,c.Ink,.14f);
            Panel(r,9.5f,color);
            Dot(on?r.Right-9.5f:r.X+9.5f,r.Y+9.5f,6.5f,Color.White);
        }
        void Key(Id id,string? text,string key)
        {
            var r=l.Rect(id);
            float y=r.Y+r.Height/2;
            if (text != null)
                Label(text,new(ContentLeft,r.Y,r.X-ContentLeft-4,r.Height),f.Body,c.Ink);
            Panel(r,6,c.Paper,Focus(id)?c.Dim:c.Stroke);
            using var pen=new Pen(c.Dim,D(1));
            bool mouse=id==Id.MouseControl;
            float x=r.X+14;
            if (mouse)
            {
                g.DrawRoundedRectangle(pen,Pixels(new(x-5,y-7,10,14)),new SizeF(D(10),D(10)));
                Line(x,y-4,x,y-2,c.Dim);
            }
            else
            {
                g.DrawRoundedRectangle(pen,Pixels(new(x-8,y-5.5f,16,11)),new SizeF(D(4),D(4)));
                for (int col=-2;col<=2;col++)
                    for (int row=0;row<2;row++) Dot(x+col*2.7f,y-2.5f+row*2.6f,.65f,c.Dim);
                Line(x-3,y+3,x+3,y+3,c.Dim);
            }
            float inset=mouse?24:27;
            float available=r.Width-inset-18;
            Label(key,new(r.X+inset,r.Y,available,r.Height),MeasureWidth(key,f.Key)>available?f.Micro:f.Key,c.Ink);
            Arrow(r.Right-10,y);
        }
        void Choice(Id id,string text,bool selected)
        {
            var r=l.Rect(id);
            Panel(r,6,selected?c.Wash:Focus(id)?c.Hover:c.Soft,
                selected?Palette.Blend(c.Paper,c.Accent,.35f):null);
            Center(text,r,f.Key,selected?c.Accent:c.Ink);
        }
        void GlowStyles()
        {
            var glow=_view.Options.Glow;
            var tint=Color.FromArgb(255,Color.FromArgb(glow.Rgb));
            Panel(RectangleF.Union(l.Rect(Id.TopPulse),l.Rect(Id.FullEdge)),7,c.TabBackground);
            void Segment(Id id,GlowStyle style)
            {
                var r=l.Rect(id);
                bool selected=glow.Style==style;
                var tile=RectangleF.Inflate(r,-2,-2);
                if (selected)
                {
                    var shadow=tile;
                    shadow.Offset(0,1);
                    Panel(shadow,5,Color.FromArgb(26,12,13,22));
                    Panel(tile,5,c.Paper);
                }
                else if (Focus(id)) Panel(tile,5,c.Hover);
                float x=r.X+r.Width/2, y=r.Y+r.Height/2;
                var ink=selected?tint:c.Dim;
                var screen=new RectangleF(x-11,y-7,22,14);
                bool top=style==GlowStyle.TopPulse;
                Panel(screen,3,Color.Transparent,top?Palette.Blend(c.Dim,c.Paper,.3f):ink,top?1:2);
                if (top)
                {
                    if (selected) Line(x-7,y-6,x+7,y-6,Palette.Alpha(ink,42),4);
                    Line(x-7,y-7,x+7,y-7,ink,2);
                }
            }
            Segment(Id.TopPulse,GlowStyle.TopPulse);
            Segment(Id.FullEdge,GlowStyle.FullEdge);
            var button=l.Rect(Id.GlowColor);
            if (Focus(Id.GlowColor)||_popup==PopupKind.GlowColors) Panel(button,6,c.Hover);
            Dot(button.X+13,button.Y+15,9,tint);
            Arrow(button.Right-8,button.Y+15);
        }
        void Duration(bool pause)
        {
            float y=pause?l.Sheet2.Bottom-23:169+IdleHeight/2;
            if (pause) Row(Tr("停顿结束本句","End sentence on pause"),y);
            else
            {
                Row(Tr("闲置停止听写","Stop when idle"),y-(IsChinese?9:15));
                Label(Tr("无人说话且无键鼠操作","No speech, keyboard"),new(ContentLeft,y+(IsChinese?1:-5),116,16),f.Micro,c.Dim);
                if (!IsChinese) Label("or mouse activity",new(ContentLeft,y+10,116,16),f.Micro,c.Dim);
            }
            int value=pause?prefs.SilenceSeconds:prefs.IdleMinutes;
            var ids=pause?PausePresetIds:IdlePresetIds;
            int[] presets=pause?[3,5,8]:[5,10,30];
            string unit=pause?Tr(" 秒"," s"):Tr(" 分钟"," min");
            for (int i=0;i<3;i++) Choice(ids[i],presets[i]+unit,presets[i]==value);
            var id=pause?Id.PauseEdit:Id.IdleEdit;
            bool custom=!presets.Contains(value);
            var r=l.Rect(id);
            Panel(r,6,custom?c.Wash:Focus(id)?c.Hover:c.Paper,custom?c.Accent:c.Keyline);
            Center(custom?value+unit:Tr("自定义","Custom"),new(r.X,r.Y,r.Width-12,r.Height),f.Key,custom?c.Accent:c.Ink);
            Arrow(r.Right-10,y);
        }
        void DurationPopup(DurationEditLayout edit)
        {
            Panel(edit.Stepper,6,c.Paper,c.Keyline);
            Center(edit.UnitText,edit.Unit,f.Key,c.Dim);
            foreach (var item in l.Entries)
            {
                var r=item.Bounds;
                float x=r.X+r.Width/2, y=r.Y+r.Height/2;
                if (item.Id==Id.CustomInput)
                {
                    Line(r.Left,y-7,r.Left,y+7,c.Stroke);
                    Line(r.Right,y-7,r.Right,y+7,c.Stroke);
                    continue;
                }
                if (Focus(item.Id)) Panel(RectangleF.Inflate(r,-2,-2),5,c.Hover);
                if (item.Id==Id.CustomApply)
                {
                    Line(x-5,y,x-2,y+3,c.Accent,1.8f);
                    Line(x-2,y+3,x+5,y-4,c.Accent,1.8f);
                }
                else if (item.Id==Id.CustomCancel)
                {
                    Line(x-4,y-4,x+4,y+4,c.Dim,1.5f);
                    Line(x-4,y+4,x+4,y-4,c.Dim,1.5f);
                }
                else
                {
                    Line(x-4,y,x+4,y,c.Ink,1.4f);
                    if (item.Id==Id.CustomMore) Line(x,y-4,x,y+4,c.Ink,1.4f);
                }
            }
        }
        void Gestures()
        {
            for (int i=0;i<3;i++)
            {
                var r=l.GestureColumns[i];
                float x=r.X+r.Width/2;
                bool inactive = i==2 && !CanHold;
                var color = inactive?c.Dim:c.Accent;
                if (i>0) Line(r.X,93,r.X,157,c.Stroke);
                using var p = new Pen(color,D(1.65f)){StartCap=LineCap.Round,EndCap=LineCap.Round};
                if (i==0)
                {
                    g.DrawEllipse(p,Pixels(new(x-8.5f,96,17,17)));
                    g.DrawEllipse(p,Pixels(new(x-4,100.5f,8,8)));
                }
                else if (i==1)
                {
                    g.DrawArc(p,D(x-7.5f),D(96.5f),D(15),D(15),-160,301);
                    Line(x-8,96,x-8,102,color,1.6f);
                    Line(x-8,102,x-2.5f,102,color,1.6f);
                }
                else for (int j=-2;j<=2;j++)
                {
                    float a=Math.Abs(j) switch {0=>9,1=>5,_=>1};
                    Line(x+j*4.5f,104-a,x+j*4.5f,104+a,color,1.6f);
                }
                Center(i switch {0=>Tr("轻按","Tap"),1=>Tr("连按两下","Double-tap"),
                    _=>MouseOnlyHold?Tr("按住鼠标键","Hold (mouse)"):Tr("按住","Hold")},
                    new(r.Left,119,r.Width,20),f.TabBold,inactive?c.Dim:c.Ink);
                Center(i switch {0=>Tr("开关听写","Toggle dictation"),1=>Tr("重说本句","Redo this sentence"),
                    _=>inactive?Tr("不支持按住","Hold unavailable"):Tr("停顿不结束","Ignore pauses")},
                    new(r.Left,140,r.Width,19),f.Micro,c.Dim);
            }
        }

        void History()
        {
            void Total(float x,TimeSpan amount,string title,Color dot)
            {
                Dot(x+3,69,3.5f,dot);
                Label(title,new(x+13,57,133,24),f.Small,c.Dim);
                string hours=((long)amount.TotalHours).ToString(), minutes=amount.Minutes.ToString("00");
                var size=hours.Length>4?f.TabBold:f.Amount;
                float cursor=x;
                void Part(string text,Font font,bool unit)
                {
                    float width=MeasureWidth(text,font);
                    Label(text,new(cursor,unit?87:80,width+2,30),font,unit?c.Dim:c.Ink);
                    cursor+=width+(unit?8:3);
                }
                Part(hours,size,false);
                Part(Tr("小时","h"),f.Unit,true);
                Part(minutes,size,false);
                Part(Tr("分钟","m"),f.Unit,true);
            }
            Total(28,_view.Usage.Active,Tr("累计开启","Total active"),c.ChartActive);
            Total(217,_view.Usage.Standby,Tr("累计待机","Total idle"),c.ChartRest);
            Line(194,61,194,106,c.Stroke);
            Rule(116);
            Label(Tr("今日轨迹","Today"),new(28,121,88,23),f.Small,c.Ink);
            Label(_hoverBand?.Label??Tr("上方开启 · 下方待机","Active above · Idle below"),
                new(115,121,243,23),f.Micro,c.Dim,TextFormatFlags.Right);
            var chart=l.Chart;
            float Y(bool active) => l.Plot.Top+(active?10:50);
            foreach (var active in new[]{true,false})
                Line(l.Plot.Left,Y(active),l.Plot.Right,Y(active),c.Stroke);
            ChartSpan? prior = null;
            foreach (var seg in chart.Spans)
            {
                if (prior!=null && prior.End==seg.Start)
                    Line(seg.X1,Y(prior.Active),seg.X1,Y(seg.Active),c.ChartRest,1.25f);
                Line(seg.X1,Y(seg.Active),seg.X2,Y(seg.Active),seg.Active?c.ChartActive:c.ChartRest,2);
                prior=seg;
            }
            if (chart.HasLast)
            {
                var color=chart.LastActive?c.ChartActive:c.ChartRest;
                Dot(chart.LastEndX,Y(chart.LastActive),6.5f,Palette.Alpha(color,36));
                Dot(chart.LastEndX,Y(chart.LastActive),3.3f,color);
            }
            Label(FormatClock(chart.Start),new(28,213,52,24),f.Micro,c.Dim);
            foreach (var tick in chart.Marks)
                Center(tick.Label,new(tick.X-24,213,48,24),f.Micro,c.Dim);
            Label(Tr("现在","Now"),new(310,213,50,24),f.Micro,c.Dim,TextFormatFlags.Right);
        }

        bool general = _page == SettingsPage.General;
        Label("hooto",l.BrandText,f.Brand,c.Ink);
        Panel(l.Tabs,8,c.TabBackground);
        foreach (var id in new[]{Id.TabDictation,Id.TabGeneral})
        {
            bool active=(id==Id.TabGeneral)==general;
            var rect=l.Rect(id);
            if (active)
            {
                Panel(new(rect.X-1,rect.Y+.5f,rect.Width+2,rect.Height+1),7,Color.FromArgb(17,12,13,22));
                Panel(rect,6,c.Paper);
            }
            Center(id==Id.TabGeneral?Tr("常规","General"):Tr("听写","Dictation"),rect,
                active?f.TabBold:f.Tab,active||Focus(id)?c.Ink:c.Dim);
        }
        if (Focus(Id.Close)) Panel(l.Rect(Id.Close),6,c.Wash);
        if (Focus(Id.Minimize)) Panel(l.Rect(Id.Minimize),6,c.Hover);
        Line(328,23,336,23,c.Dim);
        Line(359,19,367,27,c.Dim); Line(367,19,359,27,c.Dim);
        if (!general)
        {
            Card(l.Sheet1); Card(l.Sheet2); Card(l.Sheet3);
            Key(Id.ControlKey,Tr("hooto 控制键","hooto control key"),_view.ControlKey);
            Key(Id.MouseControl,null,MouseCaption);
            Gestures();
            Rule(169);
            Duration(false);
            Key(Id.DictationKey,Tr("输入法听写键","Dictation app shortcut"),_view.DictationKey);
            float top=l.Sheet2.Top+46;
            Rule(top);
            Label(Tr("允许手动结束本句","End a sentence manually"),new(ContentLeft,top+8,296,22),f.Body,c.Ink);
            Label(Tr("按一下改为手动，再按结束","Tap the shortcut to keep this sentence open."),
                new(ContentLeft,top+31,296,18),f.Small,c.Dim);
            if (!IsChinese)
                Label("Tap again to end it.",new(ContentLeft,top+48,296,18),f.Small,c.Dim);
            Switch(Id.ManualSwitch,null,prefs.AltTakeover);
            Rule(top+ManualHeight);
            Duration(true);
            Row(Tr("模式","Mode"),OutputTop+23);
            bool hex=_view.Options.Mode==Mode.Hex;
            Choice(Id.ModeUniversal,"Universal",!hex);
            Choice(Id.ModeHex,"Hex",hex);
            Rule(OutputTop+46);
            Row("YOLO",OutputTop+69);
            Label(hex?Tr("由 Hex 管理","Managed by Hex"):Tr("自动回车","Press Enter automatically"),
                new(110,OutputTop+54,hex?253:210,30),f.Small,c.Dim,TextFormatFlags.Right);
            if (!hex) Switch(Id.YoloSwitch,null,prefs.Yolo);
        }
        else
        {
            Card(l.HistorySheet);
            History();
            Card(l.SettingsSheet);
            Switch(Id.SoundSwitch,Tr("提示音","Sound effects"),prefs.Sounds);
            Rule(300.5f); Rule(337.5f+GlowExtraHeight); Rule(374.5f+GlowExtraHeight);
            Switch(Id.GlowSwitch,Tr("听写光效","Listening glow"),_view.Options.Glow.Enabled);
            GlowStyles();
            Switch(Id.StartupSwitch,Tr("随 Windows 启动","Launch with Windows"),_view.Startup);
            Switch(Id.AutoListenSwitch,Tr("启动即听写","Listen on launch"),_view.Options.AutoListen);
            Card(l.UpdatesSheet);
            float updateY=l.UpdatesSheet.Top+24;
            Row(Tr("自动更新","Auto-update"),updateY,c.Dim);
            Panel(new(330,updateY-9.5f,33,19),9.5f,Palette.Blend(c.Paper,c.Dim,.35f));
            Dot(339.5f,updateY,6.5f,Color.White);
        }
        Line(0,FooterTop,WindowWidth,FooterTop,c.Stroke);
        var lang=l.Rect(Id.FooterLanguage);
        float footerY=lang.Y+15;
        if (Focus(Id.FooterLanguage) || _popup == PopupKind.Language) Panel(lang,6,c.Hover);
        using (var pen=new Pen(c.Dim,D(1.1f)))
        {
            g.DrawEllipse(pen,Pixels(new(23,footerY-6,12,12)));
            g.DrawEllipse(pen,Pixels(new(26,footerY-6,6,12)));
        }
        Line(23,footerY,35,footerY,c.Dim);
        Label(Tr("简体中文","English"),new(43,lang.Y,lang.Width-40,30),f.Footer,c.Ink);
        Arrow(lang.Right-12,footerY);
        var theme=l.Rect(Id.FooterTheme);
        if (Focus(Id.FooterTheme) || _popup == PopupKind.Theme) Panel(theme,6,c.Hover);
        ThemeIcon(_view.Options.Theme,theme.X+14,footerY);
        Arrow(theme.Right-10,footerY);
        Center(VersionText,l.Rect(Id.FooterVersion),f.Small,Focus(Id.FooterVersion)?c.Accent:c.Dim);
        if (l.DurationEdit==null && _focus!=Id.None && l.Rects.TryGetValue(_focus,out var target))
            Panel(RectangleF.Inflate(target,2,2),6,Color.Transparent,c.Accent);
        if (l.Popup is { } popup)
        {
            for (int i=8;i>=1;i--)
            {
                var shadow = RectangleF.Inflate(popup,i,i*.8f);
                shadow.Offset(0,3);
                Panel(shadow,9+i,Color.FromArgb((c.Dark?3:1)*(10-i),12,13,22));
            }
            Panel(popup,9,c.Paper,c.Keyline);
            if (l.DurationEdit is { } edit) { DurationPopup(edit); return; }
            if (_popup == PopupKind.GlowColors)
            {
                float x=l.Rect(Id.GlowColor).X+13;
                PointF[] arrow=[new(D(x-5),D(popup.Top)),new(D(x),D(popup.Top-5)),new(D(x+5),D(popup.Top))];
                using var brush=new SolidBrush(c.Paper);
                using var outline=new Pen(c.Keyline,D(1));
                g.FillPolygon(brush,arrow);
                g.DrawLines(outline,arrow);
                Line(x-4,popup.Top,x+4,popup.Top,c.Paper,1.5f);
                PaintPicker(g);
                return;
            }
            bool ctrl=_popup==PopupKind.Control;
            string key=ctrl?Tr("右 Ctrl","Right Ctrl"):Tr("右 Alt","Right Alt");
            bool standard=key==(ctrl?_view.ControlKey:_view.DictationKey);
            foreach (var item in l.Entries)
            {
                var r=item.Bounds;
                if (Focus(item.Id)) Panel(r,5,c.Soft);
                var (text,chosen)=item.Id switch
                {
                    Id.ThemeLight=>(Tr("浅色","Light"),_view.Options.Theme==AppTheme.Light),
                    Id.ThemeDark=>(Tr("深色","Dark"),_view.Options.Theme==AppTheme.Dark),
                    Id.ThemeSystem=>(Tr("跟随系统","Use system"),_view.Options.Theme==AppTheme.System),
                    Id.LanguageChinese=>("简体中文",IsChinese),
                    Id.LanguageEnglish=>("English",!IsChinese),
                    Id.MouseNone=>(MouseLabel(MouseKey.None),_view.Options.MouseKey==MouseKey.None),
                    Id.MouseMiddle=>(MouseLabel(MouseKey.Middle),_view.Options.MouseKey==MouseKey.Middle),
                    Id.MouseX1=>(MouseLabel(MouseKey.X1),_view.Options.MouseKey==MouseKey.X1),
                    Id.MouseX2=>(MouseLabel(MouseKey.X2),_view.Options.MouseKey==MouseKey.X2),
                    Id.ShortcutDefault=>(key,standard),
                    _=>(Tr("自定义…","Custom…"),!standard)
                };
                float inset = 10;
                if (_popup == PopupKind.Theme)
                {
                    ThemeIcon(item.Id switch { Id.ThemeLight=>AppTheme.Light, Id.ThemeDark=>AppTheme.Dark, _=>AppTheme.System },
                        r.X+17,r.Y+16);
                    inset = 35;
                }
                Label(text,new(r.X+inset,r.Y,r.Width-inset-25,r.Height),f.Menu,c.Ink);
                if (chosen)
                {
                    Line(r.Right-19,r.Y+16,r.Right-16,r.Y+19,c.Accent,1.55f);
                    Line(r.Right-16,r.Y+19,r.Right-10,r.Y+12,c.Accent,1.55f);
                }
            }
        }
    }
}
