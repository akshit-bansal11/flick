namespace Flick;

/// <summary>
/// The theme-independent design tokens, copied value for value from <c>packages/tokens/scale.css</c> (sizes in device-independent
/// pixels, durations in milliseconds). Colours are not here: they come from the theme engine. <c>TokensTests</c> reads scale.css
/// and fails when a value here differs, so the two cannot drift.
/// </summary>
internal static class Tokens
{
    /// <summary>Caption font size (<c>--l-fs-caption</c>).</summary>
    public const double FsCaption = 12;

    /// <summary>Body font size (<c>--l-fs-body</c>).</summary>
    public const double FsBody = 13;

    /// <summary>Input font size (<c>--l-fs-input</c>).</summary>
    public const double FsInput = 18;

    /// <summary>Title font size (<c>--l-fs-title</c>): Markdown headings one and two.</summary>
    public const double FsTitle = 20;

    /// <summary>Line height of prose, a multiple of the font size (<c>--l-lh-answer</c>).</summary>
    public const double LhAnswer = 1.6;

    /// <summary>Space step 1 (<c>--l-sp-1</c>).</summary>
    public const double Sp1 = 2;

    /// <summary>Space step 2 (<c>--l-sp-2</c>).</summary>
    public const double Sp2 = 4;

    /// <summary>Space step 3 (<c>--l-sp-3</c>).</summary>
    public const double Sp3 = 6;

    /// <summary>Space step 4 (<c>--l-sp-4</c>).</summary>
    public const double Sp4 = 8;

    /// <summary>Space step 5 (<c>--l-sp-5</c>).</summary>
    public const double Sp5 = 10;

    /// <summary>Space step 6 (<c>--l-sp-6</c>).</summary>
    public const double Sp6 = 12;

    /// <summary>Space step 7 (<c>--l-sp-7</c>).</summary>
    public const double Sp7 = 14;

    /// <summary>Space step 8 (<c>--l-sp-8</c>).</summary>
    public const double Sp8 = 16;

    /// <summary>Space step 9 (<c>--l-sp-9</c>).</summary>
    public const double Sp9 = 20;

    /// <summary>Radius of a control (<c>--l-r-control</c>).</summary>
    public const double RControl = 6;

    /// <summary>Radius of the launcher window (<c>--l-r-window</c>).</summary>
    public const double RWindow = 8;

    /// <summary>Height of a result row (<c>--l-row</c>).</summary>
    public const double Row = 34;

    /// <summary>Height of the input row (<c>--l-input</c>).</summary>
    public const double Input = 56;

    /// <summary>Height of the foot line (<c>--l-foot-h</c>).</summary>
    public const double FootHeight = 32;

    /// <summary>Height of a mode tab (<c>--l-tab-h</c>).</summary>
    public const double TabHeight = 32;

    /// <summary>Tallest panel (<c>--l-panel-max</c>).</summary>
    public const double PanelMax = 540;

    /// <summary>Panel width (<c>--l-panel-w</c>).</summary>
    public const double PanelWidth = 820;

    /// <summary>Press, hover and focus feedback, and the bar appearing, in milliseconds (<c>--l-dur-press</c>).</summary>
    public const int DurPress = 120;

    /// <summary>Menus and rows entering, in milliseconds (<c>--l-dur-reveal</c>).</summary>
    public const int DurReveal = 220;

    /// <summary>Rare moments, in milliseconds (<c>--l-dur-scene</c>).</summary>
    public const int DurScene = 320;

    /// <summary>Control points of <c>--l-ease-out</c>, <c>cubic-bezier(0.16, 1, 0.3, 1)</c>.</summary>
    public static readonly double[] EaseOut = [0.16, 1, 0.3, 1];
}
