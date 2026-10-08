using System.Globalization;

namespace GameCartridge.Core.Model;

/// <summary>
/// A release date with optional month/day precision: <c>YYYY</c>, <c>YYYY-MM</c> or <c>YYYY-MM-DD</c>.
/// </summary>
public readonly record struct ReleaseDate(int Year, int? Month, int? Day)
{
    public static bool TryParse(string? text, out ReleaseDate date)
    {
        date = default;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var parts = text.Trim().Split('-');
        if (parts.Length is < 1 or > 3)
            return false;

        if (!TryPart(parts[0], 4, 1950, 2200, out var year))
            return false;

        int? month = null, day = null;
        if (parts.Length >= 2)
        {
            if (!TryPart(parts[1], 2, 1, 12, out var m))
                return false;
            month = m;
        }

        if (parts.Length == 3)
        {
            if (!TryPart(parts[2], 2, 1, DateTime.DaysInMonth(year, month!.Value), out var d))
                return false;
            day = d;
        }

        date = new ReleaseDate(year, month, day);
        return true;
    }

    /// <summary>Formats as shown by the launcher, e.g. <c>SEP 06, 2023</c>.</summary>
    public string ToDisplayString()
    {
        if (Month is null)
            return Year.ToString(CultureInfo.InvariantCulture);

        var monthName = CultureInfo.InvariantCulture.DateTimeFormat
            .GetAbbreviatedMonthName(Month.Value)
            .ToUpperInvariant();

        return Day is null
            ? $"{monthName} {Year}"
            : $"{monthName} {Day:00}, {Year}";
    }

    public override string ToString() => Month is null
        ? $"{Year:0000}"
        : Day is null ? $"{Year:0000}-{Month:00}" : $"{Year:0000}-{Month:00}-{Day:00}";

    private static bool TryPart(string text, int length, int min, int max, out int value)
    {
        value = 0;
        return text.Length == length
               && text.All(char.IsAsciiDigit)
               && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value)
               && value >= min && value <= max;
    }
}
