using System.Drawing;
using System.Drawing.Text;
using System.Windows.Forms;

namespace Hooto.Tray;

internal enum SettingsPage { Dictation, General }
internal enum DurationUnit { None, Pause, Idle }
internal enum PopupKind { None, Control, Mouse, Dictation, Language, Theme, GlowColors }
internal enum TooltipKind { None, Manual, Yolo, AutoUpdate, Hold, Theme, Control, Mouse, TopPulse, FullEdge, GlowRandom }

internal enum SettingsControl
{
    None,
    TabDictation,
    TabGeneral,
    Minimize,
    Close,
    ControlKey,
    MouseControl,
    MouseNone,
    MouseMiddle,
    MouseX1,
    MouseX2,
    DictationKey,
    HoldGesture,
    ManualSwitch,
    GlowSwitch,
    TopPulse,
    FullEdge,
    GlowColor,
    GlowTeal,
    GlowSky,
    GlowViolet,
    GlowBerry,
    GlowGold,
    GlowRandom,
    ModeUniversal,
    ModeHex,
    YoloSwitch,
    PausePreset3,
    PausePreset5,
    PausePreset8,
    PauseEdit,
    IdlePreset5,
    IdlePreset10,
    IdlePreset30,
    IdleEdit,
    CustomApply,
    CustomCancel,
    CustomInput,
    SoundSwitch,
    StartupSwitch,
    AutoListenSwitch,
    AutoUpdateRow,
    FooterLanguage,
    FooterTheme,
    ThemeLight,
    ThemeDark,
    ThemeSystem,
    FooterVersion,
    ShortcutDefault,
    ShortcutCustom,
    LanguageChinese,
    LanguageEnglish,
    Chart
}

internal readonly record struct HitRegion(SettingsControl Id, RectangleF Bounds, bool Enabled = true, bool HandCursor = true);
internal readonly record struct MenuEntry(SettingsControl Id, RectangleF Bounds);
internal sealed record DurationEditLayout(RectangleF Input, RectangleF Unit, RectangleF Apply, RectangleF Cancel, string UnitText);

internal sealed record ChartSpan(TimeSpan Start, TimeSpan End, bool Active, float X1, float X2);
internal sealed record ChartBand(float X1, float X2, bool Active, bool Offline, string Label, RectangleF Area);
internal sealed record AxisMark(float X, string Label);

internal sealed class ChartModel
{
    internal TimeSpan Start { get; init; }
    internal TimeSpan Now { get; init; }
    internal List<ChartSpan> Spans { get; init; } = [];
    internal List<ChartBand> Bands { get; init; } = [];
    internal List<AxisMark> Marks { get; init; } = [];
    internal bool HasLast { get; init; }
    internal bool LastActive { get; init; }
    internal float LastEndX { get; init; }
}

internal sealed class SettingsLayout
{
    internal float Scale { get; init; }
    internal RectangleF BrandFace { get; init; }
    internal RectangleF BrandText { get; init; }
    internal RectangleF Tabs { get; set; }
    internal RectangleF Sheet1 { get; init; }
    internal RectangleF Sheet2 { get; init; }
    internal RectangleF Sheet3 { get; init; }
    internal RectangleF HistorySheet { get; init; }
    internal RectangleF SettingsSheet { get; init; }
    internal RectangleF UpdatesSheet { get; init; }
    internal RectangleF Plot { get; init; }
    internal RectangleF[] GestureColumns { get; set; } = [];
    internal Dictionary<SettingsControl, RectangleF> Rects { get; } = [];
    internal List<HitRegion> Hits { get; } = [];
    internal List<SettingsControl> FocusOrder { get; } = [];
    internal RectangleF? Popup { get; set; }
    internal List<MenuEntry> Entries { get; } = [];
    internal DurationEditLayout? DurationEdit { get; set; }
    internal ChartModel Chart { get; set; } = new();
    internal Dictionary<TooltipKind, List<RectangleF>> TooltipAnchors { get; } = [];

    internal RectangleF Rect(SettingsControl control) => Rects[control];
}

