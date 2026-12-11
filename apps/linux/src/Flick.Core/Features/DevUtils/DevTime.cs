using System.Globalization;
using System.Text.RegularExpressions;

namespace Flick;

/// <summary>Unix timestamps and calendar dates (<c>devutils/time.rs</c>), on chrono's calendar range (years -262143 to 262142).</summary>
internal static partial class DevTime
{
    /// <summary>Values at or above this are milliseconds (year 5138 in seconds).</summary>
    private const long MsFrom = 100_000_000_000;

    private const int MinYear = -262_143;
    private const int MaxYear = 262_142;

    /// <summary>"YYYY-MM-DD HH:MM:SS UTC" for a value in seconds, or in milliseconds when 12 digits or more.</summary>
    public static string Utc(long n) => (Civil(Seconds(n), " ") ?? throw DevException.Time()) + " UTC";

    /// <summary>The same instant in <paramref name="zone"/> with its offset: "YYYY-MM-DD HH:MM:SS +05:30".</summary>
    public static string Local(long n, TimeZoneInfo zone)
    {
        var instant = Seconds(n);
        // DateTimeOffset covers years 1 to 9999; outside that the zone's standard offset is used.
        var offset = (long)(instant is >= -62_135_596_800 and <= 253_402_300_799
            ? zone.GetUtcOffset(DateTimeOffset.FromUnixTimeSeconds(instant))
            : zone.BaseUtcOffset).TotalSeconds;
        var text = Civil(instant + offset, " ") ?? throw DevException.Time();
        var sign = offset < 0 ? '-' : '+';
        return $"{text} {sign}{Two(Math.Abs(offset) / 3600)}:{Two(Math.Abs(offset) % 3600 / 60)}";
    }

    /// <summary><c>YYYY-MM-DD</c>, <c>YYYY-MM-DD HH:MM</c> or <c>YYYY-MM-DD HH:MM:SS</c> (also with <c>T</c>), read as UTC, to Unix seconds.</summary>
    public static long Unix(string text)
    {
        var match = DatePattern().Match(text.Trim());
        if (!match.Success
            || !TryNumber(match.Groups[1], out var year) || !TryNumber(match.Groups[2], out var month) || !TryNumber(match.Groups[3], out var day)
            || year is < MinYear or > MaxYear || month is < 1 or > 12 || day < 1 || day > DaysInMonth(year, month))
        {
            throw DevException.Time();
        }

        var hour = match.Groups[4].Success ? int.Parse(match.Groups[4].ValueSpan, CultureInfo.InvariantCulture) : 0;
        var minute = match.Groups[5].Success ? int.Parse(match.Groups[5].ValueSpan, CultureInfo.InvariantCulture) : 0;
        var second = match.Groups[6].Success ? int.Parse(match.Groups[6].ValueSpan, CultureInfo.InvariantCulture) : 0;
        if (hour >= 24 || minute >= 60 || second >= 60)
        {
            throw DevException.Time();
        }

        return (DaysFromCivil(year, month, day) * 86_400) + (hour * 3600) + (minute * 60) + second;
    }

    /// <summary>
    /// <c>YYYY-MM-DD</c>, then <c>HH:MM:SS</c> after <paramref name="separator"/>, for <paramref name="seconds"/> since the epoch; null
    /// outside chrono's range.
    /// </summary>
    public static string? Civil(long seconds, string separator)
    {
        var days = FloorDiv(seconds, 86_400);
        if (Math.Abs(days) >= 200_000_000)
        {
            return null;
        }

        var (year, month, day) = CivilFromDays(days);
        if (year is < MinYear or > MaxYear)
        {
            return null;
        }

        var clock = seconds - (days * 86_400);
        return $"{Year(year)}-{Two(month)}-{Two(day)}{separator}{Two(clock / 3600)}:{Two(clock % 3600 / 60)}:{Two(clock % 60)}";
    }

    /// <summary>Floor division, as Rust's <c>div_euclid</c> for a positive divisor.</summary>
    public static long FloorDiv(long a, long b) => a >= 0 ? a / b : -((-(a + 1)) / b) - 1;

    private static long Seconds(long n) => (n >= MsFrom || n <= -MsFrom) ? FloorDiv(n, 1000) : n;

    private static string Two(long value) => value.ToString("00", CultureInfo.InvariantCulture);

    /// <summary>chrono's <c>%Y</c>: four digits, with a sign outside 0..9999.</summary>
    private static string Year(long value)
    {
        var digits = Math.Abs(value).ToString("0000", CultureInfo.InvariantCulture);
        return value is >= 0 and <= 9999 ? digits : (value < 0 ? "-" : "+") + digits;
    }

    private static bool TryNumber(Group group, out int value) =>
        int.TryParse(group.ValueSpan, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);

    private static int DaysInMonth(long year, int month) => month switch
    {
        2 => (year % 4 == 0 && year % 100 != 0) || year % 400 == 0 ? 29 : 28,
        4 or 6 or 9 or 11 => 30,
        _ => 31,
    };

    // Howard Hinnant's days_from_civil and civil_from_days (proleptic Gregorian, day 0 = 1970-01-01).
    private static long DaysFromCivil(long year, long month, long day)
    {
        var y = month <= 2 ? year - 1 : year;
        var era = FloorDiv(y, 400);
        var yoe = y - (era * 400);
        var doy = ((((153 * (month > 2 ? month - 3 : month + 9)) + 2) / 5) + day) - 1;
        var doe = (yoe * 365) + (yoe / 4) - (yoe / 100) + doy;
        return (era * 146_097) + doe - 719_468;
    }

    private static (long Year, long Month, long Day) CivilFromDays(long days)
    {
        var z = days + 719_468;
        var era = FloorDiv(z, 146_097);
        var doe = z - (era * 146_097);
        var yoe = (doe - (doe / 1460) + (doe / 36_524) - (doe / 146_096)) / 365;
        var doy = doe - ((365 * yoe) + (yoe / 4) - (yoe / 100));
        var mp = ((5 * doy) + 2) / 153;
        var day = doy - (((153 * mp) + 2) / 5) + 1;
        var month = mp < 10 ? mp + 3 : mp - 9;
        var year = yoe + (era * 400) + (month <= 2 ? 1 : 0);
        return (year, month, day);
    }

    [GeneratedRegex(@"^([+-]?[0-9]+)-([0-9]{1,2})-([0-9]{1,2})(?:(?: +|T)([0-9]{1,2}):([0-9]{1,2})(?::([0-9]{1,2}))?)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex DatePattern();
}
