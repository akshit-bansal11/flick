using Avalonia.Controls;

namespace Flick.Ui.Settings;

/// <summary>
/// Snip (<c>Snip.tsx</c>): the switch, a hotkey per snip mode and the translation language. On Wayland the hotkeys are bound in the
/// desktop's own keyboard settings, and the rows say so. Linux has no copy-text hotkey and no text-only option.
/// </summary>
internal static class SnipPage
{
    /// <summary>The page's parts.</summary>
    public static List<Control> Build(PageContext context)
    {
        var look = context.Look;
        List<Control> parts =
        [
            Kit.Header(look, SettingsPage.Snip, "Snip", "Select part of the screen to translate it, ask about it, pick a colour or copy it as an image."),
        ];
        if (context.Data.Features.FirstOrDefault(f => f.Id == "snip") is not { } snip)
        {
            return parts;
        }

        var keys = SnipOptions.HotkeyFields.Select(f => f.Key).ToHashSet(StringComparer.Ordinal);
        List<Control> rows = [PrefixesPage.FeatureRow(context, snip with { Schema = SettingsSchema.Empty })];
        if (snip.Status != FeatureState.Unavailable)
        {
            rows.AddRange(HotkeySettings.Bindings(context.Config)
                .Where(b => keys.Contains(b.Id))
                .Select(b => GeneralPage.HotkeyRow(context, b, "Starts this snip from anywhere. Clear it to leave it unbound.", clearable: true)));
            rows.Add(Kit.Row(look, "Options", null, body: SchemaFormView.Build(context, snip, keys)));
        }

        parts.Add(Kit.Section(look, "Snip", null, rows));
        return parts;
    }
}