internal sealed class Palette
{
    internal Color Paper { get; init; }
    internal Color Ink { get; init; }
    internal Color Soft { get; init; }
    internal Color Dim { get; init; }
    internal Color Stroke { get; init; }
    internal Color Keyline { get; init; }
    internal Color Accent { get; init; }
    internal Color Wash { get; init; }
    internal Color SwitchOn { get; init; }
    internal Color ChartRest { get; init; }
    internal Color ChartActive { get; init; }
    internal Color TabBackground { get; init; }
    internal Color Hover { get; init; }
    internal bool Dark { get; init; }

    internal static Palette For(bool dark)
    {
        return new Palette
        {
            Dark = dark,
            Paper = dark ? Color.FromArgb(0x25, 0x25, 0x28) : Color.FromArgb(0xFF, 0xFF, 0xFF),
            Ink = dark ? Color.FromArgb(0xF6, 0xF6, 0xF8) : Color.FromArgb(0x18, 0x18, 0x1C),
            Soft = dark ? Color.FromArgb(0x32, 0x32, 0x35) : Color.FromArgb(0xF5, 0xF5, 0xF6),
            Dim = dark ? Color.FromArgb(0xBC, 0xBC, 0xC3) : Color.FromArgb(0x65, 0x65, 0x6D),
            Stroke = dark ? Color.FromArgb(0x43, 0x43, 0x49) : Color.FromArgb(0xE6, 0xE6, 0xE8),
            Keyline = dark ? Color.FromArgb(0x55, 0x55, 0x5C) : Color.FromArgb(0xD2, 0xD2, 0xD6),
            Accent = dark ? Color.FromArgb(0xFF, 0x79, 0x82) : Color.FromArgb(0xCD, 0x24, 0x31),
            Wash = dark ? Color.FromArgb(0x46, 0x2D, 0x33) : Color.FromArgb(0xFF, 0xEF, 0xEF),
            SwitchOn = Color.FromArgb(0xDE, 0x30, 0x40),
            ChartRest = dark ? Color.FromArgb(0x9C, 0x9E, 0xA6) : Color.FromArgb(0x92, 0x96, 0x9F),
            ChartActive = dark ? Color.FromArgb(0xFF, 0x66, 0x75) : Color.FromArgb(0xE0, 0x2B, 0x3B),
            TabBackground = dark ? Color.FromArgb(0x3B, 0x3B, 0x40) : Color.FromArgb(0xE8, 0xE8, 0xEA),
            Hover = dark ? Color.FromArgb(0x3E, 0x3E, 0x44) : Color.FromArgb(0xEC, 0xEC, 0xEE)
        };
    }

    internal static Color Blend(Color from, Color to, float amount)
    {
        amount = Math.Clamp(amount, 0f, 1f);
        return Color.FromArgb(
            (int)MathF.Round(from.A + (to.A - from.A) * amount),
            (int)MathF.Round(from.R + (to.R - from.R) * amount),
            (int)MathF.Round(from.G + (to.G - from.G) * amount),
            (int)MathF.Round(from.B + (to.B - from.B) * amount));
    }

    internal static Color Alpha(Color color, int alpha) => Color.FromArgb(alpha, color.R, color.G, color.B);
}

internal sealed class FontSet : IDisposable
{
    private static readonly Lazy<string> TextFamily = new(() => FindFamily(
        "Microsoft YaHei UI", "Segoe UI Variable Text", "Segoe UI", "Microsoft Sans Serif"));

    private static readonly Lazy<string> DisplayFamily = new(() => FindFamily(
        "Segoe UI Variable Display", "Segoe UI Variable Text", "Segoe UI", "Microsoft YaHei UI"));

    private readonly List<Font> fonts = [];

    internal Font Body { get; }
    internal Font Small { get; }
    internal Font Micro { get; }
    internal Font Brand { get; }
    internal Font Tab { get; }
    internal Font TabBold { get; }
    internal Font Key { get; }
    internal Font Amount { get; }
    internal Font Unit { get; }
    internal Font Tooltip { get; }
    internal Font Footer { get; }
    internal Font Menu { get; }
    internal Font MenuBold { get; }

    internal static void DrawLabel(Graphics g, string text, Font font, RectangleF bounds, Color color,
        TextFormatFlags align = TextFormatFlags.Left)
    {
        using var format = new StringFormat(StringFormat.GenericTypographic)
        {
            Alignment = align == TextFormatFlags.Right ? StringAlignment.Far :
                align == TextFormatFlags.HorizontalCenter ? StringAlignment.Center : StringAlignment.Near,
            LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoWrap,
            Trimming = StringTrimming.EllipsisCharacter
        };
        using var brush = new SolidBrush(color);
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.DrawString(text, font, brush, bounds, format);
    }

