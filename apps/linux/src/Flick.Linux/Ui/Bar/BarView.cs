namespace Flick.Ui.Bar;

/// <summary>What the bar shows: the reducer state reduced to what is drawn. The controller builds one after every change.</summary>
/// <param name="Text">The text field.</param>
/// <param name="Mode">The selected tab; null is the all tab.</param>
/// <param name="Items">The rows.</param>
/// <param name="Selected">Index of the selected row.</param>
/// <param name="Notice">One muted line in the foot, or null.</param>
/// <param name="Ask">The Ask body, shown instead of the rows; null outside Ask.</param>
/// <param name="Translate">The Translate body, shown instead of the rows; null outside Translate.</param>
/// <param name="Hint">The one-time line for a prefix just typed, shown in the foot when there is no notice; null when none.</param>
/// <param name="Plain">The placeholder of the empty all tab.</param>
internal sealed record BarView(string Text, Mode? Mode, IReadOnlyList<Item> Items, int Selected, string? Notice, AskDisplay? Ask = null, TranslateState? Translate = null, string? Hint = null, string Plain = "Search")
{
    /// <summary>Nothing typed, nothing listed.</summary>
    public static BarView Empty { get; } = new(string.Empty, null, [], 0, null);
}

/// <summary>What the bar calls when the user acts. Set once by the controller; the calls come on the UI thread.</summary>
/// <param name="TextChanged">The user changed the text.</param>
/// <param name="KeyPressed">A key went down; returns true when the bar used it, so the text field must not.</param>
/// <param name="Clicked">A row was clicked, with Ctrl for its location.</param>
/// <param name="Shown">The bar was shown.</param>
/// <param name="Hidden">The bar was hidden.</param>
internal sealed record BarHandlers(Action<string> TextChanged, Func<KeyInput, bool> KeyPressed, Action<int, bool> Clicked, Action Shown, Action Hidden);
