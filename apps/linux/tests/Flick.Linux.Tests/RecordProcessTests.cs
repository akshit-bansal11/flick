using System.Diagnostics;
using Flick.Platform;

namespace Flick;

/// <summary>
/// The encoder process seam with stand-in tools (<c>sleep</c>, <c>head</c>): stop by <c>q</c> and by SIGINT, the parent watchdog, a missing
/// tool, and the gated real ffmpeg recording.
/// </summary>
public class RecordProcessTests
{
    private const string Out = "/tmp/flick-record-test.mp4";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task QuitWritesQAndTheEncoderFinishesCleanly()
    {
        // head -c 1 exits once it reads one byte, as ffmpeg does on q.
        var recording = RecordProcess.Start("head", ["-c", "1"], Out, RecordStop.Quit);
        var stopped = recording.Stop();
        Assert.Same(stopped, await Task.WhenAny(stopped, Task.Delay(TimeSpan.FromSeconds(4), Ct)));
        Assert.Null(await stopped);
        Assert.Equal(Out, recording.Path);
    }

    [Fact]
    public async Task InterruptStopsAtOnceAndReleasesTheSession()
    {
        var session = new FakeSession();
        var recording = RecordProcess.Start("sleep", ["60"], Out, RecordStop.Interrupt, session);
        Assert.False(recording.Finished.IsCompleted);
        Assert.Null(await recording.Stop().WaitAsync(TimeSpan.FromSeconds(5), Ct));
        Assert.True(session.Disposed);
    }

    [Fact]
    public async Task TheWatchdogInterruptsTheEncoderWhenTheAppDies()
    {
        // A stand-in for this app: the watchdog follows its pid.
        using var app = Process.Start("sleep", "60")!;
        var recording = RecordProcess.Start("sleep", ["60"], Out, RecordStop.Interrupt, parentPid: app.Id);
        await Task.Delay(500, Ct);
        app.Kill();
        await app.WaitForExitAsync(Ct);
        Assert.Same(recording.Finished, await Task.WhenAny(recording.Finished, Task.Delay(TimeSpan.FromSeconds(5), Ct)));
        Assert.Equal("failed", (await recording.Finished)?.Code);
    }

    [Fact]
    public async Task AnEncoderThatEndsByItselfReportsItsLastError()
    {
        var recording = RecordProcess.Start("sh", ["-c", "echo 'x11grab: No space left on device' >&2; exit 1"], Out, RecordStop.Quit);
        Assert.Equal(RecordError.DiskFull, await recording.Finished.WaitAsync(TimeSpan.FromSeconds(5), Ct));
    }

    [Fact]
    public void AMissingToolIsNotAvailable()
    {
        var session = new FakeSession();
        var error = Assert.Throws<RecordStartException>(() => RecordProcess.Start("flick-no-such-encoder", [], Out, RecordStop.Quit, session));
        Assert.Equal("not_available", error.Error.Code);
        Assert.True(session.Disposed);
    }

    [Fact]
    public void PactlInfoNamesTheDefaults()
    {
        const string info = "Server Name: PulseAudio (on PipeWire 1.0.5)\nDefault Sink: alsa_output.pci-0000_00_1f.3.analog-stereo\nDefault Source: alsa_input.usb-mic\n";
        Assert.Equal("alsa_output.pci-0000_00_1f.3.analog-stereo", AudioSources.DefaultName(info, "Default Sink:"));
        Assert.Equal("alsa_input.usb-mic", AudioSources.DefaultName(info, "Default Source:"));
        Assert.Null(AudioSources.DefaultName("Default Sink: \n", "Default Sink:"));
        Assert.Null(AudioSources.DefaultName(null, "Default Sink:"));
    }

    [Fact]
    public async Task FfmpegRecordsAFragmentedFileThatSurvivesACut()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("FLICK_FFMPEG_TESTS") == "1", "Device test: set FLICK_FFMPEG_TESTS=1 with ffmpeg and an X display (Xvfb).");
        var path = Path.Combine(Path.GetTempPath(), "flick-record-" + Guid.NewGuid().ToString("N") + ".mp4");
        var config = new RecordConfig(new SnipPixelRect(0, 0, 320, 240), new RecordArea.Screen(), RecordSound.None, RecordFormat.Mp4, path);
        var recorder = new FfmpegRecorder();
        var check = recorder.Check(config);
        Assert.True(check.IsAvailable, check.Reason);
        var recording = await recorder.Start(config, Ct);
        await Task.Delay(3000, Ct);
        Assert.Null(await recording.Stop());
        var bytes = await File.ReadAllBytesAsync(path, Ct);
        Assert.True(Mp4Boxes.IsFragmented(bytes));
        Assert.True(Mp4Boxes.IsFragmented(bytes.AsSpan(0, bytes.Length - 100)));
        File.Delete(path);
    }

    private sealed class FakeSession : IDisposable
    {
        public bool Disposed { get; private set; }

        public void Dispose() => Disposed = true;
    }
}
