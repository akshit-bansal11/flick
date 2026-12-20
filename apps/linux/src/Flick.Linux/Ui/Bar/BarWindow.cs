using System.Diagnostics;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Flick.Native;

namespace Flick.Ui.Bar;

/// <summary>
/// The launcher bar: an 820 px wide, undecorated, always-on-top, taskbar-less window with the input row, the mode tabs, a body and
/// the foot, laid out as <c>launcher.css</c>. It is built once, prewarmed hidden, and shown on the hotkey with a 120 ms reveal (no
/// reveal when the desktop has animations off). It records the window that was active before it showed, and hides on Escape or
/// when it loses focus. It holds no logic: keys, text and clicks go to <see cref="BarHandlers"/> and what it draws comes from a
/// <see cref="BarView"/>.
/// </summary>
internal sealed class BarWindow : Window
{
    /// <summary>Result rows the body has room for.</summary>
    private const int BodyRows = 5;

    private const double RevealOffset = -Tokens.Sp3;
    private const double RevealFrom = 0.85;

    // A focus loss in the first moments after showing is the window manager settling, not the user leaving.
    private static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(300);

    private readonly bool animate;
    private readonly IReadOnlyList<string> dataDirs;
    private Parts parts;
    private BarHandlers? handlers;
    private BarView view = BarView.Empty;
    private long shownAt;

    /// <summary>Builds the bar with <paramref name="look"/>. <paramref name="animate"/> is false when the desktop has animations off; icons are read from <paramref name="dataDirs"/>.</summary>
    public BarWindow(Look look, bool animate, IReadOnlyList<string> dataDirs)
    {
        this.animate = animate;
        this.dataDirs = dataDirs;
        parts = Build(look);

        Title = Brand.DisplayName;
        Width = Tokens.PanelWidth;
        Height = TotalHeight;
        CanResize = false;
        WindowDecorations = WindowDecorations.None;
        ShowInTaskbar = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        Content = parts.Panel;
        Wire();

        // Tunnelled, so the bar sees Up, Down and Enter before the text field turns them into caret moves.
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        Deactivated += (_, _) => HideIfSettled();
    }

    /// <summary>The window that was active before the bar showed (an X11 window id), 0 when there was none or it could not be read.</summary>
    public nuint PreviousWindow { get; private set; }

    private static double TotalHeight =>
        Tokens.Input + ModeTabs.StripHeight + (Tokens.Row * BodyRows) + Tokens.FootHeight + 2;

    /// <summary>Sets who is told about text, keys, clicks and showing.</summary>
    public void Bind(BarHandlers target) => handlers = target;

    /// <summary>Draws <paramref name="next"/>: the text, the selected tab, the rows and the notice.</summary>
    public void Update(BarView next)
    {
        view = next;
        parts.Input.Text = next.Text;
        parts.Input.Placeholder = next.Mode is { } mode ? mode.Placeholder() : next.Plain;
        parts.Tabs.SelectedPrefix = next.Mode?.Prefix() ?? string.Empty;
        parts.Results.Show(next.Items, next.Selected);
        parts.Results.IsVisible = next.Ask is null && next.Translate is null;
        parts.Ask.IsVisible = next.Ask is not null;
        if (next.Ask is { } ask)
        {
            parts.Ask.Show(ask);
        }

        parts.Translation.IsVisible = next.Translate is not null;
        if (next.Translate is { } translate)
        {
            parts.Translation.Show(translate);
        }

        parts.Hint.IsVisible = next.Ask is null && next.Translate is null && next.Items.Count == 0 && next.Text.Length == 0;
        parts.Foot.Notice = next.Notice ?? next.Hint;
        parts.Hint.Text = PrefixHint();
    }

    /// <summary>Rebuilds the bar in <paramref name="look"/>, keeping what it shows.</summary>
    public void Apply(Look look)
    {
        parts = Build(look);
        Content = parts.Panel;
        Wire();
        Update(view);
    }

    /// <summary>Shows the bar once, invisibly, so the first real show costs no window creation.</summary>
    public void Prewarm()
    {
        Opacity = 0;
        ShowActivated = false;
        Show();
        Dispatcher.UIThread.Post(() =>
        {
            Hide();
            ShowActivated = true;
            Opacity = 1;
        });
    }

    /// <summary>Hides the bar when it shows, shows it when it is hidden.</summary>
    public void Toggle()
    {
        if (IsVisible)
        {
            Hide();
        }
        else
        {
            Present();
        }
    }

