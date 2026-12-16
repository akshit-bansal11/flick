using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Flick.Platform;
using Tomlyn.Model;

namespace Flick.Ui.Settings;

/// <summary>
/// Snip (<c>Snip.tsx</c>): the switch, the capture folder, and for each function its own switch, hotkey and
/// options, then the translation language. A function this session cannot run says why. Linux saves png and bmp only.
/// </summary>
internal static class SnipPage
{
    /// <summary>The page's parts.</summary>
    public static List<Control> Build(PageContext context)
    {
        var look = context.Look;
        List<Control> parts =
        [
            Kit.Header(look, SettingsPage.Snip, "Snip", "Copy text from the screen, take a screenshot, copy a colour or record the screen."),
        ];
        if (context.Data.Features.FirstOrDefault(f => f.Id == "snip") is not { } snip)
        {
            return parts;
        }

        parts.Add(Kit.Section(look, "Snip", null, [PrefixesPage.FeatureRow(context, snip with { Schema = SettingsSchema.Empty })]));
        if (snip.Status == FeatureState.Unavailable)
        {
            return parts;
        }

        var options = SnipOptions.From(context.Config.Features.TryGetValue("snip", out var table) ? table : new TomlTable());
        parts.Add(Kit.Section(look, "Capture folder", "Screenshots and recordings are saved here.", [Folder(context, options)]));
        parts.AddRange(SnipFeature.Linux.Select(fn => Kit.Section(look, fn.Label(), null, Function(context, options, fn))));
        parts.Add(Kit.Section(look, "Translate", null,
        [
            Kit.Row(look, "Language", "The language Translate writes in.", controls:
            [
                Choose(context, "Language", "target_language", SnipOptions.Languages, options.TargetLanguage),
            ]),
        ]));
        return parts;
    }

    private static Control Folder(PageContext context, SnipOptions options)
    {
        var look = context.Look;
        var dir = UserDirs.CaptureFolder(options);
        var body = Kit.Stack(Kit.Mono(dir, look));
        if (SnipFiles.IsInside(AppContext.BaseDirectory, dir))
        {
            body.Children.Add(Kit.Alert(SnipFiles.InsideInstall, look));
        }

        return Kit.Row(look, "Folder", null, body: body, controls:
        [
            Kit.Button(look, "Change", () => _ = Change(context), "Change capture folder"),
            Kit.Button(look, "Open", () =>
            {
                if ((SnipFiles.Check(dir) ?? new Launcher().Start(["xdg-open", dir], null)) is { } why)
                {
                    context.Fail(why);
                }
            }, "Open capture folder"),
        ]);
    }

    // The folder picker runs on the UI thread; the choice is checked (absolute, creatable) before it is saved.
    private static async Task Change(PageContext context)
    {
        var picked = await context.Window.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Capture folder" }).ConfigureAwait(true);
        if (picked.Count == 0 || picked[0].TryGetLocalPath() is not { } path)
        {
            return;
        }

        if (SnipFiles.Check(path) is { } why)
        {
            context.Fail(why);
            return;
        }

        context.Edit(c => SnipFiles.SetFolder(c, path), SettingsChange.Sources);
    }

    private static List<Control> Function(PageContext context, SnipOptions options, SnipFn fn)
    {
        var look = context.Look;
        var id = fn.Id();
        var unavailable = Session.SnipUnavailable(fn);
        List<Control> rows =
        [
            Kit.Row(look, "On", unavailable, muted: unavailable is not null, controls:
            [
                Kit.Switch(look, fn.Label(), options.Enabled(fn), on => context.Edit(c => SnipOptions.Store(c, id + "_enabled", on), SettingsChange.Sources)),
            ]),
        ];
        if (unavailable is not null || !options.Enabled(fn))
        {
            return rows;
        }

        var binding = HotkeySettings.Bindings(context.Config).First(b => b.Id == HotkeySettings.SnipKey(fn));
        rows.Add(GeneralPage.HotkeyRow(context, binding, "Starts it from anywhere. Clear it to leave it unbound.", clearable: true, Session.SnipOnWayland(fn)));
        switch (fn)
        {
            case SnipFn.Shot:
                var wayland = Session.SnipWindowArea(Session.Current).Reason;
                rows.Add(Kit.Row(look, "Area", wayland ?? "Rectangle drags a box, window picks a window, screen takes the whole screen.", controls:
                [
                    Choose(context, "Area", "shot_area", SnipOptions.Areas, options.ShotArea.Id()),
                ]));
                rows.Add(Kit.Row(look, "Format", "The file type screenshots are saved as.", controls:
                [
                    Choose(context, "Format", "shot_format", SnipFiles.Formats, SnipFiles.Writable(options.ShotFormat)),
                ]));
                break;
            case SnipFn.Colour:
                rows.Add(Kit.Row(look, "Format", "hex #1E90FF, rgb rgb(30, 144, 255) or oklch.", controls:
                [
                    Choose(context, "Colour format", "colour_format", SnipOptions.ColourFormats, options.ColourFormat),
                ]));
                break;
            case SnipFn.Record:
                rows.Add(AreaRow(context, "record_area", options.RecordArea));
                rows.Add(Kit.Row(look, "Sound", "mic is the default microphone, system is what your speakers play, both mixes them. Without the device the recording does not start.", controls:
                [
                    Choose(context, "Sound", "record_sound", SnipOptions.RecordSounds, options.RecordSound),
                ]));

                // ponytail: the encoder list is read once a run, on the first open of this page (one short ffmpeg or gst-inspect run).
                List<string> formats = [.. (Recorders.Current?.Formats() ?? []).Select(f => f.Id())];
                if (formats.Count == 0)
                {
                    formats.Add("mp4");
                }

                rows.Add(Kit.Row(look, "Format", "mp4 (H.264) plays everywhere. mp4-hevc is smaller and is listed when an HEVC encoder is installed. The file is written while recording, so a crash keeps what was recorded.", controls:
                [
                    Choose(context, "Video format", "record_format", formats, formats.Contains(options.RecordFormat) ? options.RecordFormat : formats[0]),
                ]));
                break;
            default:
                break;
        }

        return rows;
    }

    // A recording's area: on Wayland the share dialog picks the screen or window, and a rectangle crops the screen picked there.
    private static Control AreaRow(PageContext context, string key, SnipArea area) =>
        Kit.Row(context.Look, "Area", Session.Current == SessionKind.Wayland
            ? "Screen opens the share dialog, where you pick a screen or a window. Rectangle records part of the screen you pick there. " + Session.WindowAreaOnWayland
            : "Rectangle drags a box, window picks a window (recorded where it was when chosen), screen records the whole monitor at once.", controls:
        [
            Choose(context, "Area", key, SnipOptions.Areas, area.Id()),
        ]);

    private static ComboBox Choose(PageContext context, string label, string key, IReadOnlyList<string> items, string current) =>
        Kit.Choice(context.Look, label, items, items.ToList().IndexOf(current), i => context.Edit(c => SnipOptions.Store(c, key, items[i]), SettingsChange.Sources));
}
