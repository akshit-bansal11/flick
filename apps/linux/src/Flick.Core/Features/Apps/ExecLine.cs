using System.Text;

namespace Flick;

/// <summary>What launching an app runs: the argument list, the working directory, or why it cannot be launched.</summary>
internal sealed record LaunchPlan(IReadOnlyList<string>? Argv, string? WorkingDirectory, string? Error);

/// <summary>
/// The <c>Exec</c> key as the Desktop Entry Specification defines it: quoting removed, then field codes expanded, into an argument
/// list. Nothing here builds a shell command line.
/// </summary>
internal static class ExecLine
{
    /// <summary>
    /// The terminals tried for a <c>Terminal=true</c> app after <c>$TERMINAL</c>, in order, each with the flag that makes it run the
    /// rest of the line (empty: the program follows directly). Debian's alternative first, then the common desktops' own terminals.
    /// </summary>
    internal static readonly (string Program, string Flag)[] Terminals =
    [
        ("xdg-terminal-exec", string.Empty),
        ("x-terminal-emulator", "-e"),
        ("gnome-terminal", "--"),
        ("konsole", "-e"),
        ("xfce4-terminal", "-x"),
        ("kitty", string.Empty),
        ("alacritty", "-e"),
        ("foot", string.Empty),
        ("xterm", "-e"),
    ];

    /// <summary>The message when a terminal app has no terminal to run in.</summary>
    public const string NeedsTerminal = "This app needs a terminal";

    /// <summary>The arguments of <paramref name="exec"/> with quoting removed, or null when a quote is never closed.</summary>
    public static List<string>? Split(string exec)
    {
        List<string> args = [];
        StringBuilder current = new();
        var inArg = false;
        var quoted = false;
        for (var i = 0; i < exec.Length; i++)
        {
            var c = exec[i];
            if (quoted)
            {
                if (c == '"')
                {
                    quoted = false;
                }
                else if (c == '\\' && i + 1 < exec.Length && exec[i + 1] is '"' or '`' or '$' or '\\')
                {
                    current.Append(exec[++i]);
                }
                else
                {
                    current.Append(c);
                }
            }
            else if (c == '"')
            {
                quoted = true;
                inArg = true;
            }
            else if (c is ' ' or '\t' or '\n')
            {
                if (inArg)
                {
                    args.Add(current.ToString());
                    current.Clear();
                    inArg = false;
                }
            }
            else
            {
                current.Append(c);
                inArg = true;
            }
        }

        if (quoted)
        {
            return null;
        }

        if (inArg)
        {
            args.Add(current.ToString());
        }

        return args;
    }

    /// <summary>
    /// The argument list for launching <paramref name="app"/> with no files: quoting removed, <c>%f %F %u %U</c> and the deprecated codes
    /// dropped, <c>%i</c> as <c>--icon name</c>, <c>%c</c> the name, <c>%k</c> the file, <c>%%</c> a percent sign. Null when the command
    /// is empty or a quote is open. A field code the spec does not list is dropped and reported to <paramref name="warn"/>.
    /// </summary>
    public static List<string>? Argv(DesktopApp app, Action<string>? warn = null)
    {
        if (Split(app.Exec) is not { Count: > 0 } words)
        {
            return null;
        }

        List<string> argv = [];
        foreach (var word in words)
        {
            if (word == "%i")
            {
                if (!string.IsNullOrEmpty(app.Icon))
                {
                    argv.Add("--icon");
                    argv.Add(app.Icon);
                }

                continue;
            }

            var expanded = Expand(word, app, warn);
            if (expanded.Length > 0 || word.Length == 0)
            {
                argv.Add(expanded);
            }
        }

        return argv.Count == 0 ? null : argv;
    }

    /// <summary>
    /// What launching <paramref name="app"/> runs, wrapped in a terminal when it wants one: <paramref name="preferred"/> (the user's
    /// <c>$TERMINAL</c>) first, then <see cref="Terminals"/>, the first that <paramref name="onPath"/> finds. Never through a shell.
    /// </summary>
    public static LaunchPlan Plan(DesktopApp app, Func<string, bool> onPath, Action<string>? warn = null, string? preferred = null)
    {
        if (Argv(app, warn) is not { } argv)
        {
            return new LaunchPlan(null, null, $"Flick cannot read the command of {app.Name}");
        }

        if (!app.Terminal)
        {
            return new LaunchPlan(argv, app.WorkingDirectory, null);
        }

        // $TERMINAL is a program name or path; one of the known terminals gets its own flag, any other the common -e.
        List<(string Program, string Flag)> candidates = [.. Terminals];
        if (preferred?.Trim() is { Length: > 0 } own)
        {
            var known = Array.Find(Terminals, t => t.Program == Path.GetFileName(own));
            candidates.Insert(0, (own, known.Program is null ? "-e" : known.Flag));
        }

        foreach (var (program, flag) in candidates)
        {
            if (onPath(program))
            {
                return new LaunchPlan(flag.Length == 0 ? [program, .. argv] : [program, flag, .. argv], app.WorkingDirectory, null);
            }
        }

        return new LaunchPlan(null, null, NeedsTerminal);
    }

    private static string Expand(string word, DesktopApp app, Action<string>? warn)
    {
        if (!word.Contains('%', StringComparison.Ordinal))
        {
            return word;
        }

        StringBuilder result = new();
        for (var i = 0; i < word.Length; i++)
        {
            if (word[i] != '%')
            {
                result.Append(word[i]);
                continue;
            }

            if (++i >= word.Length)
            {
                warn?.Invoke($"{app.Id}: a lone % at the end of Exec was ignored");
                break;
            }

            switch (word[i])
            {
                case '%':
                    result.Append('%');
                    break;
                case 'c':
                    result.Append(app.Name);
                    break;
                case 'k':
                    result.Append(app.FilePath);
                    break;
                case 'i':
                    result.Append(app.Icon);
                    break;
                case 'f' or 'F' or 'u' or 'U' or 'd' or 'D' or 'n' or 'N' or 'v' or 'm':
                    break;
                default:
                    warn?.Invoke($"{app.Id}: the Exec field code %{word[i]} is not in the Desktop Entry spec and was ignored");
                    break;
            }
        }

        return result.ToString();
    }
}
