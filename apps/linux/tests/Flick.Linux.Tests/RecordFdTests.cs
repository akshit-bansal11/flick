using System.Diagnostics;
using System.Globalization;
using Flick.Platform;
using Microsoft.Win32.SafeHandles;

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
    public void SourcesAndArgumentsComeBeforeTheFdIsMadeInheritableAndOnlyACopyIsHandedOver()
    {
        var path = Path.GetTempFileName();
        try
        {
            using var remote = File.OpenHandle(path);
            List<string> steps = [];
            SafeFileHandle? handed = null;
            var number = -1;
            var config = new RecordConfig(new SnipPixelRect(0, 0, 1920, 1080), new RecordArea.Screen(), RecordSound.Both, RecordFormat.Mp4, "/tmp/r.mp4");
            var args = GstRecorder.Spawn(
                config,
                new CastStream(57, (1920, 1080), IsMonitor: true),
                remote,
                () => Step(steps, "mic", "default"),
                () => Step(steps, "monitor", "sink.monitor"),
                () => Step(steps, "aac", "avenc_aac"),
                fd =>
                {
                    steps.Add("inherit");
                    handed = fd;
                    number = Fd.Number(fd);
                    return Fd.Inherit(fd);
                },
                built =>
                {
                    steps.Add("start");
                    Assert.False(Fd.ClosesOnExec(handed!));
                    return built;
                });

            string[] order = ["mic", "monitor", "aac", "inherit", "start"];
            Assert.Equal(order, steps);
            Assert.Contains("device=sink.monitor", args);
            Assert.Contains("fd=" + number.ToString(CultureInfo.InvariantCulture), args);
            Assert.NotEqual(Fd.Number(remote), number);
            Assert.True(handed!.IsClosed);
            Assert.True(Fd.ClosesOnExec(remote));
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

    private static string Step(List<string> steps, string name, string value)
    {
        steps.Add(name);
        return value;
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
