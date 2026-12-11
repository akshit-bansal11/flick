namespace Flick.Platform;

/// <summary>
/// Reads the clipboard's text for a snippet's <c>{clipboard}</c>: on X11 Flick's own selection reader (no tool needed), on Wayland
/// <c>wl-paste</c>. Only called when the chosen snippet asks for it; the text is never logged.
/// </summary>
internal static class TextClipboard
{
    /// <summary>The notice when Wayland has no <c>wl-paste</c>: Ubuntu and Fedora do not install it.</summary>
    public const string NeedsWlPaste = "Install wl-clipboard so snippets can use {clipboard}";

    /// <summary>
    /// The clipboard's UTF-8 text, or null when it holds none or the read failed. Throws <see cref="FeatureException"/> on Wayland
    /// without <c>wl-paste</c>, so the bar says what to install instead of pasting nothing. Blocking: call it off the UI thread.
    /// </summary>
    public static string? Read(SessionKind kind)
    {
        if (kind != SessionKind.Wayland)
        {
            return PrimarySelection.Clipboard();
        }

        if (!AppCatalog.OnPath("wl-paste"))
        {
            throw FeatureException.Other(NeedsWlPaste);
        }

        // Asked for by type: the tool runs with LC_ALL=C.
        return Exec.Run("wl-paste", ["--no-newline", "--type", "text/plain;charset=utf-8"]) is { ExitCode: 0, Output: var text } ? text : null;
    }
}
