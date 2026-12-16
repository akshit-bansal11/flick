using Flick.Platform;

namespace Flick;

public class InstanceSocketTests
{
    [Theory]
    [InlineData("toggle", "Toggle")]
    [InlineData("TOGGLE\n", "Toggle")]
    [InlineData(" show ", "Show")]
    [InlineData("quit", "Quit")]
    [InlineData("", "None")]
    [InlineData("rm -rf", "None")]
    [InlineData("snip shot", "SnipShot")]
    [InlineData("snip colour\n", "SnipColour")]
    [InlineData("snip moon", "None")]
    [InlineData(null, "None")]
    public void ParseReadsOneLine(string? line, string expected) => Assert.Equal(Enum.Parse<Command>(expected), InstanceSocket.Parse(line));

    [Theory]
    [InlineData("Toggle")]
    [InlineData("Show")]
    [InlineData("Quit")]
    [InlineData("SnipText")]
    [InlineData("SnipAiVideo")]
    public void LineRoundTrips(string name)
    {
        var command = Enum.Parse<Command>(name);

        Assert.Equal(command, InstanceSocket.Parse(InstanceSocket.Line(command)));
    }

    [Fact]
    public void NothingListeningMeansSendFails()
    {
        using var folder = new TempFolder();

        Assert.False(InstanceSocket.Send(folder.File("flick.sock"), Command.Toggle));
    }

    [Fact]
    public void TheListenerHearsWhatASecondProcessSends()
    {
        using var folder = new TempFolder();
        var path = folder.File("flick.sock");
        using var heard = new ManualResetEventSlim();
        Command received = Command.None;

        using var instance = InstanceSocket.Listen(
            path,
            command =>
            {
                received = command;
                heard.Set();
            });

        Assert.NotNull(instance);
        Assert.True(InstanceSocket.Send(path, Command.Toggle));
        Assert.True(
            heard.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken),
            "the command did not arrive");
        Assert.Equal(Command.Toggle, received);
    }

    [Fact]
    public void ASecondListenerOnTheSamePathIsRefused()
    {
        using var folder = new TempFolder();
        var path = folder.File("flick.sock");

        using var first = InstanceSocket.Listen(path, _ => { });

        Assert.NotNull(first);
        Assert.Null(InstanceSocket.Listen(path, _ => { }, out var alreadyRunning));
        Assert.True(alreadyRunning);
    }

    [Fact]
    public void AStaleSocketFileIsReplaced()
    {
        using var folder = new TempFolder();
        var path = folder.File("flick.sock");
        File.WriteAllText(path, "left by a crashed copy");

        using var instance = InstanceSocket.Listen(path, _ => { });

        Assert.NotNull(instance);
    }

    [Fact]
    public void TheSocketIsPrivateToItsOwner()
    {
        using var folder = new TempFolder();
        var path = folder.File("flick.sock");

        using var instance = InstanceSocket.Listen(path, _ => { });

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
    }
}
