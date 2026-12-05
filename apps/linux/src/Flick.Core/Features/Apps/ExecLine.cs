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
    /// <summary>The terminal wrapper: <c>x-terminal-emulator -e program args</c>.</summary>
    public const string Terminal = "x-terminal-emulator";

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
    /// is empty, a quote is open or a field code is not one the spec lists.
    /// </summary>
    public static List<string>? Argv(DesktopApp app)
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

            if (Expand(word, app) is not { } expanded)
            {
                return null;
            }

            if (expanded.Length > 0 || word.Length == 0)
            {
                argv.Add(expanded);
            }
        }

        return argv.Count == 0 ? null : argv;
    }

    /// <summary>What launching <paramref name="app"/> runs, wrapped in a terminal when it wants one and <paramref name="onPath"/> finds one.</summary>
    public static LaunchPlan Plan(DesktopApp app, Func<string, bool> onPath)
    {
        if (Argv(app) is not { } argv)
        {
            return new LaunchPlan(null, null, $"Flick cannot read the command of {app.Name}");
        }

        if (!app.Terminal)
        {
            return new LaunchPlan(argv, app.WorkingDirectory, null);
        }

        return onPath(Terminal)
            ? new LaunchPlan([Terminal, "-e", .. argv], app.WorkingDirectory, null)
            : new LaunchPlan(null, null, NeedsTerminal);
    }

    private static string? Expand(string word, DesktopApp app)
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
                return null;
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
                    return null;
            }
        }

        return result.ToString();
    }
}
