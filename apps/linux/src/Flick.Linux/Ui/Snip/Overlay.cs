using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Flick.Ui.Bar;

namespace Flick.Ui.Snip;

/// <summary>
/// The snip overlay: an undecorated, always-on-top window over the captured monitor with the frozen capture drawn dimmed, the
/// selection or the window under the pointer, the loupe for Copy colour and the toast or error card. It holds no logic: pointer and keys go through <see cref="SnipReducer"/>,
/// a new job goes to <c>run</c> and a card button to <c>act</c>. Closing it is final; the next snip builds a new one.
/// </summary>
internal sealed class Overlay : Window
{
    private readonly Action<SnipJob> run;
    private readonly Action<SnipCardAction> act;
    private readonly SnipStart start;
    private readonly Selection selection;
    private readonly Loupe loupe;
    private readonly ResultCard card;
    private readonly Canvas canvas = new();
    private readonly Image frozen = new() { Stretch = Stretch.Fill, IsHitTestVisible = false };
    private SnipState state = new();

    /// <summary>An overlay over <paramref name="shot"/>, opening as <paramref name="start"/> says.</summary>
    public Overlay(Look look, SnipShot shot, SnipStart start, Action<SnipJob> run, Action<SnipCardAction> act)
    {
        Shot = shot;
        this.start = start;
        this.run = run;
        this.act = act;
        var bitmap = ToBitmap(shot);
        frozen.Source = bitmap;
        Closed += (_, _) => bitmap.Dispose();
        selection = new Selection(look);
        loupe = new Loupe(look) { IsVisible = false };
        card = new ResultCard(look, act) { IsVisible = false };
        canvas.Children.Add(frozen);
        canvas.Children.Add(selection);
        canvas.Children.Add(loupe);
        canvas.Children.Add(card);

        Title = Brand.DisplayName + " Snip";
        WindowDecorations = WindowDecorations.None;
        ShowInTaskbar = false;
        Topmost = true;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Position = new PixelPoint(shot.Origin.X, shot.Origin.Y);
        Background = look.Bg;
        Cursor = new Cursor(StandardCursorType.Cross);
        Content = canvas;
        Fit(shot.Logical);

        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        PointerPressed += (_, e) => Dispatch(new SnipEvent.Down(At(e)));
        PointerMoved += (_, e) => Dispatch(new SnipEvent.Move(At(e)));
        PointerReleased += (_, _) => Dispatch(new SnipEvent.Up());
    }

    /// <summary>The frozen capture, at the scale Avalonia draws this window with once it opened.</summary>
    public SnipShot Shot { get; private set; }

    /// <summary>The state now.</summary>
    public SnipState State => state;

    /// <summary>Feeds <paramref name="ev"/> to the reducer and draws the result; a new job is started, Closing closes. UI thread only.</summary>
    public void Dispatch(SnipEvent ev)
    {
        var before = state;
        state = SnipReducer.Reduce(state, ev);
        if (state.Closing)
        {
            Close();
            return;
        }

        if (state.Job is { } job && job != before.Job && state.Phase == SnipPhase.Working)
        {
            run(job);
        }

        // A toast closes by itself; an error or an answer waits for Esc or a button.
        if (state.Phase == SnipPhase.Result && before.Phase != SnipPhase.Result && state.Result is not SnipResult.Ai)
        {
            DispatcherTimer.RunOnce(() => Dispatch(new SnipEvent.Close()), TimeSpan.FromMilliseconds(SnipLook.ToastMs));
        }

        Redraw();
    }

    /// <inheritdoc />
    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);

        // Avalonia's scale is what the pointer reports in, so the shot follows it.
        Shot = Shot with { Scale = RenderScaling };
        Fit(Shot.Logical);
        Activate();
        Focus();
        var windows = SnipGeometry.WindowsOnScreen(start.Frames, Shot.Origin, Shot.Width, Shot.Height, Shot.Scale);
        Dispatch(new SnipEvent.Start(new SnipSession(start.Fn, start.Area, start.ColourFormat, Shot.Logical, windows)));
    }

    private static WriteableBitmap ToBitmap(SnipShot shot)
    {
        var bitmap = new WriteableBitmap(new PixelSize(shot.Width, shot.Height), new Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Opaque);
        try
        {
            using var target = bitmap.Lock();
            var row = shot.Width * 4;
            var bytes = shot.Rgba.ToArray();
            for (var y = 0; y < shot.Height; y++)
            {
                Marshal.Copy(bytes, y * row, target.Address + (y * target.RowBytes), row);
            }

            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    private static SnipPoint At(PointerEventArgs e)
    {
        var p = e.GetPosition(null);
        return new SnipPoint(p.X, p.Y);
    }

    private void Fit(SnipSize logical)
    {
        Width = logical.W;
        Height = logical.H;
        frozen.Width = logical.W;
        frozen.Height = logical.H;
        selection.Width = logical.W;
        selection.Height = logical.H;
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        e.Handled = true;
        if (e.Key == Key.Enter && state.Phase is SnipPhase.Result or SnipPhase.Error)
        {
            if (SnipCard.Actions(state) is [var first, ..])
            {
                act(first);
            }

            return;
        }

        if (KeyMap.From(e.Key, e.KeyModifiers) is { } key)
        {
            Dispatch(new SnipEvent.Key(key));
        }
    }

    private void Redraw()
    {
        selection.Update(state);
        loupe.IsVisible = state.Fn == SnipFn.Colour && state.Picking && state.Point is not null;
        if (loupe.IsVisible && state.Point is { } point)
        {
            loupe.Update(Shot, point);
            var at = SnipGeometry.LoupePosition(point, state.Screen);
            Canvas.SetLeft(loupe, at.X);
            Canvas.SetTop(loupe, at.Y);
        }

        card.IsVisible = state.ShowsCard;
        if (!card.IsVisible)
        {
            return;
        }

        card.Update(state);
        card.Measure(Size.Infinity);
        var anchor = state.Rect ?? (state.Point is { } p ? new SnipRect(p.X, p.Y, 1, 1) : SnipGeometry.Centred(state.Screen));
        var spot = SnipGeometry.CardPosition(anchor, new SnipSize(SnipLook.CardWidth, card.DesiredSize.Height), state.Screen);
        Canvas.SetLeft(card, spot.X);
        Canvas.SetTop(card, spot.Y);
    }
}

/// <summary>What an overlay opens with: the function, its area, the colour format and the window frames (desktop pixels, front first).</summary>
/// <param name="Fn">The function.</param>
/// <param name="Area">The area it starts with.</param>
/// <param name="ColourFormat">The text Copy colour writes.</param>
/// <param name="Frames">Window frames from the X11 window list; empty on Wayland and for Copy colour.</param>
internal sealed record SnipStart(SnipFn Fn, SnipArea Area, string ColourFormat, IReadOnlyList<SnipPixelRect> Frames);