    internal FontSet(bool english = false)
    {
        string family = english ? "Segoe UI" : TextFamily.Value;
        Body = Make(family, 13f, FontStyle.Regular);
        Small = Make(family, 12f, FontStyle.Regular);
        Micro = Make(family, english ? 12f : 11f, FontStyle.Regular);
        Brand = Make(DisplayFamily.Value, 17f, FontStyle.Bold);
        Tab = Make(family, 12f, FontStyle.Regular);
        TabBold = Make(family, 12f, FontStyle.Bold);
        Key = Make(family, 12f, FontStyle.Regular);
        Amount = Make(TextFamily.Value, 22f, FontStyle.Bold);
        Unit = Make(family, 12f, FontStyle.Regular);
        Tooltip = Make(family, 12f, FontStyle.Regular);
        Footer = Make(family, 13f, FontStyle.Regular);
        Menu = Make(family, 12.5f, FontStyle.Regular);
        MenuBold = Make(family, 12.5f, FontStyle.Bold);
    }

    public void Dispose()
    {
        foreach (Font font in fonts) font.Dispose();
        fonts.Clear();
    }

    private Font Make(string family, float size, FontStyle style)
    {
        var font = new Font(family, size, style, GraphicsUnit.Pixel);
        fonts.Add(font);
        return font;
    }

    private static string FindFamily(params string[] names)
    {
        var installed = FontFamily.Families.Select(family => family.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (string name in names)
        {
            if (installed.Contains(name)) return name;
        }
        return SystemFonts.MessageBoxFont?.FontFamily.Name ?? "Microsoft Sans Serif";
    }
}

internal sealed partial class SettingsWindow
{
    private const float WindowWidth = 388f;
    private float WindowHeight => FooterTop + 41f;
    private const float SheetLeft = 12f;
    private const float SheetWidth = 364f;
    private const float ContentLeft = 25f;
    private const float ContentRight = 363f;
    private float IdleHeight => IsChinese ? 56f : 65f;
    private float ManualHeight => IsChinese ? 62f : 72f;
    private float SentenceTop => 179f + IdleHeight;
    private float OutputTop => SentenceTop + 102f + ManualHeight;
    private const float GlowExtraHeight = 11f;
    private float FooterTop => _page == SettingsPage.General ? 486f + GlowExtraHeight : OutputTop + 104f;

    private static readonly SettingsControl[] PausePresetIds =
        [SettingsControl.PausePreset3, SettingsControl.PausePreset5, SettingsControl.PausePreset8];

    private static readonly SettingsControl[] IdlePresetIds =
        [SettingsControl.IdlePreset5, SettingsControl.IdlePreset10, SettingsControl.IdlePreset30];

