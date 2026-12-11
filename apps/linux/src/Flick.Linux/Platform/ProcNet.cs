using System.Globalization;
using System.Net;
using System.Runtime.InteropServices;
using Flick.Native;

namespace Flick.Platform;

/// <summary>One line of <c>/proc/net/{tcp,tcp6,udp,udp6}</c>.</summary>
/// <param name="Udp">True for a UDP socket.</param>
/// <param name="Address">Local address.</param>
/// <param name="Port">Local port.</param>
/// <param name="State">The kernel's state number (<c>0A</c> is LISTEN for TCP).</param>
/// <param name="Inode">The socket's inode, which <c>/proc/&lt;pid&gt;/fd</c> names as <c>socket:[inode]</c>; 0 for a socket no process holds.</param>
internal sealed record SocketEntry(bool Udp, IPAddress Address, int Port, int State, long Inode)
{
    /// <summary>The state number of a listening TCP socket.</summary>
    public const int Listen = 0x0A;

    /// <summary>The row text, such as <c>TCP 127.0.0.1:3000 LISTEN</c> or <c>UDP [::1]:5353</c>.</summary>
    public string Describe()
    {
        var host = Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 ? $"[{Address}]" : Address.ToString();
        return Udp
            ? string.Create(CultureInfo.InvariantCulture, $"UDP {host}:{Port}")
            : string.Create(CultureInfo.InvariantCulture, $"TCP {host}:{Port} {StateName(State)}");
    }

    private static string StateName(int state) => state switch
    {
        0x01 => "ESTABLISHED",
        0x02 => "SYN_SENT",
        0x03 => "SYN_RECV",
        0x04 => "FIN_WAIT1",
        0x05 => "FIN_WAIT2",
        0x06 => "TIME_WAIT",
        0x07 => "CLOSE",
        0x08 => "CLOSE_WAIT",
        0x09 => "LAST_ACK",
        0x0A => "LISTEN",
        0x0B => "CLOSING",
        _ => "UNKNOWN",
    };
}

/// <summary>
/// What <c>/proc</c> says about sockets and processes, as pure functions of the files' text, and the reader that applies them. Own
/// processes only: another user's <c>/proc/&lt;pid&gt;/fd</c> is not readable, so its sockets have no owner here.
/// </summary>
internal static class ProcNet
{
    // USER_HZ, the unit of /proc/<pid>/stat's start time. It is 100 on every Linux build in use (sysconf(_SC_CLK_TCK) answers it).
    // ponytail: assumed, not asked; a kernel with another USER_HZ shows a wrong "up" time and nothing else.
    private const int ClockTicks = 100;

    private static readonly char[] Blank = [' ', '\t'];

    /// <summary>The sockets of one <c>/proc/net/tcp</c>-style file (<paramref name="udp"/> for the UDP files). A line of any other shape is skipped.</summary>
    public static IReadOnlyList<SocketEntry> ParseSockets(string text, bool udp)
    {
        List<SocketEntry> sockets = [];
        foreach (var line in text.Split('\n').Skip(1))
        {
            var fields = line.Split(Blank, StringSplitOptions.RemoveEmptyEntries);
            var endpoint = fields.Length < 10 ? null : ParseEndpoint(fields[1]);
            if (endpoint is null
                || !int.TryParse(fields[3], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var state)
                || !long.TryParse(fields[9], NumberStyles.None, CultureInfo.InvariantCulture, out var inode))
            {
                continue;
            }

            sockets.Add(new SocketEntry(udp, endpoint.Value.Address, endpoint.Value.Port, state, inode));
        }

        return sockets;
    }

    /// <summary>
    /// <c>0100007F:0BB8</c> is 127.0.0.1 port 3000: the address is the kernel's in-memory 32-bit words printed in hex (four of them for IPv6), so on a
    /// little-endian machine each word's bytes come out reversed. Null when the text is neither shape.
    /// </summary>
    public static (IPAddress Address, int Port)? ParseEndpoint(string endpoint)
    {
        var colon = endpoint.IndexOf(':', StringComparison.Ordinal);
        if (colon <= 0 || !int.TryParse(endpoint[(colon + 1)..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var port))
        {
            return null;
        }

        var hex = endpoint[..colon];
        if (hex.Length is not (8 or 32))
        {
            return null;
        }

        List<byte> bytes = [];
        for (var at = 0; at < hex.Length; at += 8)
        {
            if (!uint.TryParse(hex.AsSpan(at, 8), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var word))
            {
                return null;
            }

            bytes.AddRange(BitConverter.GetBytes(word));
        }

        return (new IPAddress(bytes.ToArray()), port);
    }

    /// <summary>The number in the <c>socket:[12345]</c> a <c>/proc/&lt;pid&gt;/fd</c> link points at; null for any other link.</summary>
    public static long? SocketInode(string? linkTarget)
    {
        const string Head = "socket:[";
        return linkTarget is not null
            && linkTarget.StartsWith(Head, StringComparison.Ordinal)
            && linkTarget.EndsWith(']')
            && long.TryParse(linkTarget.AsSpan(Head.Length, linkTarget.Length - Head.Length - 1), NumberStyles.None, CultureInfo.InvariantCulture, out var inode)
                ? inode
                : null;
    }

    /// <summary>Resident bytes from <c>/proc/&lt;pid&gt;/statm</c> (its second field counts pages); 0 when it does not read.</summary>
    public static ulong ResidentBytes(string statm, int pageSize)
    {
        var fields = statm.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return fields.Length >= 2 && ulong.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out var pages) ? pages * (ulong)pageSize : 0;
    }

