using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Flick.Ui.Bar;

namespace Flick.Ui.Settings;

/// <summary>How a button reads: a plain one, the page's main action, or one that removes something.</summary>
internal enum ButtonKind
{
    /// <summary>Surface fill.</summary>
    Plain,

    /// <summary>Accent fill.</summary>
    Primary,

    /// <summary>Error text and border.</summary>
    Danger,
}

/// <summary>
/// The parts every Settings page is built from, as <c>settings.css</c> lays them out (PLAN-settings fixed decisions 3 to 12): a page
/// header with its icon tile, titled sections holding one card of rows, a row with its label and description on the left and its
/// controls on the right, switches, buttons, fields and pills. Colours come only from the <see cref="Look"/>, sizes from <see cref="Tokens"/>.
/// </summary>
internal static class Kit
{
    /// <summary>Width of the sidebar (<c>--l-nav-w</c>).</summary>
    public const double NavWidth = 232;

    /// <summary>Height of a button, field or list (<c>--l-control-h</c>).</summary>
    public const double ControlHeight = 32;

    /// <summary>Width of a text field in a row.</summary>
    public const double FieldWidth = 280;

    /// <summary>Size of a sidebar icon.</summary>
    public const double IconSize = 18;

    // Header icon tile and its icon.
    private const double TileSize = 40;
    private const double TileIcon = 22;
    private const double StrokeWidth = 1.75;

    /// <summary>Prose in the sans face.</summary>
    public static TextBlock Text(string text, Look look, double size = Tokens.FsBody, FontWeight weight = FontWeight.Normal, IBrush? brush = null) => new()
    {
        Text = text,
        FontFamily = Look.Sans,
        FontSize = size,
        FontWeight = weight,
        Foreground = brush ?? look.Text,
        TextWrapping = TextWrapping.Wrap,
    };

    /// <summary>A literal value (a hotkey, path, URL, model id) in the mono face.</summary>
    public static TextBlock Mono(string text, Look look, IBrush? brush = null) => new()
    {
        Text = text,
        FontFamily = Look.Mono,
        FontSize = Tokens.FsCaption,
        Foreground = brush ?? look.Text,
        VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis,
    };

    /// <summary>A muted caption.</summary>
    public static TextBlock Caption(string text, Look look) => Text(text, look, Tokens.FsCaption, brush: look.Muted);

    /// <summary>An error line, in the error colour.</summary>
    public static TextBlock Alert(string text, Look look) => Text(text, look, brush: look.Err);