    private void RebuildLayout()
    {
        var layout = new SettingsLayout
        {
            Scale = _scale,
            BrandFace = new RectangleF(14f, 13.5f, 19f, 19f),
            BrandText = new RectangleF(40f, 1f, 76f, 44f),
            Tabs = new RectangleF(148f, 8f, 106f, 30f),
            Sheet1 = new RectangleF(SheetLeft, 45f, SheetWidth, 124f + IdleHeight),
            Sheet2 = new RectangleF(SheetLeft, SentenceTop, SheetWidth, 92f + ManualHeight),
            Sheet3 = new RectangleF(SheetLeft, OutputTop, SheetWidth, 92f),
            HistorySheet = new RectangleF(SheetLeft, 45f, SheetWidth, 209f),
            SettingsSheet = new RectangleF(SheetLeft, 263f, SheetWidth, 149f + GlowExtraHeight),
            UpdatesSheet = new RectangleF(SheetLeft, 422f + GlowExtraHeight, SheetWidth, 48f),
            Plot = new RectangleF(28f, 148f, 332f, 76f)
        };

        layout.Rects[SettingsControl.TabDictation] = new RectangleF(151f, 11f, 49f, 24f);
        layout.Rects[SettingsControl.TabGeneral] = new RectangleF(201f, 11f, 49f, 24f);
        if (!IsChinese)
        {
            layout.Tabs = new RectangleF(116f, 8f, 162f, 30f);
            layout.Rects[SettingsControl.TabDictation] = new RectangleF(119f, 11f, 80f, 24f);
            layout.Rects[SettingsControl.TabGeneral] = new RectangleF(200f, 11f, 75f, 24f);
        }
        layout.Rects[SettingsControl.Minimize] = new RectangleF(318f, 9f, 28f, 28f);
        layout.Rects[SettingsControl.Close] = new RectangleF(349f, 9f, 28f, 28f);

        AddHit(layout, SettingsControl.TabDictation);
        AddHit(layout, SettingsControl.TabGeneral);
        AddHit(layout, SettingsControl.Minimize);
        AddHit(layout, SettingsControl.Close);
        layout.FocusOrder.Add(SettingsControl.TabDictation);
        layout.FocusOrder.Add(SettingsControl.TabGeneral);

        if (_page == SettingsPage.Dictation) BuildDictationLayout(layout);
        else BuildGeneralLayout(layout);

        BuildFooterLayout(layout);
        BuildPopupLayout(layout);

        layout.FocusOrder.Add(SettingsControl.FooterLanguage);
        layout.FocusOrder.Add(SettingsControl.FooterTheme);
        layout.FocusOrder.Add(SettingsControl.FooterVersion);
        layout.FocusOrder.Add(SettingsControl.Minimize);
        layout.FocusOrder.Add(SettingsControl.Close);

        _layout = layout;
    }

    private void BuildDictationLayout(SettingsLayout layout)
    {
        const float mouseWidth = 90f;
        float mouseX = ContentRight - mouseWidth;
        float controlX = IsChinese ? 136f : 139f;
        float dictationWidth = KeyButtonWidth(FormatKey(_view.DictationKey));
        layout.Rects[SettingsControl.ControlKey] = new RectangleF(controlX, 53f, mouseX - controlX - 6f, 29f);
        layout.Rects[SettingsControl.MouseControl] = new RectangleF(mouseX, 53f, mouseWidth, 29f);
        layout.Rects[SettingsControl.DictationKey] = new RectangleF(ContentRight - dictationWidth, SentenceTop+8f, dictationWidth, 29f);

        float columnWidth = 338f / 3f;
        layout.GestureColumns =
        [
            new RectangleF(ContentLeft, 93f, columnWidth, 70f),
            new RectangleF(ContentLeft + columnWidth, 93f, columnWidth, 70f),
            new RectangleF(ContentLeft + columnWidth * 2f, 93f, columnWidth, 70f)
        ];
        layout.Rects[SettingsControl.HoldGesture] = layout.GestureColumns[2];

        float manualY = SentenceTop + 46f;
        layout.Rects[SettingsControl.ManualSwitch] = new RectangleF(330f, manualY + ManualHeight/2 - 9.5f, 33f, 19f);

        float universalWidth = MeasureWidth("Universal", _fonts.Key) + 14f;
        float hexWidth = MeasureWidth("Hex", _fonts.Key) + 14f;
        float modeLeft = ContentRight - (universalWidth + hexWidth + 4f);
        layout.Rects[SettingsControl.ModeUniversal] = new RectangleF(modeLeft, OutputTop + 10.5f, universalWidth, 25f);
        layout.Rects[SettingsControl.ModeHex] = new RectangleF(modeLeft + universalWidth + 4f, OutputTop + 10.5f, hexWidth, 25f);
        layout.Rects[SettingsControl.YoloSwitch] = new RectangleF(330f, OutputTop + 59.5f, 33f, 19f);

        AddHit(layout, SettingsControl.ControlKey);
        AddHit(layout, SettingsControl.MouseControl);
        AddHit(layout, SettingsControl.DictationKey);
        AddHit(layout, SettingsControl.ManualSwitch);
        AddHit(layout, SettingsControl.ModeUniversal);
        AddHit(layout, SettingsControl.ModeHex);
        if (_view.Options.Mode == Core.Mode.Universal) AddHit(layout, SettingsControl.YoloSwitch);
        layout.Hits.Add(new HitRegion(SettingsControl.HoldGesture, layout.GestureColumns[2], Enabled: false, HandCursor: false));

        layout.FocusOrder.Add(SettingsControl.ControlKey);
        layout.FocusOrder.Add(SettingsControl.MouseControl);
        BuildDurationLayout(layout, 169f + IdleHeight/2, DurationUnit.Idle, IdlePresetIds, SettingsControl.IdleEdit);
        layout.FocusOrder.Add(SettingsControl.DictationKey);
        layout.FocusOrder.Add(SettingsControl.ManualSwitch);
        BuildDurationLayout(layout, layout.Sheet2.Bottom-23f, DurationUnit.Pause, PausePresetIds, SettingsControl.PauseEdit);
        layout.FocusOrder.Add(SettingsControl.ModeUniversal);
        layout.FocusOrder.Add(SettingsControl.ModeHex);
        if (_view.Options.Mode == Core.Mode.Universal) layout.FocusOrder.Add(SettingsControl.YoloSwitch);

        AddTooltipAnchor(layout, TooltipKind.Manual, new RectangleF(ContentLeft, manualY, 338f, ManualHeight));
        if (_view.Options.Mode == Core.Mode.Universal)
            AddTooltipAnchor(layout, TooltipKind.Yolo, new RectangleF(ContentLeft, OutputTop + 46f, 338f, 46f));
        AddTooltipAnchor(layout, TooltipKind.Hold, layout.GestureColumns[2]);
        AddTooltipAnchor(layout, TooltipKind.Control, layout.Rect(SettingsControl.ControlKey));
        AddTooltipAnchor(layout, TooltipKind.Mouse, layout.Rect(SettingsControl.MouseControl));
    }

