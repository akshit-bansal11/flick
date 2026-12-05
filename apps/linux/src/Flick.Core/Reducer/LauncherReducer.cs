namespace Flick;

/// <summary>
/// The pure reducer: next state plus effects for the shell to run. A port of <c>reduce</c> in <c>apps/desktop/src/launcher/reducer.ts</c>
/// for the launcher core (modes, search, selection, actions, home and pins); the key table is <see cref="Shortcuts"/>.
/// </summary>
internal static class LauncherReducer
{
    /// <summary>How long the "Copied" confirmation stays up, in milliseconds.</summary>
    public const int CopiedMs = 1200;

    private static readonly HashSet<ItemKind> PasteKinds = [ItemKind.Symbol, ItemKind.Clip, ItemKind.Snippet];

    private enum Intent
    {
        Open,
        Location,
    }

    /// <summary>The next state and effects after <paramref name="ev"/>.</summary>
    public static LauncherResult Reduce(LauncherState state, LauncherEvent ev)
    {
        switch (ev)
        {
            case LauncherEvent.Key key:
                return OnKey(state, key.Input);
            case LauncherEvent.Activate activate:
                if (activate.Index < 0 || activate.Index >= state.Items.Count)
                {
                    return Out(state);
                }

                return Open(state with { Selected = activate.Index }, activate.Reveal ? Intent.Location : Intent.Open);
            case LauncherEvent.Text text:
                return TextChange(state, text.Value);
            case LauncherEvent.Results results:
                if (results.Seq != state.Seq || (state.Mode?.IsConversational() ?? false) || IsHome(state))
                {
                    return Out(state);
                }

                IReadOnlyList<Item> shown = results.Items;
                if (state.Mode is null)
                {
                    shown = [.. results.Items, .. FallbackRows(state)];
                }

                return Out(state with { Items = shown, Selected = 0, Armed = false, Pending = false });
            case LauncherEvent.SearchFailed failed:
                return failed.Seq == state.Seq ? Out(state with { Pending = false }) : Out(state);
            case LauncherEvent.ActionOutcome done:
                return OnOutcome(state with { Notice = null }, done.CommandId, done.Outcome);
            case LauncherEvent.ActionFailed failed:
                return Out(state with { PendingConfirm = null, Notice = failed.Message });
            case LauncherEvent.Tab tab:
                return GoMode(state, tab.Mode);
            case LauncherEvent.HomeLoaded home:
                return OnHomeLoaded(state, home.Items, home.Pins);
            case LauncherEvent.EnabledSources sources:
                return Out(state with { EnabledSources = sources.Sources, WebTitle = sources.WebTitle });
            case LauncherEvent.CopyDone copy:
                return Out(state with { Copied = copy.Ok, CopyFailed = !copy.Ok }, new LauncherEffect.ClearCopied(CopiedMs));
            case LauncherEvent.CopiedDone:
                return Out(state with { Copied = false, CopyFailed = false });
            case LauncherEvent.Shown:
                return Out(Fresh(state) with { Visible = true }, new LauncherEffect.LoadHome());
            case LauncherEvent.Hidden:
                return Out(Fresh(state));
            default:
                return Out(state);
        }
    }

    private static LauncherResult Out(LauncherState state, params LauncherEffect[] effects) => new(state, effects);

    /// <summary>The reset state of a show or hide: home, pins, the counters and what the shell reported are kept.</summary>
    private static LauncherState Fresh(LauncherState state) => new()
    {
        EnabledSources = state.EnabledSources,
        WebTitle = state.WebTitle,
        Home = state.Home,
        HomeReady = state.HomeReady,
        Pins = state.Pins,
        Items = state.Home,
        Seq = state.Seq,
        RequestToken = state.RequestToken,
    };

    /// <summary>The blank all tab: no mode, nothing typed. It lists <c>Home</c> instead of searching.</summary>
    private static bool IsHome(LauncherState state) => state.Mode is null && state.Input.Trim().Length == 0;

    // Search

