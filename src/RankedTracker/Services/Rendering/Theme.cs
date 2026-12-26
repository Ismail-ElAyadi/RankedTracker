using RankedTracker.Models;
using SkiaSharp;

namespace RankedTracker.Services.Rendering;

internal static class Theme
{
    public static readonly SKColor Background = new(0x0B, 0x0E, 0x14);
    public static readonly SKColor Slot = new(0x17, 0x1C, 0x27);
    public static readonly SKColor Victory = new(0x3F, 0xA7, 0xFF);
    public static readonly SKColor Defeat = new(0xFF, 0x46, 0x55);
    public static readonly SKColor Remake = new(0x8A, 0x93, 0xA3);
    public static readonly SKColor Text = new(0xF4, 0xF6, 0xFA);
    public static readonly SKColor Muted = new(0xA9, 0xB3, 0xC4);
    public static readonly SKColor Gold = new(0xF2, 0xC1, 0x4E);
    public static readonly SKColor Ace = new(0xB1, 0x8C, 0xFF);
    public static readonly SKColor Gain = new(0x4A, 0xDE, 0x80);
    public static readonly SKColor Loss = new(0xFF, 0x6B, 0x6B);
    public static readonly SKColor Deaths = new(0xFF, 0x8A, 0x8A);
    public static readonly SKColor Neutral = new(0x2B, 0x32, 0x42);

    public static SKColor Accent(BannerOutcome outcome) => outcome switch
    {
        BannerOutcome.Victory => Victory,
        BannerOutcome.Defeat => Defeat,
        _ => Remake
    };
}