    /// <summary>The page header: the icon tile, the title and one line under it.</summary>
    public static Control Header(Look look, SettingsPage page, string title, string description)
    {
        var tile = new Border
        {
            Width = TileSize,
            Height = TileSize,
            CornerRadius = new CornerRadius(Tokens.RWindow),
            Background = look.Sel,
            Child = Icon(page, look.AccentText, TileIcon),
            VerticalAlignment = VerticalAlignment.Top,
        };
        var words = new StackPanel { Spacing = Tokens.Sp2 };
        words.Children.Add(Text(title, look, Tokens.FsTitle, FontWeight.SemiBold));
        words.Children.Add(Text(description, look, brush: look.Muted));
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = Tokens.Sp6 };
        row.Children.Add(tile);
        Grid.SetColumn(words, 1);
        row.Children.Add(words);
        return row;
    }

    /// <summary>A titled section with an optional caption and one card holding <paramref name="rows"/>, separated by lines.</summary>
    public static Control Section(Look look, string title, string? description, IEnumerable<Control> rows)
    {
        var card = new StackPanel();
        foreach (var row in rows)
        {
            card.Children.Add(new Border
            {
                BorderBrush = look.Line,
                BorderThickness = new Thickness(0, card.Children.Count == 0 ? 0 : 1, 0, 0),
                Child = row,
            });
        }

        var section = new StackPanel { Spacing = Tokens.Sp3 };
        section.Children.Add(Text(title, look, weight: FontWeight.SemiBold));
        if (description is not null)
        {
            section.Children.Add(Caption(description, look));
        }

        section.Children.Add(new Border
        {
            Background = look.Panel,
            BorderBrush = look.Line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(Tokens.RWindow),
            ClipToBounds = true,
            Child = card,
        });
        return section;
    }

    /// <summary>
    /// One row: the label over its description on the left, the value then the controls on the right, and an optional body under both
    /// (lists, forms). A muted row is a feature this session cannot run.
    /// </summary>
    public static Control Row(Look look, string label, string? description = null, Control? value = null, IEnumerable<Control>? controls = null, Control? body = null, bool muted = false)
    {
        var left = new StackPanel { Spacing = Tokens.Sp1, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(Text(label, look, weight: FontWeight.Medium, brush: muted ? look.Muted : look.Text));
        if (description is { Length: > 0 })
        {
            left.Children.Add(Caption(description, look));
        }

        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = Tokens.Sp4, VerticalAlignment = VerticalAlignment.Center };
        if (value is not null)
        {
            right.Children.Add(value);
        }

        foreach (var control in controls ?? [])
        {
            right.Children.Add(control);
        }

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            RowDefinitions = new RowDefinitions("Auto,Auto"),
            ColumnSpacing = Tokens.Sp8,
            Margin = new Thickness(Tokens.Sp9, Tokens.Sp7),
        };
        grid.Children.Add(left);
        Grid.SetColumn(right, 1);
        grid.Children.Add(right);
        if (body is not null)
        {
            body.Margin = new Thickness(0, Tokens.Sp6, 0, 0);
            Grid.SetRow(body, 1);
            Grid.SetColumnSpan(body, 2);
            grid.Children.Add(body);
        }

        return grid;
    }

    /// <summary>A button; <paramref name="name"/> is its accessible name when the text alone is ambiguous ("Remove").</summary>
    public static Button Button(Look look, string text, Action click, string? name = null, ButtonKind kind = ButtonKind.Plain, bool enabled = true)
    {
        var button = new Button
        {
            Content = text,
            FontFamily = Look.Sans,
            FontSize = Tokens.FsBody,
            FontWeight = FontWeight.Medium,
            MinHeight = ControlHeight,
            Padding = new Thickness(Tokens.Sp7, 0),
            VerticalContentAlignment = VerticalAlignment.Center,
            CornerRadius = new CornerRadius(Tokens.RControl),
            BorderThickness = new Thickness(1),
            Background = kind == ButtonKind.Primary ? look.Accent : look.Surface,
            Foreground = kind switch
            {
                ButtonKind.Primary => look.OnAccent,
                ButtonKind.Danger => look.Err,
                _ => look.Text,
            },
            BorderBrush = kind switch
            {
                ButtonKind.Primary => look.Accent,
                ButtonKind.Danger => look.Err,
                _ => look.Line,
            },
            IsEnabled = enabled,
        };
        if (name is not null)
        {
            AutomationProperties.SetName(button, name);
        }

        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>An On/Off switch named <paramref name="label"/>; <paramref name="changed"/> runs when the user flips it.</summary>
    public static ToggleSwitch Switch(Look look, string label, bool on, Action<bool> changed, bool enabled = true)
    {
        var toggle = new ToggleSwitch
        {
            IsChecked = on,
            IsEnabled = enabled,
            OnContent = "On",
            OffContent = "Off",
            FontFamily = Look.Sans,
            FontSize = Tokens.FsCaption,
            Foreground = look.Muted,
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(toggle, label);
        toggle.IsCheckedChanged += (_, _) => changed(toggle.IsChecked == true);
        return toggle;
    }

    /// <summary>A one-line text field named <paramref name="label"/>.</summary>
    public static TextBox Field(Look look, string text, string label, string? placeholder = null, bool mono = false, double width = FieldWidth)
    {
        var box = new TextBox
        {
            Text = text,
            Width = width,
            MinHeight = ControlHeight,
            FontFamily = mono ? Look.Mono : Look.Sans,
            FontSize = Tokens.FsBody,
            Foreground = look.Text,
            Background = look.Bg,
            BorderBrush = look.Line,
            CaretBrush = look.Accent,
            SelectionBrush = look.Sel,
            PlaceholderText = placeholder,
            PlaceholderForeground = look.Muted,
            CornerRadius = new CornerRadius(Tokens.RControl),
            VerticalContentAlignment = VerticalAlignment.Center,
            AcceptsReturn = false,
        };
        AutomationProperties.SetName(box, label);
        return box;
    }

    /// <summary>A multi-line text field named <paramref name="label"/>, such as a prompt; Enter adds a line.</summary>
    public static TextBox Area(Look look, string text, string label, string? placeholder = null)
    {
        var box = Field(look, text, label, placeholder);
        box.AcceptsReturn = true;
        box.TextWrapping = TextWrapping.Wrap;
        box.MinHeight = ControlHeight * 3;
        box.VerticalContentAlignment = VerticalAlignment.Top;
        return box;
    }

    /// <summary>A labelled field with its own Save button, which shows only once the text differs (<c>Field</c> of Integrations.tsx).</summary>
    public static Control SavedField(Look look, string label, string value, Action<string> save, string? help = null, bool mono = true, string? placeholder = null)
    {
        var box = Field(look, value, label, placeholder, mono);
        var saveButton = Button(look, "Save", () => save(box.Text ?? string.Empty), "Save " + label.ToLowerInvariant());
        saveButton.IsVisible = false;
        box.TextChanged += (_, _) => saveButton.IsVisible = (box.Text ?? string.Empty) != value;
        var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = Tokens.Sp4 };
        line.Children.Add(box);
        line.Children.Add(saveButton);
        var field = new StackPanel { Spacing = Tokens.Sp2 };
        field.Children.Add(Text(label, look, Tokens.FsCaption, FontWeight.Medium));
        field.Children.Add(line);
        if (help is not null)
        {
            field.Children.Add(Caption(help, look));
        }

        return field;
    }

    /// <summary>A drop-down named <paramref name="label"/> over <paramref name="items"/>; <paramref name="changed"/> gets the new index.</summary>
    public static ComboBox Choice(Look look, string label, IReadOnlyList<string> items, int selected, Action<int> changed)
    {
        var box = new ComboBox
        {
            ItemsSource = items,
            SelectedIndex = selected,
            MinHeight = ControlHeight,
            MinWidth = FieldWidth / 2,
            FontFamily = Look.Sans,
            FontSize = Tokens.FsBody,
            Foreground = look.Text,
            Background = look.Bg,
            BorderBrush = look.Line,
            CornerRadius = new CornerRadius(Tokens.RControl),
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(box, label);
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedIndex >= 0 && box.SelectedIndex != selected)
            {
                changed(box.SelectedIndex);
            }
        };
        return box;
    }

    /// <summary>A small status pill: a glyph and text, never colour alone.</summary>
    public static Control Pill(Look look, bool ok, string text) => new Border
    {
        Background = look.Surface,
        BorderBrush = look.Line,
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(Tokens.Sp6),
        Padding = new Thickness(Tokens.Sp4, Tokens.Sp1),
        VerticalAlignment = VerticalAlignment.Center,
        Child = Text((ok ? "✓ " : "– ") + text, look, Tokens.FsCaption, brush: ok ? look.AccentText : look.Muted),
    };

    /// <summary>A vertical stack of parts with the row body spacing.</summary>
    public static StackPanel Stack(params Control[] parts)
    {
        var stack = new StackPanel { Spacing = Tokens.Sp4 };
        foreach (var part in parts)
        {
            stack.Children.Add(part);
        }

        return stack;
    }

    /// <summary>A horizontal line of parts.</summary>
    public static StackPanel Line(params Control[] parts)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = Tokens.Sp4 };
        foreach (var part in parts)
        {
            line.Children.Add(part);
        }

        return line;
    }

    /// <summary>
    /// A button that records a key combination: press it, then the keys; Escape cancels. <paramref name="combo"/> gets the
    /// combination (<c>Ctrl+Alt+K</c>); checking it is the caller's job.
    /// </summary>
    public static Button HotkeyButton(Look look, string label, Action<string> combo)
    {
        var capturing = false;
        var button = Button(look, "Change", () => { }, "Change " + label);
        void Stop()
        {
            capturing = false;
            button.Content = "Change";
        }

        button.Click += (_, _) =>
        {
            capturing = true;
            button.Content = "Press keys… (Esc cancels)";
        };
        button.AddHandler(InputElement.KeyDownEvent, (object? _, KeyEventArgs e) =>
        {
            if (!capturing)
            {
                return;
            }

            // Ours while recording: the window must not see Esc, Ctrl+W or Ctrl+Tab.
            e.Handled = true;
            if (KeyMap.From(e.Key, e.KeyModifiers) is not { } key)
            {
                return;
            }

            Stop();
            if (HotkeySettings.Combo(key) is { } pressed)
            {
                combo(pressed);
            }
        }, RoutingStrategies.Tunnel);
        return button;
    }

    /// <summary>The page's icon: an original stroke drawing on a 24 px grid (PLAN-settings fixed decision 5).</summary>
    public static Control Icon(SettingsPage page, IBrush brush, double size) => new Avalonia.Controls.Shapes.Path
    {
        Data = Geometry.Parse(page switch
        {
            SettingsPage.General => "M4 7h9M17 7h3M4 17h3M11 17h9M15 5v4M9 15v4",
            SettingsPage.Appearance => "M12 3a9 9 0 1 0 0 18a9 9 0 1 0 0-18zM12 3v18",
            SettingsPage.Prefixes => "M6 3h12a3 3 0 0 1 3 3v12a3 3 0 0 1-3 3H6a3 3 0 0 1-3-3V6a3 3 0 0 1 3-3zM14.5 7l-5 10",
            SettingsPage.Snip => "M7 3v14h14M3 7h14v14",
            SettingsPage.Providers => "M12 3l2 7l7 2l-7 2l-2 7l-2-7l-7-2l7-2z",
            SettingsPage.Models => "M12 3l8 4.5v9L12 21l-8-4.5v-9zM12 12l8-4.5M12 12v9M12 12L4 7.5",
            SettingsPage.Engine => "M6 3v18M6 12h6l6-6M12 12l6 6",
            SettingsPage.Integrations => "M9 3v5M15 3v5M6 8h12v3a6 6 0 0 1-12 0zM12 17v4",
            _ => "M12 3a9 9 0 1 0 0 18a9 9 0 1 0 0-18zM12 11v6M12 7v1",
        }),
        Stroke = brush,
        StrokeThickness = StrokeWidth,
        StrokeLineCap = PenLineCap.Round,
        StrokeJoin = PenLineJoin.Round,
        Width = size,
        Height = size,
        Stretch = Stretch.Uniform,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
    };
}