    private void BuildDurationLayout(
        SettingsLayout layout,
        float rowY,
        DurationUnit unit,
        SettingsControl[] presetIds,
        SettingsControl editId)
    {
        if (_editingUnit == unit)
        {
            string unitText = unit == DurationUnit.Pause ? (IsChinese ? "秒" : "s") : (IsChinese ? "分钟" : "min");
            float unitWidth = MeasureWidth(unitText, _fonts.Key);
            const float inputWidth = 58f;
            const float buttonWidth = 30f;
            float total = inputWidth + 4f + unitWidth + 6f + buttonWidth + 4f + buttonWidth;
            float left = ContentRight - total;
            float y = rowY - 14.5f;
            var input = new RectangleF(left, y, inputWidth, 29f);
            var unitRect = new RectangleF(input.Right + 4f, y, unitWidth + 2f, 29f);
            var apply = new RectangleF(unitRect.Right + 4f, y, buttonWidth, 29f);
            var cancel = new RectangleF(apply.Right + 4f, y, buttonWidth, 29f);
            layout.DurationEdit = new DurationEditLayout(input, unitRect, apply, cancel, unitText);
            layout.Rects[SettingsControl.CustomInput] = input;
            layout.Rects[SettingsControl.CustomApply] = apply;
            layout.Rects[SettingsControl.CustomCancel] = cancel;
            layout.Hits.Add(new HitRegion(SettingsControl.CustomInput, input, HandCursor: false));
            AddHit(layout, SettingsControl.CustomApply);
            AddHit(layout, SettingsControl.CustomCancel);
            layout.FocusOrder.Add(SettingsControl.CustomApply);
            layout.FocusOrder.Add(SettingsControl.CustomCancel);
            return;
        }

        float[] widths = unit == DurationUnit.Pause ? [34f,34f,34f] : [42f,47f,47f];
        float editWidth = IsChinese ? 65f : 68f;
        float totalWidth = widths.Sum() + editWidth + 4f * 3f;
        float x = ContentRight - totalWidth;
        float buttonY = rowY - 13.5f;
        for (int index = 0; index < presetIds.Length; index++)
        {
            layout.Rects[presetIds[index]] = new RectangleF(x, buttonY, widths[index], 27f);
            AddHit(layout, presetIds[index]);
            layout.FocusOrder.Add(presetIds[index]);
            x += widths[index] + 4f;
        }
        layout.Rects[editId] = new RectangleF(x, buttonY, editWidth, 27f);
        AddHit(layout, editId);
        layout.FocusOrder.Add(editId);
    }

