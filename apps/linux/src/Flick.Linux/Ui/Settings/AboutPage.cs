using Avalonia.Controls;
using Flick.Platform;

namespace Flick.Ui.Settings;

/// <summary>
/// About (<c>About.tsx</c>): the version and licence, links to the source, docs, changelog and theme credits, the support address and the
/// open-source parts the app ships. Links open in the browser through <c>xdg-open</c>, and only http or https addresses are ever opened.
/// </summary>
internal static class AboutPage
{
    /// <summary>The page's parts.</summary>
    public static List<Control> Build(PageContext context)
    {
        var look = context.Look;
        var support = new SelectableTextBlock
        {
            Text = AboutInfo.Support,
            FontFamily = Look.Mono,
            FontSize = Tokens.FsCaption,
            Foreground = look.Text,
            SelectionBrush = look.Sel,
        };
        return
        [
            Kit.Header(look, SettingsPage.About, Brand.DisplayName, "Free and open source. Nothing leaves this computer unless you set it up."),
            Kit.Section(look, "This build", null,
            [
                Kit.Row(look, "Version", null, Kit.Mono(Program.Version, look)),
                Kit.Row(look, "Licence", null, Kit.Mono(AboutInfo.Licence, look)),
                Kit.Row(look, "Support", "Questions and bug reports.", support),
            ]),
            Kit.Section(look, "Links", null, AboutInfo.Links.Select(link => Kit.Row(look, link.Label, link.Summary, controls:
            [
                Kit.Button(look, "Open", () => Open(context, link.Url), "Open " + link.Label),
            ]))),
            Kit.Section(look, "Open-source parts", null, AboutInfo.Credits.Select(credit => Kit.Row(look, credit.Label, credit.Summary, Kit.Mono(credit.Licence, look)))),
        ];
    }

    private static void Open(PageContext context, string url)
    {
        if (!AboutInfo.IsOpenable(url))
        {
            return;
        }

        if (new Launcher().Start(["xdg-open", url], null) is { } error)
        {
            Log.Write("A link did not open: " + error);
            context.Fail("The link did not open. It is " + url);
        }
    }
}
