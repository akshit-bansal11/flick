using Avalonia.Controls;
using Avalonia.Input;

namespace Flick.Ui.Snip;

/// <summary>
/// The Recording to AI card in a small window of its own: there is no frozen screen behind it, as there is for the other functions. It
/// shows the recording and what happens to it, then the answer or the error, through <see cref="SnipReducer"/>. Enter runs the first
/// button and Esc closes it; closing it cancels the request, and the file stays saved.
/// </summary>
internal sealed class VideoCard : Window
{
    private readonly ResultCard card;
    private SnipState state = new();
    private bool closed;

    /// <summary>A card drawn with <paramref name="look"/> that reports its buttons to <paramref name="act"/>.</summary>
    public VideoCard(Look look, Action<SnipCardAction> act)
    {
        Title = SnipFn.AiVideo.Label();
        SystemDecorations = SystemDecorations.None;
        Topmost = true;
        ShowInTaskbar = false;
        CanResize = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = look.Panel;
        card = new ResultCard(look, act);
        Content = card;
        Closed += (_, _) => closed = true;
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Dispatch(new SnipEvent.Close());
            }
            else if (e.Key == Key.Enter && SnipCard.Actions(state) is [var first, ..])
            {
                act(first);
            }
        };
    }

    /// <summary>The state now.</summary>
    public SnipState State => state;

    /// <summary>Feeds <paramref name="ev"/> to the reducer and draws the card; Closing closes the window, after which events are dropped. UI thread only.</summary>
    public void Dispatch(SnipEvent ev)
    {
        if (closed)
        {
            return;
        }

        state = SnipReducer.Reduce(state, ev);
        if (state.Closing)
        {
            Close();
            return;
        }

        card.Update(state);
    }
}
