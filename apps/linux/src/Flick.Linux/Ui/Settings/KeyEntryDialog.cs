using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Flick.Ui.Settings;

/// <summary>
/// The Add key dialog (<c>AddKeyDialog.tsx</c>, ADR-011): the risk warning, a masked field, the acknowledgement box and Save. The key goes
/// to the keyring once, off the UI thread, and is never read back; the dialog only learns whether it was saved. A key bound to a host is
/// sent only there.
/// </summary>
internal sealed class KeyEntryDialog : Window
{
    private const double DialogWidth = 480;

    private readonly PageContext context;
    private readonly SecretName name;
    private readonly TextBox field;
    private readonly CheckBox ack;
    private readonly Button save;
    private readonly TextBlock error;
    private bool busy;

    private KeyEntryDialog(PageContext context, string title, SecretName name, bool replace)
    {
        this.context = context;
        this.name = name;
        var look = context.Look;
        var heading = KeyDialog.Title(replace, title);
        Title = heading;
        Width = DialogWidth;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = look.Bg;

        field = Kit.Field(look, string.Empty, "API key", "Paste the key", mono: true, width: double.NaN);
        field.PasswordChar = '•';
        field.HorizontalAlignment = HorizontalAlignment.Stretch;
        ack = new CheckBox
        {
            Content = Kit.Text(KeyDialog.Acknowledgement, look),
            Foreground = look.Text,
        };
        AutomationProperties.SetName(ack, KeyDialog.Acknowledgement);
        error = Kit.Alert(string.Empty, look);
        error.IsVisible = false;
        save = Kit.Button(look, "Save key", Save, kind: ButtonKind.Primary, enabled: false);
        var cancel = Kit.Button(look, "Cancel", Close);
        field.TextChanged += (_, _) => Refresh();
        ack.IsCheckedChanged += (_, _) => Refresh();

        var buttons = Kit.Line(cancel, save);
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        var body = new StackPanel { Spacing = Tokens.Sp6, Margin = new Thickness(Tokens.Sp9) };
        body.Children.Add(Kit.Text(heading, look, Tokens.FsInput, FontWeight.SemiBold));
        body.Children.Add(new Border
        {
            Background = look.Surface,
            BorderBrush = look.Err,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(Tokens.RControl),
            Padding = new Thickness(Tokens.Sp6),
            Child = Kit.Text(KeyDialog.Warning(name.Host), look),
        });
        body.Children.Add(field);
        body.Children.Add(Kit.Caption(KeyDialog.KeyHelp(name.Host), look));
        body.Children.Add(ack);
        body.Children.Add(error);
        body.Children.Add(buttons);
        Content = body;
        Opened += (_, _) => field.Focus();
    }

    /// <summary>Opens the dialog over the Settings window for <paramref name="name"/>, titled after <paramref name="title"/>.</summary>
    public static void Show(PageContext context, string title, SecretName name, bool replace) =>
        _ = new KeyEntryDialog(context, title, name, replace).ShowDialog(context.Window);

    private void Refresh() => save.IsEnabled = KeyDialog.CanSave(field.Text ?? string.Empty, ack.IsChecked == true, busy);

    private void Save()
    {
        var text = field.Text ?? string.Empty;
        if (!KeyDialog.CanSave(text, ack.IsChecked == true, busy) || context.Host.Bar.Vault is not { } vault)
        {
            return;
        }

        // The field lets go of the key at once; only the SecretString below holds it, and it is disposed after the store call.
        field.Text = string.Empty;
        busy = true;
        Refresh();
        var settings = context.Host.Settings;
        var key = name;
        _ = Task.Run(() =>
        {
            string? failed = null;
            try
            {
                using (var secret = new SecretString(text.Trim()))
                {
                    SecretSettings.Save(secret, key, acknowledged: true, settings.Box.Current, vault);
                }

                settings.Edit(c => SecretSettings.Bind(key, c));
                context.Host.Bar.RefreshModels(key.Id);
            }
            catch (FeatureException e)
            {
                failed = e.Message;
            }

            Dispatcher.UIThread.Post(() =>
            {
                busy = false;
                if (failed is null)
                {
                    Close();
                    context.Refresh();
                    return;
                }

                error.Text = failed;
                error.IsVisible = true;
                Refresh();
            });
        });
    }
}
