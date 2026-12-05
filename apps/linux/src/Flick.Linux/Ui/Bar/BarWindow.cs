using System.Diagnostics;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Flick.Native;

namespace Flick.Ui.Bar;

/// <summary>
/// The launcher bar: an 820 px wide, undecorated, always-on-top, taskbar-less window with the input row, the mode tabs, a body and
/// the foot, laid out as <c>launcher.css</c>. It is built once, prewarmed hidden, and shown on the hotkey with a 120 ms reveal (no
/// reveal when the desktop has animations off). It records the window that was active before it showed, and hides on Escape or
/// when it loses focus.
/// </summary>
internal sealed class BarWindow : Window
{
    /// <summary>Result rows the body has room for until the list lands (milestone 3).</summary>
    private const int BodyRows = 5;

    private const double RevealOffset = -Tokens.Sp3;
    private const double RevealFrom = 0.85;

    // A focus loss in the first moments after showing is the window manager settling, not the user leaving.
    private static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(300);

    private readonly bool animate;
    private Border panel;
    private InputBar input;
    private long shownAt;

    /// <summary>Builds the bar with <paramref name="look"/>. <paramref name="animate"/> is false when the desktop has animations off.</summary>
    public BarWindow(Look look, bool animate)
    {
        this.animate = animate;
        (panel, input) = Build(look);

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
        Content = panel;

        KeyDown += OnKeyDown;
        Deactivated += (_, _) => HideIfSettled();
    }

    /// <summary>The window that was active before the bar showed (an X11 window id), 0 when there was none or it could not be read.</summary>
    public nuint PreviousWindow { get; private set; }

    private static double TotalHeight =>
        Tokens.Input + ModeTabs.StripHeight + (Tokens.Row * BodyRows) + Tokens.FootHeight + 2;

    /// <summary>Rebuilds the bar in <paramref name="look"/>, keeping what was typed.</summary>
    public void Apply(Look look)
    {
        var text = input.Text;
        (panel, input) = Build(look);
        input.Text = text;
        Content = panel;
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

    private static (Border Panel, InputBar Input) Build(Look look)
    {
        var input = new InputBar(look);
        var body = new TextBlock
        {
            Text = "Type to search. Prefixes: " + string.Join("  ", Modes.All.Select(m => m.Prefix + " " + m.Label.ToLowerInvariant())),
            FontFamily = Look.Mono,
            FontSize = Tokens.FsBody,
            Foreground = look.Muted,
            Margin = new Thickness(Tokens.Sp7, Tokens.Sp9),
        };

        var column = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto") };
        column.Children.Add(input);
        var tabs = new ModeTabs(look);
        Grid.SetRow(tabs, 1);
        column.Children.Add(tabs);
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
        return (panel, input);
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

    private void Place()
    {
        var screen = Screens.Primary;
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
        panel.Transitions = null;
        panel.Opacity = animate ? RevealFrom : 1;
        panel.RenderTransform = animate ? TransformOperations.Parse(Translate(RevealOffset)) : null;
    }

    private void AfterShown()
    {
        FocusFromWindowManager();
        input.FocusInput();
        if (!animate)
        {
            return;
        }

        var duration = TimeSpan.FromMilliseconds(Tokens.DurPress);
        var ease = new SplineEasing(Tokens.EaseOut[0], Tokens.EaseOut[1], Tokens.EaseOut[2], Tokens.EaseOut[3]);
        panel.Transitions =
        [
            new DoubleTransition { Property = OpacityProperty, Duration = duration, Easing = ease },
            new TransformOperationsTransition { Property = RenderTransformProperty, Duration = duration, Easing = ease },
        ];
        panel.Opacity = 1;
        panel.RenderTransform = TransformOperations.Parse(Translate(0));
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
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Hide();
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
}
