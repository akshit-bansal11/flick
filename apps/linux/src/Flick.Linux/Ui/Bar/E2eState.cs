using System.Text.Json.Nodes;

namespace Flick.Ui.Bar;

/// <summary>
/// A test-only hook for <c>.github/workflows/e2e-linux.yml</c>: when <c>FLICK_E2E_STATE</c> names a file, the bar writes what it shows
/// there as JSON after every change, so the workflow can read the rows without OCR (Avalonia exposes no accessibility tree on Linux).
/// Unset, which is every real run, nothing is written. Clipboard history rows are left out so no copied text reaches the file, and the
/// Ask answer and attachments are never written.
/// </summary>
internal static class E2eState
{
    /// <summary>The environment variable that turns the hook on.</summary>
    public const string Variable = "FLICK_E2E_STATE";

    /// <summary>The file to write, or null when the hook is off.</summary>
    public static string? Target { get; } = Environment.GetEnvironmentVariable(Variable) is { Length: > 0 } path ? path : null;

    /// <summary>The snapshot of <paramref name="view"/>: <c>{shown, mode, input, rows, selected, notice, noProvider, theme}</c>.</summary>
    public static string Json(BarView view, bool shown, string theme)
    {
        var rows = new JsonArray();
        foreach (var item in view.Items)
        {
            if (item.Kind != ItemKind.Clip && item.Source != "clipboard")
            {
                rows.Add(JsonValue.Create(item.Title));
            }
        }

        return new JsonObject
        {
            ["shown"] = shown,
            ["mode"] = view.Mode?.ToString() ?? "Search",
            ["input"] = view.Text,
            ["rows"] = rows,
            ["selected"] = view.Selected,
            ["notice"] = view.Notice,
            ["hint"] = view.Hint,
            ["noProvider"] = view.Ask?.NoProvider ?? false,
            ["theme"] = theme,
        }.ToJsonString();
    }

    /// <summary>Replaces <paramref name="path"/> with <paramref name="json"/> in one rename, so a reader never sees half a file. Never throws.</summary>
    public static void Write(string path, string json)
    {
        try
        {
            var temp = path + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A test reads the file; a write that failed shows there as a stale snapshot.
        }
    }
}