    /// <summary>Sets mode and input; every mode but Ask and Translate searches (the all tab only for non-blank text).</summary>
    private static LauncherResult Search(LauncherState state, Mode? mode, string input)
    {
        var next = state with { Mode = mode, Input = input, Selected = 0, PendingConfirm = null, Armed = false, Pending = false };
        if (mode?.IsConversational() ?? false)
        {
            return Out(next with { Items = [] });
        }

        if (IsHome(next))
        {
            return IsHome(state) ? Out(next with { Items = next.Home }) : Out(next with { Items = next.Home }, new LauncherEffect.LoadHome());
        }

        var seq = state.Seq + 1;

        // Plain text shows the fallback rows at once, under the previous results until new ones land.
        var items = next.Items;
        if (mode is null)
        {
            IEnumerable<Item> kept = state.Mode is null && !IsHome(state) ? state.Items.Where(item => item.Source != "ui") : [];
            items = [.. kept, .. FallbackRows(next)];
        }

        var search = mode?.Search();
        return Out(
            next with { Items = items, Seq = seq, Pending = true },
            new LauncherEffect.Search(seq, search?.Wire ?? PlainSearch.Wire, input, search?.Sources ?? PlainSearch.Sources, search?.Limit));
    }

    private static LauncherResult SwitchMode(LauncherState state, Mode? mode, string input) =>
        Search(state with { Items = [], Notice = null }, mode, input);

    /// <summary>A two-character prefix mode (<c>?=</c>), else null.</summary>
    private static Mode? TwoChar(Mode? mode) => mode is { } m && m.Prefix().Length == 2 ? m : null;

    /// <summary>The mode a text change enters by its prefix, and the text after the prefix.</summary>
    private static (Mode Mode, string Remainder)? Prefixed(LauncherState state, string text)
    {
        var modes = ModeTable.Available(state.EnabledSources);
        if (state.Input.Length == 0)
        {
            // `?` entered Ask; `=` typed next completes `?=`.
            if (state.Mode is { } current && TwoChar(ModeTable.Of(current.Prefix() + text, modes)) is { } held && held != state.Mode)
            {
                return (held, text[1..]);
            }

            // A prefix counts as the first characters into an empty field, typed or pasted.
            return ModeTable.Of(text, modes) is { } found ? (found, text[found.Prefix().Length..]) : null;
        }

        // With Ask off `?` stays text; `=` typed next still completes `?=`.
        if (state.Mode is null && state.Input.EnumerateRunes().Count() == 1 && TwoChar(ModeTable.Of(text, modes)) is { } two)
        {
            return (two, text[two.Prefix().Length..]);
        }

        return null;
    }

    private static LauncherResult TextChange(LauncherState state, string text)
    {
        if (Prefixed(state, text) is { } target)
        {
            return SwitchMode(state, target.Mode, target.Remainder);
        }

        var next = state with { Notice = null };
        if (state.Mode?.IsConversational() ?? false)
        {
            return Out(next with { Input = text, Armed = false });
        }

        return Search(next, state.Mode, text);
    }

    // Fallback rows

    private static Item UiRow(string id, string title, string glyph) =>
        new(id, ItemKind.Command, title, "ui") { Icon = new IconRef.Glyph(glyph), Actions = [ActionKind.Primary] };

    /// <summary>Rows appended after plain-text results: Find, Web (when a web shortcut exists) and Ask.</summary>
    private static List<Item> FallbackRows(LauncherState state)
    {
        var text = state.Input.Trim();
        List<Item> rows = [];
        if (ModeTable.Available(state.EnabledSources).Contains(Mode.Find))
        {
            rows.Add(UiRow("ui:find", $"Find files named “{text}”", "/"));
        }

        if (state.WebTitle is { } title)
        {
            rows.Add(UiRow("ui:web", $"Search {title} for “{text}”", "↗"));
        }

        if (state.EnabledSources?.Contains("ask") ?? true)
        {
            rows.Add(UiRow("ui:ask", $"Ask your AI: “{text}”", "?"));
        }

        return rows;
    }

    // Selection and activation

    private static LauncherResult Move(LauncherState state, int delta)
    {
        var count = state.Items.Count;
        return count == 0 ? Out(state) : Out(state with { Selected = (state.Selected + delta + count) % count, Armed = true });
    }