    private void BuildGeneralLayout(SettingsLayout layout)
    {
        layout.Rects[SettingsControl.SoundSwitch] = new RectangleF(330f, 272.5f, 33f, 19f);
        const float glowY = 319f + GlowExtraHeight / 2;
        layout.Rects[SettingsControl.TopPulse] = new RectangleF(170, glowY - 15, 46, 30);
        layout.Rects[SettingsControl.FullEdge] = new RectangleF(216, glowY - 15, 47, 30);
        layout.Rects[SettingsControl.GlowColor] = new RectangleF(277, glowY - 15, 39, 30);
        layout.Rects[SettingsControl.GlowSwitch] = new RectangleF(330, glowY - 9.5f, 33, 19);
        AddTooltipAnchor(layout, TooltipKind.TopPulse, layout.Rect(SettingsControl.TopPulse));
        AddTooltipAnchor(layout, TooltipKind.FullEdge, layout.Rect(SettingsControl.FullEdge));
        layout.Rects[SettingsControl.StartupSwitch] = new RectangleF(330f, 346.5f + GlowExtraHeight, 33f, 19f);
        layout.Rects[SettingsControl.AutoListenSwitch] = new RectangleF(330f, 383.5f + GlowExtraHeight, 33f, 19f);
        layout.Rects[SettingsControl.AutoUpdateRow] = new RectangleF(ContentLeft, layout.UpdatesSheet.Y, ContentRight - ContentLeft, 44f);

        foreach (var id in new[] { SettingsControl.SoundSwitch, SettingsControl.TopPulse, SettingsControl.FullEdge,
            SettingsControl.GlowColor, SettingsControl.GlowSwitch, SettingsControl.StartupSwitch, SettingsControl.AutoListenSwitch })
        {
            AddHit(layout, id);
            layout.FocusOrder.Add(id);
        }
        layout.Hits.Add(new HitRegion(SettingsControl.AutoUpdateRow, layout.Rects[SettingsControl.AutoUpdateRow], Enabled: false, HandCursor: false));
        AddTooltipAnchor(layout, TooltipKind.AutoUpdate, layout.Rects[SettingsControl.AutoUpdateRow]);

        layout.Chart = BuildChart(layout.Plot);
        layout.Hits.Add(new HitRegion(SettingsControl.Chart, layout.Plot, Enabled: false, HandCursor: false));
    }

    private void BuildFooterLayout(SettingsLayout layout)
    {
        string language = IsChinese ? "简体中文" : "English";
        float languageWidth = 8f + 15f + 7f + MeasureWidth(language, _fonts.Footer) + 8f + 10f + 8f;
        layout.Rects[SettingsControl.FooterLanguage] = new RectangleF(14f, FooterTop+5, languageWidth, 30f);

        var appearance = new RectangleF(20f + languageWidth, FooterTop+5, 44f, 30f);
        layout.Rects[SettingsControl.FooterTheme] = appearance;
        AddHit(layout, SettingsControl.FooterTheme);
        AddTooltipAnchor(layout, TooltipKind.Theme, appearance);

        string version = VersionText;
        float versionWidth = MeasureWidth(version, _fonts.Footer) + 16f;
        layout.Rects[SettingsControl.FooterVersion] = new RectangleF(374f - versionWidth, FooterTop+5, versionWidth, 30f);

        AddHit(layout, SettingsControl.FooterLanguage);
        AddHit(layout, SettingsControl.FooterVersion);
    }

    private void BuildPopupLayout(SettingsLayout layout)
    {
        if (_popup == PopupKind.None) return;
        if (_popup == PopupKind.GlowColors)
        {
            BuildColorPicker(layout);
            return;
        }
        SettingsControl[] entries;
        RectangleF menu;
        if (_popup is PopupKind.Language or PopupKind.Theme)
        {
            bool theme = _popup == PopupKind.Theme;
            var button = layout.Rect(theme ? SettingsControl.FooterTheme : SettingsControl.FooterLanguage);
            entries = theme
                ? [SettingsControl.ThemeLight, SettingsControl.ThemeDark, SettingsControl.ThemeSystem]
                : [SettingsControl.LanguageChinese, SettingsControl.LanguageEnglish];
            float height = 10f + 32f * entries.Length;
            menu = new RectangleF(button.X, FooterTop - 4f - height, theme ? 158f : 132f, height);
        }
        else if (_popup == PopupKind.Mouse)
        {
            var button = layout.Rect(SettingsControl.MouseControl);
            entries = [SettingsControl.MouseNone, SettingsControl.MouseMiddle, SettingsControl.MouseX1, SettingsControl.MouseX2];
            menu = new RectangleF(button.Right - 148f, button.Bottom + 4f, 148f, 10f + 32f * entries.Length);
        }
        else
        {
            bool control = _popup == PopupKind.Control;
            var button = layout.Rect(control ? SettingsControl.ControlKey : SettingsControl.DictationKey);
            entries = [SettingsControl.ShortcutDefault, SettingsControl.ShortcutCustom];
            menu = new RectangleF(button.Right - 143f, button.Bottom + 4f, 143f, 74f);
        }

        layout.Popup = menu;
        for (int i = 0; i < entries.Length; i++)
            layout.Entries.Add(new MenuEntry(entries[i], new RectangleF(menu.X + 5, menu.Y + 5 + i * 32, menu.Width - 10, 32)));
    }

