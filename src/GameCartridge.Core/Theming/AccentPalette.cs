using System.Globalization;

namespace GameCartridge.Core.Theming;

public readonly record struct Rgb(byte R, byte G, byte B)
{
    public static bool TryParse(string? hex, out Rgb color)
    {
        color = default;
        if (hex is not { Length: 7 } || hex[0] != '#')
            return false;

        if (!int.TryParse(hex.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
            return false;

        color = new Rgb((byte)(value >> 16), (byte)(value >> 8), (byte)value);
        return true;
    }

    public string ToHex() => $"#{R:X2}{G:X2}{B:X2}";

    /// <summary>WCAG relative luminance.</summary>
    public double Luminance
    {
        get
        {
            static double Channel(byte c)
            {
                var v = c / 255.0;
                return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
            }

            return 0.2126 * Channel(R) + 0.7152 * Channel(G) + 0.0722 * Channel(B);
        }
    }

    public static double ContrastRatio(Rgb a, Rgb b)
    {
        var (light, dark) = a.Luminance >= b.Luminance ? (a.Luminance, b.Luminance) : (b.Luminance, a.Luminance);
        return (light + 0.05) / (dark + 0.05);
    }

    public Rgb Mix(Rgb other, double amount)
    {
        byte Lerp(byte from, byte to) => (byte)Math.Round(from + (to - from) * amount);
        return new Rgb(Lerp(R, other.R), Lerp(G, other.G), Lerp(B, other.B));
    }
}

/// <summary>
/// Turns a cartridge's <c>appearance.accentColor</c> into a launcher accent that stays readable on
/// the dark UI. Readability always wins over the cartridge's exact colour.
/// </summary>
public static class AccentPalette
{
    public static readonly Rgb Background = new(0x0D, 0x11, 0x18);
    public static readonly Rgb DefaultAccent = new(0x4E, 0xA1, 0xFF);
    private static readonly Rgb White = new(0xFF, 0xFF, 0xFF);

    /// <summary>Minimum contrast against the background for accent-coloured text (WCAG large text / UI).</summary>
    public const double MinimumContrast = 4.5;

    public static Rgb ResolveAccent(string? accentHex)
    {
        if (!Rgb.TryParse(accentHex, out var accent))
            return DefaultAccent;

        // Lighten towards white until readable; any colour reaches the target before pure white.
        for (var step = 0; step <= 20 && Rgb.ContrastRatio(accent, Background) < MinimumContrast; step++)
            accent = accent.Mix(White, 0.1);

        return accent;
    }

    /// <summary>Colour of the floppy body in the Cartridges tab: the raw accent (it carries no text).</summary>
    public static Rgb ResolveFloppyBody(string? accentHex, string? primaryHex) =>
        Rgb.TryParse(accentHex, out var accent) ? accent
        : Rgb.TryParse(primaryHex, out var primary) ? primary
        : new Rgb(0x2A, 0x31, 0x3D);

    /// <summary>Text colour to draw on top of <paramref name="fill"/>.</summary>
    public static Rgb ForegroundOn(Rgb fill) =>
        Rgb.ContrastRatio(fill, White) >= Rgb.ContrastRatio(fill, Background) ? White : Background;
}