    /// <summary>The text a Commands result copies (<c>payload.value</c> when it has a copy action), else null.</summary>
    private static string? ResultValue(Item? item) =>
        item is { Payload: System.Text.Json.Nodes.JsonObject payload } && item.Actions.Contains(ActionKind.CopyResult)
            && payload["value"] is System.Text.Json.Nodes.JsonValue value && value.TryGetValue<string>(out var text)
            ? text
            : null;

    /// <summary>Enter in the list modes, and in Ask and Translate.</summary>
    private static LauncherResult Enter(LauncherState state)
    {
        if (state.Mode is { } mode && mode.IsConversational())
        {
            var text = state.Input.Trim();
            if (text.Length == 0)
            {
                return Out(state);
            }

            var next = state with { RequestToken = state.RequestToken + 1, Armed = false, Notice = null };
            LauncherEffect request = mode == Mode.Query ? new LauncherEffect.Ask(next.RequestToken, text) : new LauncherEffect.Translate(next.RequestToken, text);
            return Out(next, request);
        }

        return Open(state, Intent.Open);
    }

    /// <summary>Enter on a fallback row.</summary>
    private static LauncherResult OpenFallback(LauncherState state, string id)
    {
        switch (id)
        {
            case "ui:find":
                return SwitchMode(state, Mode.Find, state.Input);
            case "ui:web":
                return Out(state, new LauncherEffect.WebSearch(state.Input.Trim()));
            case "ui:ask":
                var entered = SwitchMode(state, Mode.Query, state.Input);
                var sent = Enter(entered.State);
                return new LauncherResult(sent.State, [.. entered.Effects, .. sent.Effects]);
            default:
                return Out(state);
        }
    }

    /// <summary>Enter on the selected row, shared by keyboard and mouse activation.</summary>
    private static LauncherResult Open(LauncherState state, Intent intent)
    {
        if (state.Selected < 0 || state.Selected >= state.Items.Count)
        {
            return Out(state);
        }

        var item = state.Items[state.Selected];
        if (item.Source == "ui")
        {
            return intent == Intent.Open ? OpenFallback(state, item.Id) : Out(state);
        }

        if (intent == Intent.Location)
        {
            // Only apps and files list Location; commands, math and links have none.
            return item.Actions.Contains(ActionKind.Location) ? Out(state, new LauncherEffect.Reveal(item.Id)) : Out(state);
        }

        if (state.PendingConfirm is { } pending && pending.CommandId == item.Id)
        {
            return Out(state with { PendingConfirm = null }, new LauncherEffect.Confirm(item.Id, pending.Token, item.Kind == ItemKind.Process));
        }

        // Symbol, clip and snippet rows paste on Enter; their copy is Ctrl+Shift+C.
        if (!PasteKinds.Contains(item.Kind) && ResultValue(item) is { } value)
        {
            return Out(state, new LauncherEffect.CopyText(value));
        }

        return Out(state, new LauncherEffect.Launch(item.Id));
    }

    private static LauncherResult OnEscape(LauncherState state) =>
        state.Input.Length == 0 ? Out(state, new LauncherEffect.Hide()) : TextChange(state, string.Empty);

    // Tabs

    /// <summary>Selects a tab (null is all), carrying typed text; a disabled or the current tab does nothing.</summary>
    private static LauncherResult GoMode(LauncherState state, Mode? mode)
    {
        if (mode == state.Mode || (mode is { } wanted && !ModeTable.Available(state.EnabledSources).Contains(wanted)))
        {
            return Out(state);
        }

        return SwitchMode(state, mode, state.Input);
    }

    /// <summary>Ctrl+Tab and Ctrl+Shift+Tab: the next or previous tab, all first, wrapping.</summary>
    private static LauncherResult CycleTab(LauncherState state, int delta)
    {
        List<Mode?> tabs = [null, .. ModeTable.Available(state.EnabledSources).Select(mode => (Mode?)mode)];
        var at = Math.Max(0, tabs.IndexOf(state.Mode));
        return GoMode(state, tabs[(at + delta + tabs.Count) % tabs.Count]);
    }

    // Keys