    /// <summary>The process start time in clock ticks after boot: field 22 of <c>/proc/&lt;pid&gt;/stat</c>, counted after the last <c>)</c> because the command name before it may hold spaces and parentheses. Null when it does not parse.</summary>
    public static ulong? StartTicks(string stat)
    {
        var close = stat.LastIndexOf(')');
        if (close < 0)
        {
            return null;
        }

        // After the ")" come the fields from the 3rd (state) on, so the 22nd is the 20th of those.
        var fields = stat[(close + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return fields.Length >= 20 && ulong.TryParse(fields[19], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks) ? ticks : null;
    }

    /// <summary>Whole seconds a process has run, from its start time and <c>/proc/uptime</c>'s first number (seconds since boot).</summary>
    public static ulong UpSeconds(string uptime, ulong startTicks)
    {
        var first = uptime.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (first is null || !double.TryParse(first, NumberStyles.Float, CultureInfo.InvariantCulture, out var boot) || boot < 0)
        {
            return 0;
        }

        var seconds = boot - ((double)startTicks / ClockTicks);
        return seconds > 0 ? (ulong)seconds : 0;
    }

    /// <summary><c>/proc/&lt;pid&gt;/cmdline</c> (arguments separated by NUL) as one line.</summary>
    public static string CommandLine(string cmdline) => cmdline.Replace('\0', ' ').Trim();

    /// <summary>
    /// The name shown for a process: <c>comm</c> is cut at 15 characters, so when the first word of the command line (its file name) starts
    /// with it, that longer name is shown instead.
    /// </summary>
    public static string DisplayName(string comm, string cmdline)
    {
        var name = comm.Trim();
        var first = cmdline.Split('\0')[0];
        var file = first.Length > 0 ? Path.GetFileName(first) : string.Empty;
        return file.Length > name.Length && file.StartsWith(name, StringComparison.Ordinal) ? file : name;
    }

    /// <summary>The effective user id from <c>/proc/&lt;pid&gt;/status</c>'s <c>Uid:</c> line (real, effective, saved, filesystem); null when absent.</summary>
    public static uint? OwnerOf(string status)
    {
        foreach (var line in status.Split('\n'))
        {
            if (line.StartsWith("Uid:", StringComparison.Ordinal))
            {
                var fields = line[4..].Split(Blank, StringSplitOptions.RemoveEmptyEntries);
                return fields.Length >= 2 && uint.TryParse(fields[1], NumberStyles.None, CultureInfo.InvariantCulture, out var uid) ? uid : null;
            }
        }

        return null;
    }

    /// <summary>
    /// The sockets a lookup wants: the listening ones, plus every UDP socket, when no port is given (<c>port</c>); every socket on that local
    /// port otherwise (<c>port 3000</c>).
    /// </summary>
    public static IEnumerable<SocketEntry> Wanted(IEnumerable<SocketEntry> sockets, int? port) =>
        sockets.Where(s => port is { } wanted ? s.Port == wanted : s.Udp || s.State == SocketEntry.Listen);

    /// <summary>Reads the four socket tables.</summary>
    public static List<SocketEntry> ReadSockets()
    {
        List<SocketEntry> all = [];
        foreach (var (file, udp) in new[] { ("tcp", false), ("tcp6", false), ("udp", true), ("udp6", true) })
        {
            try
            {
                all.AddRange(ParseSockets(File.ReadAllText("/proc/net/" + file), udp));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // IPv6 may be off: that table is simply missing.
                Log.Write($"/proc/net/{file} could not be read: {e.GetType().Name}");
            }
        }

        return all;
    }

    /// <summary>The pid of every own process that holds one of <paramref name="inodes"/>, with the sockets it holds.</summary>
    public static Dictionary<int, List<SocketEntry>> Owners(IReadOnlyDictionary<long, SocketEntry> inodes)
    {
        Dictionary<int, List<SocketEntry>> owners = [];
        foreach (var pid in Pids())
        {
            try
            {
                foreach (var fd in Directory.EnumerateFileSystemEntries($"/proc/{pid}/fd"))
                {
                    if (SocketInode(new FileInfo(fd).LinkTarget) is { } inode && inodes.TryGetValue(inode, out var socket))
                    {
                        if (!owners.TryGetValue(pid, out var held))
                        {
                            held = [];
                            owners[pid] = held;
                        }

                        held.Add(socket);
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Another user's process, or one that just ended: not ours to list.
            }
        }

        return owners;
    }

    /// <summary>The numeric entries of <c>/proc</c>.</summary>
    public static IEnumerable<int> Pids()
    {
        foreach (var dir in Directory.EnumerateDirectories("/proc"))
        {
            if (int.TryParse(Path.GetFileName(dir), NumberStyles.None, CultureInfo.InvariantCulture, out var pid))
            {
                yield return pid;
            }
        }
    }

    /// <summary>Reads one process; null when it is gone or unreadable.</summary>
    public static ProcRow? ReadProcess(int pid, IReadOnlyList<string> connections)
    {
        try
        {
            var folder = $"/proc/{pid}/";
            var cmdline = File.ReadAllText(folder + "cmdline");
            var name = DisplayName(File.ReadAllText(folder + "comm"), cmdline);
            var memory = ResidentBytes(File.ReadAllText(folder + "statm"), Environment.SystemPageSize);
            var up = StartTicks(File.ReadAllText(folder + "stat")) is { } ticks ? UpSeconds(File.ReadAllText("/proc/uptime"), ticks) : 0;
            return new ProcRow(pid, name, memory, up, CommandLine(cmdline), connections);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>True when <paramref name="pid"/> belongs to this user.</summary>
    public static bool IsMine(int pid)
    {
        try
        {
            return OwnerOf(File.ReadAllText($"/proc/{pid}/status")) == Libc.EffectiveUserId();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Asks a process of this user to end (SIGTERM). Never for pid below 2: 0 and -1 would reach a whole group, 1 is init.</summary>
    public static KillResult Terminate(int pid)
    {
        const int SigTerm = 15;
        const int NotPermitted = 1;
        const int NoSuchProcess = 3;
        if (pid < 2)
        {
            return KillResult.Failed;
        }

        if (Libc.Kill(pid, SigTerm) == 0)
        {
            return KillResult.Done;
        }

        return Marshal.GetLastPInvokeError() switch
        {
            NotPermitted => KillResult.Denied,
            NoSuchProcess => KillResult.Gone,
            _ => KillResult.Failed,
        };
    }
}

/// <summary>Ports and processes from <c>/proc</c>. Every lookup blocks on the disk, so each goes to the pool.</summary>
internal sealed class LinuxPortsOs : IPortsOs
{
    /// <inheritdoc />
    public Task<IReadOnlyList<ProcRow>> ByPort(int? port, CancellationToken cancellationToken) => Task.Run(
        () =>
        {
            var wanted = ProcNet.Wanted(ProcNet.ReadSockets(), port).Where(s => s.Inode != 0).DistinctBy(s => s.Inode).ToDictionary(s => s.Inode);
            var rows = ProcNet.Owners(wanted)
                .Select(owner => ProcNet.ReadProcess(owner.Key, [.. owner.Value.Select(s => s.Describe()).Distinct()]))
                .OfType<ProcRow>()
                .ToList();
            return (IReadOnlyList<ProcRow>)rows;
        },
        cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<ProcRow>> ByName(string needle, CancellationToken cancellationToken) => Task.Run(
        () =>
        {
            List<ProcRow> rows = [];
            foreach (var pid in ProcNet.Pids())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (Matches(pid, needle) && ProcNet.IsMine(pid) && ProcNet.ReadProcess(pid, []) is { } row)
                {
                    rows.Add(row);
                }
            }

            return (IReadOnlyList<ProcRow>)rows;
        },
        cancellationToken);

    /// <inheritdoc />
    public Task<KillResult> Kill(int pid, CancellationToken cancellationToken) => Task.Run(() => ProcNet.Terminate(pid), cancellationToken);

    private static bool Matches(int pid, string needle)
    {
        try
        {
            return File.ReadAllText($"/proc/{pid}/comm").Contains(needle, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
