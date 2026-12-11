using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Flick.Ui.Bar;

/// <summary>
/// The input row, like <c>.inputbar</c> in launcher.css: 56 px high, a prompt glyph in accent text, the text field in the app
/// chrome face at 18 px, a 1 px line underneath. Fluent's text box chrome (its focus underline and hover fills) is switched off
/// through the resource keys its template reads, so only the text and the caret show.
/// </summary>
internal sealed class InputBar : Border
{
    private const string Prompt = "›";

    private static readonly string[] BackgroundKeys =
    [
        "TextControlBackground",
        "TextControlBackgroundPointerOver",
        "TextControlBackgroundFocused",
        "TextControlBackgroundDisabled",
        "TextControlBorderBrush",
        "TextControlBorderBrushPointerOver",
        "TextControlBorderBrushFocused",
        "TextControlBorderBrushDisabled",
    ];

    private static readonly string[] ThicknessKeys = ["TextControlBorderThemeThickness", "TextControlBorderThemeThicknessFocused"];

    private readonly TextBox box;
    private bool setting;

    /// <summary>Builds the row for <paramref name="look"/>.</summary>
    public InputBar(Look look)
    {
        box = new TextBox
        {
            FontFamily = Look.Mono,
            FontSize = Tokens.FsInput,
            Foreground = look.Text,
            CaretBrush = look.Accent,
            SelectionBrush = look.Sel,
            PlaceholderText = Modes.Placeholder,
            PlaceholderForeground = look.Muted,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            MinHeight = 0,
            VerticalAlignment = VerticalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            AcceptsReturn = false,
        };
        foreach (var key in BackgroundKeys)
        {
            box.Resources[key] = Brushes.Transparent;
        }

        foreach (var key in ThicknessKeys)
        {
            box.Resources[key] = new Thickness(0);
        }

        var prompt = new TextBlock
        {
            Text = Prompt,
            FontFamily = Look.Mono,
            FontSize = Tokens.FsInput,
            FontWeight = FontWeight.SemiBold,
            Foreground = look.AccentText,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(Tokens.Sp8, 0) };
        row.ColumnSpacing = Tokens.Sp5;
        row.Children.Add(prompt);
        Grid.SetColumn(box, 1);
        row.Children.Add(box);

        Height = Tokens.Input;
        BorderBrush = look.Line;
        BorderThickness = new Thickness(0, 0, 0, 1);
        Child = row;
        box.TextChanged += (_, _) =>
        {
            if (!setting)
            {
                Edited?.Invoke(Text);
            }
        };
    }

    /// <summary>Called with the new text when the user edits the field; not called when <see cref="Text"/> is set from code.</summary>
    public Action<string>? Edited { get; set; }

    /// <summary>The typed text. Setting it does not call <see cref="Edited"/>.</summary>
    public string Text
    {
        get => box.Text ?? string.Empty;
        set
        {
            if (box.Text == value || (value.Length == 0 && string.IsNullOrEmpty(box.Text)))
            {
                return;
            }

            setting = true;
            try
            {
                box.Text = value;
                box.CaretIndex = value.Length;
            }
            finally
            {
                setting = false;
            }
        }
    }

    /// <summary>The hint shown while the field is empty.</summary>
    public string Placeholder
    {
        get => box.PlaceholderText ?? string.Empty;
        set => box.PlaceholderText = value;
    }

    /// <summary>Puts the keyboard focus in the field and selects what is there, so the next key replaces it.</summary>
    public void FocusInput()
    {
        box.Focus();
        box.SelectAll();
    }
}
