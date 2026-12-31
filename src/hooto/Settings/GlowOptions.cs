namespace Hooto.Settings;

internal sealed record GlowPreset(string English, string Name, int Color);

internal enum GlowStyle { TopPulse, FullEdge }

internal sealed record GlowOptions(bool Enabled = true, int Selected = 0, int? RandomRgb = null,
    GlowStyle Style = GlowStyle.TopPulse)
{
    internal static readonly GlowPreset[] Presets = [
        new("Teal","松石青",0x00997E),
        new("Sky Blue","晴空蓝",0x008AD4),
        new("Violet","紫罗兰",0x9C5AE4),
        new("Berry Pink","莓果粉",0xCC4B82),
        new("Dune Gold","流沙金",0xC8961E),
    ];
    internal const int RandomSlot = 5;
    internal int Slot => Selected switch
    {
        >= 0 and < RandomSlot => Selected,
        RandomSlot when RandomRgb is >= 0 and <= 0xffffff => RandomSlot,
        _ => 0
    };
    internal int Rgb => Slot switch
    {
        RandomSlot => RandomRgb!.Value,
        _ => Presets[Slot].Color
    };
}