    private static LauncherResult OnKey(LauncherState state, KeyInput input)
    {
        if (Shortcuts.IdFor(state.Mode, input) is not { } id)
        {
            // Any key the table does not handle (Left, Right, Home, End) ends "arrowed to a result".
            return state.Armed ? Out(state with { Armed = false }) : Out(state);
        }

        if (state.Sheet)
        {
            // The sheet covers the body: only its toggles and Esc act.
            return id is "sheet" or "sheetAlt" or "back" ? Out(state with { Sheet = false }) : Out(state);
        }

        var item = state.Selected >= 0 && state.Selected < state.Items.Count ? state.Items[state.Selected] : null;
        switch (id)
        {
            case "sheet" or "sheetAlt":
                return Out(state with { Sheet = true });
            case "down":
                return Move(state, 1);
            case "up":
                return Move(state, -1);
            case "open" or "ask" or "focus" or "paste" or "translate":
                return Enter(state);
            case "location":
                return Open(state, Intent.Location);
            case "tabNext":
                return CycleTab(state, 1);
            case "tabPrev":
                return CycleTab(state, -1);
            case "back":
                return OnEscape(state);
            case "kill":
                // Only after an arrow moved the selection; until then Delete edits text.
                return state.Armed && item is { Kind: ItemKind.Process } ? Out(state, new LauncherEffect.Kill(item.Id)) : Out(state);
            case "leave":
                // Empty input inside a mode: step back out to the all tab.
                return state.Input.Length == 0 && state.Mode is not null ? GoMode(state, null) : Out(state);
            case "closeWindow":
                return item is { Kind: ItemKind.Window } ? Out(state, new LauncherEffect.Act(item.Id, "close")) : Out(state);
            case "forgetClip":
                return state.Armed && item is { Kind: ItemKind.Clip } ? Out(state, new LauncherEffect.Act(item.Id, "delete")) : Out(state);
            case "copyAlt":
                return ResultValue(item) is { } value ? Out(state, new LauncherEffect.CopyText(value)) : Out(state);
            case "copyPath":
                return item is not null && item.Id.StartsWith("file:", StringComparison.Ordinal) ? Out(state, new LauncherEffect.CopyPath(item.Id)) : Out(state);
            case "openSettings":
                return Out(state, new LauncherEffect.OpenSettings("general"));
            case "pin":
                return item is not null && IsPinnable(item) ? Out(state, new LauncherEffect.TogglePin(item.Id)) : Out(state);
            default:
                var target = ModeTable.All.Where(mode => id == $"go:{Shortcuts.GoId(mode)}").Select(mode => (Mode?)mode).FirstOrDefault();
                return target is { } go ? GoMode(state, go) : Out(state);
        }
    }

    /// <summary>True for rows that can be pinned: apps, and files or folders (the ids frecency records).</summary>
    private static bool IsPinnable(Item item) =>
        item.Id.StartsWith("app:", StringComparison.Ordinal) || item.Id.StartsWith("file:", StringComparison.Ordinal);

    // Outcomes and home

    private static LauncherResult OnOutcome(LauncherState state, string commandId, Outcome outcome) => outcome switch
    {
        Outcome.NeedsConfirm confirm => Out(state with { PendingConfirm = new PendingConfirm(commandId, confirm.Token) }),
        Outcome.ShowItems show => Out(state with { Items = show.Items, Selected = 0, PendingConfirm = null, Armed = false }),
        Outcome.HideLauncher => Out(state with { PendingConfirm = null }, new LauncherEffect.Hide()),
        _ => Out(state with { PendingConfirm = null }),
    };

    private static LauncherResult OnHomeLoaded(LauncherState state, IReadOnlyList<Item> home, IReadOnlyList<string> pins)
    {
        var next = state with { Home = home, Pins = pins, HomeReady = true };
        if (!IsHome(state))
        {
            return Out(next);
        }

        // Follow the selected item when a pin moves it; else keep the index, clamped.
        var keptId = state.Selected >= 0 && state.Selected < state.Items.Count ? state.Items[state.Selected].Id : null;
        var at = home.ToList().FindIndex(item => item.Id == keptId);
        return Out(next with { Items = home, Selected = at >= 0 ? at : Math.Min(state.Selected, Math.Max(0, home.Count - 1)) });
    }
}