    /// <summary>Shows the bar if hidden; when it is already shown, takes the focus back.</summary>
    public void Present()
    {
        if (!IsVisible)
        {
            PreviousWindow = ReadActiveWindow();
            Place();
            PrepareReveal();
            shownAt = Stopwatch.GetTimestamp();
            Show();
        }

        Activate();
        Dispatcher.UIThread.Post(AfterShown, DispatcherPriority.Render);
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty && change.NewValue is bool visible && handlers is { } bound)
        {
            // The prewarm shows and hides once before any handler is bound, which is why a null handler is skipped.
            (visible ? bound.Shown : bound.Hidden)();
        }
    }

    private static string PrefixHint() => "Type to search. Prefixes: " + string.Join("  ", Modes.All.Select(m => m.Prefix + " " + m.Label.ToLowerInvariant()));

    private Parts Build(Look look)
    {
        var input = new InputBar(look);
        var hint = new TextBlock
        {
            Text = PrefixHint(),
            FontFamily = Look.Mono,
            FontSize = Tokens.FsBody,
            Foreground = look.Muted,
            Margin = new Thickness(Tokens.Sp7, Tokens.Sp9),
            VerticalAlignment = VerticalAlignment.Top,
        };
        var results = new Results(look, dataDirs);

        var column = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto") };
        column.Children.Add(input);
        var tabs = new ModeTabs(look);
        Grid.SetRow(tabs, 1);
        column.Children.Add(tabs);
        var ask = new AskView(look) { IsVisible = false };
        var body = new Grid();
        body.Children.Add(hint);
        body.Children.Add(results);
        body.Children.Add(ask);
        var translation = new TranslateView(look) { IsVisible = false };
        body.Children.Add(translation);
        Grid.SetRow(body, 2);
        column.Children.Add(body);
        var foot = new FootBar(look);
        Grid.SetRow(foot, 3);
        column.Children.Add(foot);

        var panel = new Border
        {
            Background = look.Panel,
            BorderBrush = look.Line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(Tokens.RWindow),
            ClipToBounds = true,
            Child = column,
        };
        return new Parts(panel, input, tabs, hint, results, ask, translation, foot);
    }

    // Hooks the fresh controls up to the handlers; the handlers are read when they fire, so Bind may come later.
    private void Wire()
    {
        parts.Input.Edited = text => handlers?.TextChanged(text);
        parts.Results.Clicked = (index, reveal) => handlers?.Clicked(index, reveal);
    }

    private static nuint ReadActiveWindow()
    {
        var display = X11.Open();
        if (display == 0)
        {
            return 0;
        }

        try
        {
            return X11.ActiveWindow(display);
        }
        finally
        {
            X11.Close(display);
        }
    }

    // The pointer on X11, so the bar opens on the monitor in use as on Windows and macOS; Wayland has no such read and keeps the primary.
    private static (int X, int Y)? ReadPointer()
    {
        var display = Session.Current == SessionKind.X11 ? X11.Open() : 0;
        if (display == 0)
        {
            return null;
        }

        try
        {
            return X11.Pointer(display);
        }
        finally
        {
            X11.Close(display);
        }
    }

    private void Place()
    {
        var screen = (ReadPointer() is { } at ? Screens.ScreenFromPoint(new PixelPoint(at.X, at.Y)) : null) ?? Screens.Primary;
        if (screen is null)
        {
            return;
        }

        var area = screen.WorkingArea;
        var (x, y) = Placement.Top(area.X, area.Y, area.Width, area.Height, screen.Scaling, Tokens.PanelWidth);
        Position = new PixelPoint(x, y);
    }

    // The start of the reveal: slightly faded and raised, with the transitions off so setting it is not itself animated.
    private void PrepareReveal()
    {
        parts.Panel.Transitions = null;
        parts.Panel.Opacity = animate ? RevealFrom : 1;
        parts.Panel.RenderTransform = animate ? TransformOperations.Parse(Translate(RevealOffset)) : null;
    }

    private void AfterShown()
    {
        FocusFromWindowManager();
        parts.Input.FocusInput();
        if (!animate)
        {
            return;
        }

        var duration = TimeSpan.FromMilliseconds(Tokens.DurPress);
        var ease = new SplineEasing(Tokens.EaseOut[0], Tokens.EaseOut[1], Tokens.EaseOut[2], Tokens.EaseOut[3]);
        parts.Panel.Transitions =
        [
            new DoubleTransition { Property = OpacityProperty, Duration = duration, Easing = ease },
            new TransformOperationsTransition { Property = RenderTransformProperty, Duration = duration, Easing = ease },
        ];
        parts.Panel.Opacity = 1;
        parts.Panel.RenderTransform = TransformOperations.Parse(Translate(0));
    }

    // Avalonia's own Activate asks the window manager politely; many decline focus for a new window, so ask as a pager does.
    private void FocusFromWindowManager()
    {
        if (TryGetPlatformHandle() is not { } handle)
        {
            return;
        }

        var display = X11.Open();
        if (display == 0)
        {
            return;
        }

        try
        {
            _ = X11.Activate(display, (nuint)handle.Handle);
        }
        finally
        {
            X11.Close(display);
        }
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (handlers is null)
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                Hide();
            }

            return;
        }

        if (KeyMap.From(e.Key, e.KeyModifiers) is { } key && handlers.KeyPressed(key))
        {
            e.Handled = true;
        }
    }

    private void HideIfSettled()
    {
        if (IsVisible && Stopwatch.GetElapsedTime(shownAt) > SettleTime)
        {
            Hide();
        }
    }

    private static string Translate(double y) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"translate(0px, {y}px)");

    private sealed record Parts(Border Panel, InputBar Input, ModeTabs Tabs, TextBlock Hint, Results Results, AskView Ask, TranslateView Translation, FootBar Foot);
}
