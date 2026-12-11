using System.Globalization;

namespace Flick;

/// <summary>
/// What the Ask view draws, worked out from the launcher state as <c>QueryView.tsx</c>, <c>Attachment.tsx</c> and <c>EmptyState.tsx</c> do it,
/// so the view only lays the strings out.
/// </summary>
/// <param name="NoProvider">No provider is on: the view shows <see cref="EmptyTitle"/> and <see cref="EmptyBody"/> instead of an answer.</param>
/// <param name="Models">The thinking modes as <c>provider/model</c>, in fallback order.</param>
/// <param name="SelectedModel">Index of the chosen mode in <paramref name="Models"/>, or -1.</param>
/// <param name="Effort">The effort shown under <c># effort</c>; null when the model has no levels.</param>
/// <param name="Question">The question asked; null before the first Enter.</param>
/// <param name="Marker">The AI disclosure line (EU AI Act Art. 50), shown with every answer; null when there is none.</param>
/// <param name="Thinking">True while the model reasons and no text has come.</param>
/// <param name="Answer">The answer: untrusted model output, drawn as Markdown with nothing clickable.</param>
/// <param name="Error">The error line, or null.</param>
/// <param name="AttachmentHead">The attached text's summary line, or null when nothing is attached.</param>
/// <param name="AttachmentBody">The attached text, or why it is blocked.</param>
/// <param name="AttachmentBlocked">True when the attached text will not be sent.</param>
internal sealed record AskDisplay(
    bool NoProvider,
    IReadOnlyList<string> Models,
    int SelectedModel,
    string? Effort,
    string? Question,
    string? Marker,
    bool Thinking,
    string Answer,
    string? Error,
    string? AttachmentHead,
    string? AttachmentBody,
    bool AttachmentBlocked)
{
    /// <summary>The empty state's title when no provider is on.</summary>
    public const string EmptyTitle = "Connect a model to ask questions";

    /// <summary>The empty state's body.</summary>
    public const string EmptyBody = "Local models are free. Commands, apps and files work without AI.";

    /// <summary>The Ask view of <paramref name="state"/>.</summary>
    public static AskDisplay From(LauncherState state)
    {
        var q = state.Query;
        var noProvider = q.ErrorCode == "no_provider";
        var mode = Flick.Thinking.Pick(state.ThinkingModes, state.ThinkingSelected);
        var efforts = mode?.Efforts ?? [];
        var shown = Flick.Thinking.Effective(efforts, q.Effort);
        var streaming = q.Status == AskStatus.Streaming;
        List<string> marker = ["AI answer"];
        if ((q.Provider ?? mode?.ProviderLabel) is { Length: > 0 } who)
        {
            marker.Add(who);
        }

        if ((q.Model ?? mode?.Model) is { Length: > 0 } model)
        {
            marker.Add(model);
        }

        if (efforts.Count > 0)
        {
            marker.Add(shown);
        }

        var attachment = state.Attachment;
        return new AskDisplay(
            noProvider,
            [.. state.ThinkingModes.Select(m => $"{m.ProviderLabel}/{m.Model}")],
            mode is null ? -1 : state.ThinkingModes.ToList().IndexOf(mode),
            efforts.Count > 0 ? shown : null,
            q.Status == AskStatus.Idle ? null : state.Input.Length > 0 ? state.Input : AskService.DefaultQuestion,
            q.Text.Length > 0 || streaming ? string.Join(" · ", marker) : null,
            q.Thinking && q.Text.Length == 0,
            q.Text,
            noProvider ? null : q.Error,
            attachment is null ? null : attachment.Image is not null ? "Snip · image" : (attachment.SourceApp.Length > 0 ? $"From {attachment.SourceApp} · " : string.Empty) + attachment.Length.ToString(CultureInfo.InvariantCulture) + " characters",
            attachment is null ? null : attachment.Blocked ? attachment.Reason ?? "This text cannot be sent." : attachment.Image is not null ? "The snip is sent as an image." : attachment.Preview,
            attachment?.Blocked ?? false);
    }
}
