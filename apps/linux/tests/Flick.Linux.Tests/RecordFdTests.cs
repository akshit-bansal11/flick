using System.Diagnostics;
using System.Globalization;
using Flick.Platform;

namespace Flick;

/// <summary>Handing the PipeWire fd to the encoder (cleared close-on-exec), and the backend per session.</summary>
public class RecordFdTests
{
    [Fact]
    public async Task AnInheritedFdIsOpenInTheChildAtTheSameNumber()
    {
        var path = Path.GetTempFileName();
        try
        {
            using var handle = File.OpenHandle(path);
            Assert.True(Fd.ClosesOnExec(handle));
            Assert.Equal(1, await ChildSees(Fd.Number(handle)));

            Assert.True(Fd.Inherit(handle));
            Assert.False(Fd.ClosesOnExec(handle));
            Assert.Equal(0, await ChildSees(Fd.Number(handle)));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void EachSessionGetsItsBackend()
    {
        Assert.IsType<FfmpegRecorder>(Recorders.For(SessionKind.X11));
        Assert.IsType<GstRecorder>(Recorders.For(SessionKind.Wayland));
        Assert.Null(Recorders.For(SessionKind.Unknown));
    }

    // Exit 0 when the child has descriptor fd open, 1 when not.
    private static async Task<int> ChildSees(int fd)
    {
        ProcessStartInfo info = new("sh") { UseShellExecute = false };
        string[] arguments = ["-c", "[ -e /proc/self/fd/$1 ] && exit 0 || exit 1", "sh", fd.ToString(CultureInfo.InvariantCulture)];
        foreach (var argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        using var child = Process.Start(info)!;
        await child.WaitForExitAsync(TestContext.Current.CancellationToken);
        return child.ExitCode;
    }
}
