using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace Flick.Ui.Settings;

/// <summary>
/// A feature's options drawn from its <see cref="SettingsSchema"/> (<c>SchemaForm.tsx</c>): one control per field kind, a Save button,
/// and a note on fields that apply after the feature restarts. The draft lives in a <see cref="SchemaForm"/>; list edits redraw only
/// this form. Save hands the draft to the feature registry, which checks it again.
/// </summary>
internal static class SchemaFormView
{
    /// <summary>The form for <paramref name="view"/>, leaving out the keys in <paramref name="skip"/> (drawn elsewhere on the page).</summary>
    public static Control Build(PageContext context, FeatureView view, IReadOnlyCollection<string>? skip = null)
    {
        var form = new SchemaForm(view.Schema, view.Options);
        var holder = new Border();
        void Draw() => holder.Child = Fields(context, view, form, skip ?? [], Draw);
        Draw();
        return holder;
    }

    /// <summary>Saves <paramref name="form"/> for feature <paramref name="id"/> through the registry, then writes the config.</summary>
    public static void Save(PageContext context, string id, SchemaForm form)
    {
        if (form.Validate() is { } why)
        {
            context.Fail(why);
            return;
        }

        var draft = form.Draft;
        var host = context.Host;
        context.Run(async () =>
        {
            host.Settings.Check();
            await host.Bar.Features.SetOptions(id, draft, host.Bar.Context).ConfigureAwait(false);
            host.Settings.Save();
        }, SettingsChange.Sources);
    }

    private static StackPanel Fields(PageContext context, FeatureView view, SchemaForm form, IReadOnlyCollection<string> skip, Action redraw)
    {
        var look = context.Look;
        var panel = new StackPanel { Spacing = Tokens.Sp6 };
        foreach (var field in form.Fields.Where(f => !skip.Contains(f.Key)))
        {
            var part = new StackPanel { Spacing = Tokens.Sp2 };
            part.Children.Add(Kit.Text(field.Label, look, Tokens.FsCaption, FontWeight.Medium));
            part.Children.Add(Input(context, field, form, redraw));
            var help = field.Kind is FieldKind.Secret ? SchemaForm.SecretNote : field.Help;
            if (field.Restart)
            {
                help = (help + " " + SchemaForm.RestartNote).Trim();
            }

            if (help.Length > 0)
            {
                part.Children.Add(Kit.Caption(help, look));
            }

            panel.Children.Add(part);
        }

        panel.Children.Add(Kit.Button(look, "Save options", () => Save(context, view.Id, form), "Save " + view.Title + " options", ButtonKind.Primary));
        return panel;
    }

    private static Control Input(PageContext context, Field field, SchemaForm form, Action redraw)
    {
        var look = context.Look;
        var key = field.Key;
        switch (field.Kind)
        {
            case FieldKind.Bool:
                return Kit.Switch(look, field.Label, form.Bool(key), on => form.SetBool(key, on));
            case FieldKind.Select select:
                return Kit.Choice(look, field.Label, select.Options, Math.Max(0, select.Options.ToList().IndexOf(form.Text(key))), i => form.SetText(key, select.Options[i]));
            case FieldKind.Number:
                var number = Kit.Field(look, form.Text(key), field.Label, mono: true, width: Kit.FieldWidth / 2);
                number.TextChanged += (_, _) => form.SetNumber(key, number.Text ?? string.Empty);
                return number;
            case FieldKind.Text text:
                var box = Kit.Field(look, form.Text(key), field.Label, text.Placeholder);
                box.TextChanged += (_, _) => form.SetText(key, box.Text ?? string.Empty);
                return box;
            case FieldKind.LongText longText:
                var area = Kit.Area(look, form.Text(key), field.Label, longText.Placeholder);
                area.TextChanged += (_, _) => form.SetText(key, area.Text ?? string.Empty);
                return area;
            case FieldKind.Path:
                var path = Kit.Field(look, form.Text(key), field.Label, mono: true);
                path.TextChanged += (_, _) => form.SetText(key, path.Text ?? string.Empty);
                return path;
            case FieldKind.StringList:
                return Items(context, field, form, redraw);
            case FieldKind.KeyedList keyed:
                return Rows(context, field, keyed.Columns, form, redraw);
            default:
                return Kit.Caption("Set in Providers.", look);
        }
    }

    private static StackPanel Items(PageContext context, Field field, SchemaForm form, Action redraw)
    {
        var look = context.Look;
        var key = field.Key;
        var list = Kit.Stack();
        var items = form.List(key);
        for (var i = 0; i < items.Count; i++)
        {
            var index = i;
            list.Children.Add(Kit.Line(Kit.Mono(items[i], look), Kit.Button(look, "Remove", () =>
            {
                form.RemoveItem(key, index);
                redraw();
            }, "Remove " + items[i], ButtonKind.Danger)));
        }

        var entry = Kit.Field(look, string.Empty, "Add to " + field.Label, mono: true);
        void Add()
        {
            if (form.AddItem(key, entry.Text ?? string.Empty))
            {
                redraw();
            }
        }

        entry.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                Add();
            }
        };
        list.Children.Add(Kit.Line(entry, Kit.Button(look, "Add", Add, "Add to " + field.Label)));
        return list;
    }

    private static StackPanel Rows(PageContext context, Field field, IReadOnlyList<Column> columns, SchemaForm form, Action redraw)
    {
        var look = context.Look;
        var key = field.Key;
        var list = Kit.Stack();
        var rows = form.Rows(key);
        for (var i = 0; i < rows.Count; i++)
        {
            var index = i;
            var line = Kit.Line();
            foreach (var column in columns)
            {
                var cell = Kit.Field(look, rows[i].TryGetValue(column.Key, out var value) ? value : string.Empty, column.Label + ", row " + (i + 1), column.Label, mono: true, width: Kit.FieldWidth / 2);
                cell.TextChanged += (_, _) => form.EditRow(key, index, column.Key, cell.Text ?? string.Empty);
                line.Children.Add(cell);
            }

            line.Children.Add(Kit.Button(look, "↑", () =>
            {
                form.MoveRow(key, index, index - 1);
                redraw();
            }, "Move row " + (i + 1) + " up", enabled: i > 0));
            line.Children.Add(Kit.Button(look, "↓", () =>
            {
                form.MoveRow(key, index, index + 1);
                redraw();
            }, "Move row " + (i + 1) + " down", enabled: i < rows.Count - 1));
            line.Children.Add(Kit.Button(look, "Remove", () =>
            {
                form.RemoveRow(key, index);
                redraw();
            }, "Remove row " + (i + 1), ButtonKind.Danger));
            list.Children.Add(line);
        }

        var add = Kit.Button(look, "Add row", () =>
        {
            form.AddRow(key);
            redraw();
        }, "Add a row to " + field.Label);
        add.Margin = new Thickness(0, Tokens.Sp2, 0, 0);
        list.Children.Add(add);
        return list;
    }
}
