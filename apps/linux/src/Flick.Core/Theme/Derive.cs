using System.Globalization;

namespace Flick.Theme;

/// <summary>A theme as authored: a handful of colours (<c>#rrggbb</c> or <c>oklch(...)</c>); the rest is derived.</summary>
internal sealed record Seed(
    string Id,
    string Name,
    string Source,
    string Bg,
    string Panel,
    string Text,
    string Muted,
    string Accent,
    string? Sel = null,
    string? Line = null,
    string? Surface = null,
    string? Upstream = null);

/// <summary>The thirteen roles the UI paints with, as lowercase <c>#rrggbb</c>.</summary>
internal sealed record Roles(
    string Bg,
    string Panel,
    string Surface,
    string Line,
    string Text,
    string Muted,
    string Accent,
    string AccentText,
    string OnAccent,
    string Sel,
    string Ok,
    string Warn,
    string Err);

/// <summary>Contrast ratios of the final roles.</summary>
internal sealed record Ratios(double Text, double Muted, double AccentText, double OnAccent, double SelText, double MutedBg, double MutedSel);

/// <summary>A resolved theme: whether it is dark, its roles, their contrast ratios and one line per colour that was lifted.</summary>
internal sealed record Resolved(bool Dark, Roles Roles, Ratios Ratios, IReadOnlyList<string> Adjusted);

/// <summary>Role derivation: a <see cref="Seed"/> becomes the roles the UI paints with, every text role contrast-checked. Port of <c>theme/derive.rs</c>.</summary>
internal static class Derive
{
    /// <summary>Least contrast ratio a selected-row colour needs against the panel to be visible; a seed sel below it is derived instead.</summary>
    public const double MinSelContrast = 1.1;

    private const double Target = 4.5;

    private static readonly Rgb[] DarkStatus = [new(0x4c, 0xc3, 0x8a), new(0xea, 0xb8, 0x5c), new(0xf6, 0xad, 0xa6)];
    private static readonly Rgb[] LightStatus = [new(0x16, 0x58, 0x3b), new(0x6c, 0x46, 0x00), new(0x8c, 0x2c, 0x22)];

