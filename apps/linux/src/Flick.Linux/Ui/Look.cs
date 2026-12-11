using Avalonia.Media;
using Flick.Theme;

namespace Flick.Ui;

/// <summary>
/// The colours of one resolved theme as brushes, and the two faces. The bar draws only with these, never with literals; the theme
/// engine (<see cref="Derive"/>) is the only place a colour is decided.
/// </summary>
internal sealed record Look(
    bool Dark,
    IBrush Bg,
    IBrush Panel,
    IBrush Surface,
    IBrush Line,
    IBrush Text,
    IBrush Muted,
    IBrush Accent,
    IBrush AccentText,
    IBrush OnAccent,
    IBrush Sel,
    IBrush Err)
{
    /// <summary>IBM Plex Mono: the app chrome face (<c>--l-ui</c>), embedded under its OFL text.</summary>
    public static readonly FontFamily Mono = new("avares://Flick.Linux/Fonts#IBM Plex Mono");

    /// <summary>IBM Plex Sans: prose (<c>--l-prose</c>), embedded under its OFL text.</summary>
    public static readonly FontFamily Sans = new("avares://Flick.Linux/Fonts#IBM Plex Sans");

    /// <summary>The look of a resolved theme.</summary>
    public static Look From(Resolved resolved)
    {
        var r = resolved.Roles;
        return new Look(
            resolved.Dark,
            Brush(r.Bg),
            Brush(r.Panel),
            Brush(r.Surface),
            Brush(r.Line),
            Brush(r.Text),
            Brush(r.Muted),
            Brush(r.Accent),
            Brush(r.AccentText),
            Brush(r.OnAccent),
            Brush(r.Sel),
            Brush(r.Err));
    }

    private static SolidColorBrush Brush(string hex) => new(Color.Parse(hex));
}