    private float KeyButtonWidth(string text) =>
        Math.Clamp(MeasureWidth(text, _fonts.Key) + 40f, 100f, 185f);

    private float MeasureWidth(string text, Font font)
    {
        Font scaled = ScaledFont(font);
        Size size = TextRenderer.MeasureText(
            text,
            scaled,
            new Size(8000, 400),
            TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        return size.Width / _scale;
    }

    private static void AddHit(SettingsLayout layout, SettingsControl id) =>
        layout.Hits.Add(new HitRegion(id, layout.Rects[id]));

    private static void AddTooltipAnchor(SettingsLayout layout, TooltipKind kind, RectangleF rect)
    {
        if (!layout.TooltipAnchors.TryGetValue(kind, out List<RectangleF>? list))
        {
            list = [];
            layout.TooltipAnchors[kind] = list;
        }
        list.Add(rect);
    }

    private ChartModel BuildChart(RectangleF plot)
    {
        UsageView usage = _view.Usage;
        UsageSpan[] ordered = (usage.Today ?? [])
            .Where(item => item.End > item.Start)
            .OrderBy(item => item.Start)
            .ToArray();

        TimeSpan now = ordered.Length > 0
            ? ordered[^1].End.TimeOfDay
            : DateTime.Now.TimeOfDay;
        if (now <= TimeSpan.FromSeconds(1)) now = TimeSpan.FromMinutes(1);

        TimeSpan first = ordered.Length > 0 ? ordered[0].Start.TimeOfDay : TimeSpan.FromHours(8);
        double startHours = Math.Floor(first.TotalHours);
        TimeSpan start = TimeSpan.FromHours(Math.Clamp(startHours, 0d, Math.Max(0d, Math.Floor(now.TotalHours))));
        if (start >= now) start = TimeSpan.Zero;

        TimeSpan span = now - start;
        if (span <= TimeSpan.Zero) span = TimeSpan.FromSeconds(1);

        const float padLeft = 4f;
        const float padRight = 6f;
        float innerWidth = plot.Width - padLeft - padRight;
        float MapX(TimeSpan value)
        {
            double ratio = (value - start).TotalSeconds / span.TotalSeconds;
            return plot.Left + padLeft + innerWidth * (float)Math.Clamp(ratio, 0d, 1d);
        }

        List<ChartSpan> spans = [];
        foreach (UsageSpan item in ordered)
        {
            TimeSpan a = item.Start.TimeOfDay;
            TimeSpan b = item.End.Date > item.Start.Date ? TimeSpan.FromDays(1) : item.End.TimeOfDay;
            if (b <= start || a >= now) continue;
            if (a < start) a = start;
            if (b > now) b = now;
            if (b <= a) continue;
            spans.Add(new ChartSpan(a, b, item.Active, MapX(a), MapX(b)));
        }

        var bands = new List<ChartBand>();
        TimeSpan cursor = start;
        const float highY = 10f;
        const float lowY = 50f;
        for (int index = 0; index < spans.Count; index++)
        {
            ChartSpan item = spans[index];
            if (item.Start - cursor > TimeSpan.FromSeconds(15))
            {
                float gapStart = MapX(cursor);
                bands.Add(new ChartBand(gapStart, item.X1, false, true,
                    $"{FormatClock(cursor)} – {FormatClock(item.Start)}  {Tr("未运行", "Offline")}",
                    new RectangleF(gapStart, plot.Top + highY - 6f, Math.Max(3f, item.X1 - gapStart), lowY - highY + 12f)));
            }
            bool current = index == spans.Count - 1 && now - item.End <= TimeSpan.FromSeconds(2);
            string state = item.Active ? Tr("开启", "Active") : Tr("待机", "Idle");
            string label = $"{FormatClock(item.Start)} – {(current ? Tr("现在", "Now") : FormatClock(item.End))}  {state}";
            float y = plot.Top + (item.Active ? highY : lowY);
            bands.Add(new ChartBand(item.X1, item.X2, item.Active, false, label,
                new RectangleF(item.X1, y - 7f, Math.Max(3f, item.X2 - item.X1), 14f)));
            if (item.End > cursor) cursor = item.End;
        }
        if (spans.Count > 0 && now - cursor > TimeSpan.FromSeconds(15))
        {
            float gapStart = MapX(cursor);
            float gapEnd = MapX(now);
            bands.Add(new ChartBand(gapStart, gapEnd, false, true,
                $"{FormatClock(cursor)} – {FormatClock(now)}  {Tr("未运行", "Offline")}",
                new RectangleF(gapStart, plot.Top + lowY - 7f, Math.Max(3f, gapEnd - gapStart), 14f)));
        }

        List<AxisMark> marks = BuildAxisMarks(start, now, MapX, innerWidth);
        ChartSpan? last = spans.Count > 0 ? spans[^1] : null;
        return new ChartModel
        {
            Start = start,
            Now = now,
            Spans = spans,
            Bands = bands,
            Marks = marks,
            HasLast = last is not null,
            LastActive = last?.Active ?? false,
            LastEndX = last?.X2 ?? MapX(now)
        };
    }

    private List<AxisMark> BuildAxisMarks(TimeSpan start, TimeSpan now, Func<TimeSpan, float> mapX, float plotWidth)
    {
        var result = new List<AxisMark>();
        TimeSpan span = now - start;
        double[] candidateSteps =
        [
            TimeSpan.FromHours(4).TotalSeconds,
            TimeSpan.FromHours(3).TotalSeconds,
            TimeSpan.FromHours(2).TotalSeconds,
            TimeSpan.FromHours(1).TotalSeconds,
            TimeSpan.FromMinutes(30).TotalSeconds,
            TimeSpan.FromMinutes(15).TotalSeconds,
            TimeSpan.FromMinutes(5).TotalSeconds
        ];

        float step = 0f;
        foreach (double candidate in candidateSteps.Reverse())
        {
            if (TimeSpan.FromSeconds(candidate) >= span) continue;
            float spacing = plotWidth * (float)(candidate / span.TotalSeconds);
            if (spacing >= 56f)
            {
                step = (float)candidate;
                break;
            }
        }
        if (step <= 0f) return result;

        float startX = mapX(start);
        float endX = mapX(now);
        float startHalf = Math.Max(14f, MeasureWidth(FormatClock(start), _fonts.Micro) / 2f);
        float endHalf = Math.Max(14f, MeasureWidth(FormatClock(now), _fonts.Micro) / 2f);
        float baseSeconds = (float)start.TotalSeconds;
        float firstMark = (float)Math.Ceiling(baseSeconds / step) * step;
        for (float t = firstMark; t < now.TotalSeconds - step * 0.12f; t += step)
        {
            TimeSpan mark = TimeSpan.FromSeconds(t);
            float x = mapX(mark);
            string label = FormatClock(mark);
            float half = Math.Max(14f, MeasureWidth(label, _fonts.Micro) / 2f);
            if (x - half <= startX + startHalf + 6f) continue;
            if (x + half >= endX - endHalf - 6f) continue;
            bool overlaps = result.Any(existing =>
            {
                float existingHalf = Math.Max(14f, MeasureWidth(existing.Label, _fonts.Micro) / 2f);
                return Math.Abs(existing.X - x) < existingHalf + half + 8f;
            });
            if (!overlaps) result.Add(new AxisMark(x, label));
        }
        return result;
    }

    private static string FormatClock(TimeSpan value)
    {
        int hours = ((int)Math.Floor(value.TotalHours) % 24 + 24) % 24;
        int minutes = (int)Math.Floor(value.TotalMinutes) % 60;
        return $"{hours:00}:{minutes:00}";
    }
}