    /// <summary>
    /// Derives every role from <paramref name="seed"/>, lifting text colours to 4.5:1. Null with <paramref name="error"/> set (a bad
    /// colour field, or "text 4.48 on bg" for the first role no colours can make readable) when the seed cannot resolve.
    /// </summary>
    public static Resolved? Resolve(Seed seed, out string? error)
    {
        error = null;
        if (Field("bg", seed.Bg, ref error) is not { } bg
            || Field("panel", seed.Panel, ref error) is not { } panel
            || Field("accent", seed.Accent, ref error) is not { } accent
            || Field("text", seed.Text, ref error) is not { } textSeed
            || OptionalField("sel", seed.Sel, ref error) is not { } givenSel
            || Field("muted", seed.Muted, ref error) is not { } mutedSeed
            || OptionalField("line", seed.Line, ref error) is not { } givenLine
            || OptionalField("surface", seed.Surface, ref error) is not { } givenSurface)
        {
            return null;
        }

        var dark = Colors.Luminance(panel) < 0.5;
        var adjusted = new List<string>();
        var text = Lifted("text", textSeed, [panel, bg], adjusted);

        // A seed sel too close to the panel would hide the selected row, so it counts as absent.
        var given = givenSel.Value is { } g && Colors.Ratio(g, panel) >= MinSelContrast ? g : (Rgb?)null;
        var sel = given ?? Colors.Mix(panel, accent, dark ? 0.22 : 0.16);
        for (var i = 0; i < 20 && Colors.Ratio(text, sel) < Target; i++)
        {
            sel = Colors.Mix(sel, panel, 0.15);
        }

        if (Colors.Ratio(text, sel) < Target)
        {
            sel = panel;
        }

        if (Colors.Ratio(sel, panel) < MinSelContrast)
        {
            sel = VisibleSel(panel, text) ?? sel;
        }

        Rgb[] on = [panel, bg, sel];
        var muted = Lifted("muted", mutedSeed, on, adjusted);
        var accentText = Lifted("accent_text", accent, on, adjusted);
        var line = givenLine.Value ?? Colors.Mix(panel, text, 0.14);
        var surface = givenSurface.Value ?? Colors.Mix(panel, text, dark ? 0.04 : 0.07);

        // The first candidate with the best contrast on the accent wins; ties keep the earlier one.
        var onAccent = new[] { bg, panel, Rgb.White, new Rgb(0x11, 0x11, 0x11), Rgb.Black }
            .Aggregate(bg, (best, c) => Colors.Ratio(c, accent) > Colors.Ratio(best, accent) ? c : best);

        var status = (dark ? DarkStatus : LightStatus).Select(c => Colors.Lift(c, on, Target)).ToArray();
        var ratios = new Ratios(
            Colors.MinRatio(text, [panel, bg]),
            Colors.Ratio(muted, panel),
            Colors.Ratio(accentText, panel),
            Colors.Ratio(onAccent, accent),
            Colors.Ratio(text, sel),
            Colors.Ratio(muted, bg),
            Colors.Ratio(muted, sel));

        (string Role, double Value, string On)[] checks =
        [
            ("text", ratios.Text, "panel or bg"),
            ("muted", ratios.Muted, "panel"),
            ("accent_text", ratios.AccentText, "panel"),
            ("on_accent", ratios.OnAccent, "accent"),
            ("text", ratios.SelText, "sel"),
            ("muted", ratios.MutedBg, "bg"),
            ("muted", ratios.MutedSel, "sel"),
        ];
        foreach (var (role, value, onWhat) in checks)
        {
            if (value < Target)
            {
                error = string.Create(CultureInfo.InvariantCulture, $"{role} {value:F2} on {onWhat}");
                return null;
            }
        }

        var roles = new Roles(
            Colors.ToHex(bg),
            Colors.ToHex(panel),
            Colors.ToHex(surface),
            Colors.ToHex(line),
            Colors.ToHex(text),
            Colors.ToHex(muted),
            Colors.ToHex(accent),
            Colors.ToHex(accentText),
            Colors.ToHex(onAccent),
            Colors.ToHex(sel),
            Colors.ToHex(status[0]),
            Colors.ToHex(status[1]),
            Colors.ToHex(status[2]));
        return new Resolved(dark, roles, ratios, adjusted);
    }

    /// <summary>A required colour field; null (with <paramref name="error"/>) when it does not parse.</summary>
    private static Rgb? Field(string name, string value, ref string? error)
    {
        var parsed = Colors.Parse(value);
        error = parsed is null ? $"bad colour in field {name}" : error;
        return parsed;
    }

    /// <summary>An optional colour field: a wrapper that is always non-null, holding null when absent. Null only when present and bad.</summary>
    private static Opt? OptionalField(string name, string? value, ref string? error)
    {
        if (value is null)
        {
            return new Opt(null);
        }

        var parsed = Colors.Parse(value);
        if (parsed is null)
        {
            error = $"bad colour in field {name}";
            return null;
        }

        return new Opt(parsed);
    }

    private static Rgb Lifted(string name, Rgb fg, Rgb[] backgrounds, List<string> adjusted)
    {
        var lifted = Colors.Lift(fg, backgrounds, Target);
        if (lifted != fg)
        {
            adjusted.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"{name} {Colors.MinRatio(fg, backgrounds):F1}->{Colors.MinRatio(lifted, backgrounds):F1}"));
        }

        return lifted;
    }

    /// <summary>
    /// A selected-row colour at least <see cref="MinSelContrast"/> from <paramref name="panel"/> that still holds
    /// <paramref name="text"/> at 4.5:1. Tries tints toward the text first, then toward the opposite pole; null if neither works.
    /// </summary>
    private static Rgb? VisibleSel(Rgb panel, Rgb text)
    {
        var away = Colors.Luminance(text) > Colors.Luminance(panel) ? Rgb.Black : Rgb.White;
        foreach (var pole in new[] { text, away })
        {
            for (var i = 1; i <= 12; i++)
            {
                var c = Colors.Mix(panel, pole, i * 0.04);
                if (Colors.Ratio(c, panel) >= MinSelContrast && Colors.Ratio(text, c) >= Target)
                {
                    return c;
                }
            }
        }

        return null;
    }

    private readonly record struct Opt(Rgb? Value);
}
