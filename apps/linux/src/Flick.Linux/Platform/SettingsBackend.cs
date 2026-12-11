namespace Flick.Platform;

/// <summary>
/// Dark mode and the settings tool of the running desktop. GNOME: <c>gsettings set org.gnome.desktop.interface color-scheme</c> to <c>prefer-dark</c>
/// or <c>prefer-light</c>. KDE: <c>plasma-apply-colorscheme</c> with the Breeze Dark or Breeze Light scheme name (unverified: the tool's source
/// lists no scheme names). The current state is read from the freedesktop Settings portal.
/// </summary>
internal sealed class SettingsBackend : ISettingsBackend, IDisposable
{
    private readonly Bus session = Bus.OnSession();

    /// <inheritdoc />
    public SettingsDesktop Desktop { get; } = SysSettingsFeature.DesktopOf(Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP"));

    /// <inheritdoc />
    public bool? PrefersDark() => ColorScheme.PrefersDark(session);

    /// <inheritdoc />
    public Task<string?> SetDark(bool dark, CancellationToken cancellationToken) => Task.Run(
        () =>
        {
            var result = Desktop switch
            {
                SettingsDesktop.Gnome => Exec.Run("gsettings", ["set", "org.gnome.desktop.interface", "color-scheme", dark ? "prefer-dark" : "prefer-light"]),
                SettingsDesktop.Kde => Exec.Run("plasma-apply-colorscheme", [dark ? "BreezeDark" : "BreezeLight"]),
                _ => null,
            };
            return result is { ExitCode: 0 } ? null : "Could not change dark mode on this desktop";
        },
        cancellationToken);

    /// <inheritdoc />
    public void Dispose() => session.Dispose();
}
