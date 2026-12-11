using System.Net.Sockets;
using System.Text;

namespace Flick.Platform;

/// <summary>What a second <c>flick</c> process asks the running one to do.</summary>
internal enum Command
{
    /// <summary>Nothing recognised.</summary>
    None,

    /// <summary>Show the bar if hidden, hide it if shown (<c>flick --toggle</c>).</summary>
    Toggle,

    /// <summary>Show the bar (a second plain launch).</summary>
    Show,

    /// <summary>Quit the running copy.</summary>
    Quit,
}

/// <summary>
/// One copy per user: a Unix socket in <see cref="Xdg.RuntimeFolder"/>, mode 0600. The running copy listens; a second launch, or
/// <c>flick --toggle</c>, connects and sends one command line. A socket file nobody answers on is stale and is replaced.
/// </summary>
internal sealed class InstanceSocket : IDisposable
{
    private const string FileName = "flick.sock";
    private static readonly TimeSpan ReadDeadline = TimeSpan.FromSeconds(1);

    private readonly Socket listener;
    private readonly string path;
    private readonly Action<Command> onCommand;

    private InstanceSocket(Socket listener, string path, Action<Command> onCommand)
    {
        this.listener = listener;
        this.path = path;
        this.onCommand = onCommand;
    }

    /// <summary>The socket's path for the current user.</summary>
    public static string DefaultPath => Path.Combine(Xdg.RuntimeFolder, FileName);

    /// <summary>The command a line names: <c>toggle</c>, <c>show</c> or <c>quit</c>, ignoring case and surrounding space; anything else is <see cref="Command.None"/>.</summary>
    public static Command Parse(string? line) => line?.Trim().ToLowerInvariant() switch
    {
        "toggle" => Command.Toggle,
        "show" => Command.Show,
        "quit" => Command.Quit,
        _ => Command.None,
    };

    /// <summary>The line that sends <paramref name="command"/>, with its newline.</summary>
    public static string Line(Command command) => command switch
    {
        Command.Toggle => "toggle\n",
        Command.Show => "show\n",
        Command.Quit => "quit\n",
        _ => "\n",
    };

    /// <summary>
    /// Starts listening at <paramref name="path"/> and calls <paramref name="onCommand"/> (on a background thread) for each command.
    /// Null when another copy already answers there, or when the socket cannot be made.
    /// </summary>
    public static InstanceSocket? Listen(string path, Action<Command> onCommand)
    {
        if (Send(path, Command.None))
        {
            return null;
        }

        try
        {
            Xdg.EnsureFolder(Path.GetDirectoryName(path) ?? Xdg.RuntimeFolder);
            File.Delete(path);
            var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            socket.Bind(new UnixDomainSocketEndPoint(path));
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            socket.Listen(4);
            var instance = new InstanceSocket(socket, path, onCommand);
            new Thread(instance.Accept) { IsBackground = true, Name = "flick-instance" }.Start();
            return instance;
        }
        catch (Exception e) when (e is SocketException or IOException or UnauthorizedAccessException)
        {
            Log.Write($"The single-instance socket could not be made: {e.Message}");
            return null;
        }
    }

    /// <summary>Sends <paramref name="command"/> to the copy listening at <paramref name="path"/>. False when none answers.</summary>
    public static bool Send(string path, Command command)
    {
        try
        {
            using var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            socket.Connect(new UnixDomainSocketEndPoint(path));
            if (command != Command.None)
            {
                socket.Send(Encoding.ASCII.GetBytes(Line(command)));
            }

            return true;
        }
        catch (Exception e) when (e is SocketException or IOException)
        {
            return false;
        }
    }

    /// <summary>Stops listening and removes the socket file.</summary>
    public void Dispose()
    {
        listener.Dispose();
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write($"The single-instance socket file could not be removed: {e.Message}");
        }
    }

    private void Accept()
    {
        while (true)
        {
            try
            {
                using var client = listener.Accept();
                client.ReceiveTimeout = (int)ReadDeadline.TotalMilliseconds;
                var buffer = new byte[32];
                var read = client.Receive(buffer);
                var command = Parse(Encoding.ASCII.GetString(buffer, 0, read));
                if (command != Command.None)
                {
                    onCommand(command);
                }
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            catch (SocketException e) when (e.SocketErrorCode == SocketError.Interrupted || e.SocketErrorCode == SocketError.TimedOut)
            {
                // A peer that connected and said nothing, or an interrupted call: take the next one.
            }
            catch (SocketException e)
            {
                Log.Write($"The single-instance socket stopped: {e.Message}");
                return;
            }
        }
    }
}
