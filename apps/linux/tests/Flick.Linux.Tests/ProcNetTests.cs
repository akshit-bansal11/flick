using Flick.Platform;

namespace Flick;

public class ProcNetTests
{
    private const string Header = "  sl  local_address rem_address   st tx_queue rx_queue tr tm->when retrnsmt   uid  timeout inode\n";

    private const string Tcp = Header
        + "   0: 0100007F:0BB8 00000000:0000 0A 00000000:00000000 00:00000000 00000000  1000        0 12345 1 0000000000000000 100 0 0 10 0\n"
        + "   1: 0F02000A:C350 0100007F:0BB8 01 00000000:00000000 02:000A7214 00000000  1000        0 67890 2 0000000000000000 20 4 30 10 -1\n"
        + "   2: 00000000:0016 00000000:0000 0A 00000000:00000000 00:00000000 00000000     0        0 11111 1 0000000000000000 100 0 0 10 0\n"
        + "   3: 0100007F:0BB8 0100007F:D2F0 06 00000000:00000000 03:0000A5B8 00000000     0        0 0 3 0000000000000000\n"
        + "short line\n"
        + "\n"
        + "   4: nonsense 00000000:0000 0A 00000000:00000000 00:00000000 00000000     0        0 5 1\n";

    private const string Tcp6 = Header
        + "   0: 00000000000000000000000001000000:1F90 00000000000000000000000000000000:0000 0A 00000000:00000000 00:00000000 00000000  1000        0 22222 1 0000000000000000 100 0 0 10 0\n";

    private const string Udp = Header
        + "   5: 0100007F:14E9 00000000:0000 07 00000000:00000000 00:00000000 00000000  1000        0 33333 2 0000000000000000 0\n";

    [Fact]
    public void TcpLinesAreReadAndOddOnesSkipped()
    {
        var sockets = ProcNet.ParseSockets(Tcp, udp: false);

        Assert.Equal(4, sockets.Count);
        Assert.Equal("127.0.0.1", sockets[0].Address.ToString());
        Assert.Equal(3000, sockets[0].Port);
        Assert.Equal(SocketEntry.Listen, sockets[0].State);
        Assert.Equal(12345, sockets[0].Inode);
        Assert.Equal("TCP 127.0.0.1:3000 LISTEN", sockets[0].Describe());
        Assert.Equal("TCP 10.0.2.15:50000 ESTABLISHED", sockets[1].Describe());
        Assert.Equal("TCP 0.0.0.0:22 LISTEN", sockets[2].Describe());
        Assert.Equal("TCP 127.0.0.1:3000 TIME_WAIT", sockets[3].Describe());
        Assert.Equal(0, sockets[3].Inode);
    }

    [Fact]
    public void Ipv6AddressesAreReadWordByWord()
    {
        var socket = Assert.Single(ProcNet.ParseSockets(Tcp6, udp: false));

        Assert.Equal("::1", socket.Address.ToString());
        Assert.Equal("TCP [::1]:8080 LISTEN", socket.Describe());
    }

    [Fact]
    public void UdpSocketsDescribeWithoutAState()
    {
        var socket = Assert.Single(ProcNet.ParseSockets(Udp, udp: true));

        Assert.Equal("UDP 127.0.0.1:5353", socket.Describe());
    }

    [Theory]
    [InlineData("0100007F")]
    [InlineData("0100007F:ZZZZ")]
    [InlineData(":0BB8")]
    [InlineData("0100:0BB8")]
    public void AnEndpointOfAnotherShapeIsNull(string text) => Assert.Null(ProcNet.ParseEndpoint(text));

    [Fact]
    public void WithNoPortTheListenersAndAllUdpSocketsAreWanted()
    {
        var all = ProcNet.ParseSockets(Tcp, false).Concat(ProcNet.ParseSockets(Udp, true)).ToList();

        Assert.Equal([12345L, 11111L, 33333L], ProcNet.Wanted(all, null).Select(s => s.Inode));
    }

    [Fact]
    public void WithAPortEverySocketOnThatLocalPortIsWanted()
    {
        var all = ProcNet.ParseSockets(Tcp, false);

        Assert.Equal([12345L, 0L], ProcNet.Wanted(all, 3000).Select(s => s.Inode));
        Assert.Empty(ProcNet.Wanted(all, 9));
    }

    [Theory]
    [InlineData("socket:[12345]", 12345L)]
    [InlineData("socket:[0]", 0L)]
    public void ASocketLinkNamesItsInode(string link, long expected) => Assert.Equal(expected, ProcNet.SocketInode(link));

    [Theory]
    [InlineData("pipe:[12345]")]
    [InlineData("/dev/null")]
    [InlineData("socket:[x]")]
    [InlineData("socket:[]")]
    [InlineData("socket:[1")]
    [InlineData(null)]
    public void AnyOtherLinkIsNotASocket(string? link) => Assert.Null(ProcNet.SocketInode(link));

    [Fact]
    public void ResidentMemoryCountsPages()
    {
        Assert.Equal(250UL * 4096, ProcNet.ResidentBytes("1000 250 100 3 0 400 0", 4096));
        Assert.Equal(0UL, ProcNet.ResidentBytes("junk", 4096));
    }

    [Fact]
    public void StartTimeIsCountedAfterTheLastParenthesis()
    {
        const string Stat = "1234 (my (odd) name) S 1 1234 1234 0 -1 4194560 100 0 0 0 5 3 0 0 20 0 1 0 987654 12345678 250 18446744073709551615 1 1";

        Assert.Equal(987654UL, ProcNet.StartTicks(Stat));
        Assert.Null(ProcNet.StartTicks("no parenthesis"));
        Assert.Null(ProcNet.StartTicks("1 (a) S 1 2"));
    }

    [Fact]
    public void UptimeIsBootTimeMinusStartTime()
    {
        Assert.Equal(4000UL, ProcNet.UpSeconds("5000.55 12000.00\n", 100000));
        Assert.Equal(0UL, ProcNet.UpSeconds("5000.55 12000.00", 987654));
        Assert.Equal(0UL, ProcNet.UpSeconds("junk", 1));
    }

    [Fact]
    public void ACommandLineIsOneLine() => Assert.Equal("node server.js --port 3000", ProcNet.CommandLine("node\0server.js\0--port\03000\0"));

    [Theory]
    // "|" stands for the NUL that separates a command line's arguments, which would not survive a test report.
    [InlineData("gnome-terminal-", "/usr/libexec/gnome-terminal-server|", "gnome-terminal-server")]
    [InlineData("bash", "bash|-l|", "bash")]
    [InlineData("python3", "/usr/bin/python3|x.py|", "python3")]
    [InlineData("node", "", "node")]
    [InlineData("code", "/opt/other/tool|", "code")]
    public void TheCutCommNameIsCompletedFromTheCommandLine(string comm, string cmdline, string expected) =>
        Assert.Equal(expected, ProcNet.DisplayName(comm + "\n", cmdline.Replace('|', '\0')));

    [Fact]
    public void TheOwnerIsTheEffectiveUserId()
    {
        Assert.Equal(1001U, ProcNet.OwnerOf("Name:\tx\nUid:\t1000\t1001\t1000\t1000\nGid:\t1000\t1000\t1000\t1000\n"));
        Assert.Null(ProcNet.OwnerOf("Name:\tx\n"));
        Assert.Null(ProcNet.OwnerOf("Uid:\t1000\n"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public void NoSignalGoesToAProcessGroupOrInit(int pid) => Assert.Equal(KillResult.Failed, ProcNet.Terminate(pid));
}
