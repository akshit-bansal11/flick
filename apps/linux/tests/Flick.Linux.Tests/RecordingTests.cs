using Flick.Ui.Snip;

namespace Flick;

/// <summary>
/// The recording in the shell through fake recorders (recording.rs tests): Esc is held only while recording, the tray shows it, and only a
/// Recording to AI the user stopped is handed on; an off switch or an error only saves the file.
/// </summary>
public class RecordingTests
{
    private static RecordConfig Config(string path) => new(new SnipPixelRect(0, 0, 1920, 1080), new RecordArea.Screen(), RecordSound.None, RecordFormat.Mp4, path);

    private static string Recorded(TempFolder dir)
    {
        var path = dir.File("rec-20261216-100000.mp4");
        File.WriteAllBytes(path, [1, 2, 3]);
        return path;
    }

    [Fact]
    public async Task EscIsHeldOnlyWhileRecordingAndAUserStopOfRecordingToAiIsSent()
    {
        using var dir = new TempFolder();
        var path = Recorded(dir);
        var probe = new Probe();
        using var recording = probe.Start(new FakeRecorder());
        Assert.Empty(probe.Held);

        await recording.Begin(Config(path), ai: true, "Alt+Shift+R", TestContext.Current.CancellationToken);
        Assert.Equal(SnipFn.AiVideo, recording.Kind);
        var esc = Assert.Single(probe.Held);
        Assert.False(esc.Released);
        Assert.Equal("Recording. Alt+Shift+R, Esc or Stop recording in this menu stops it.", probe.Tips[^1]);

        await recording.Stop(StopCause.User);
        Assert.True(esc.Released);
        Assert.Null(probe.Tips[^1]);
        Assert.Null(recording.Kind);
        var sent = Assert.Single(probe.Sent);
        Assert.Equal((Path.GetFileName(path), path, 3L), (sent.Name, sent.Path, sent.Bytes));
        Assert.StartsWith("Saved rec-20261216-100000.mp4 in ", probe.Said[^1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnOffSwitchOrAPlainRecordIsSavedButNeverSent()
    {
        using var dir = new TempFolder();
        var path = Recorded(dir);
        var probe = new Probe();
        using var recording = probe.Start(new FakeRecorder());

        await recording.Begin(Config(path), ai: true, string.Empty, TestContext.Current.CancellationToken);
        await recording.Stop(StopCause.Off);
        await recording.Begin(Config(path), ai: false, string.Empty, TestContext.Current.CancellationToken);
        await recording.Stop(StopCause.User);

        Assert.Empty(probe.Sent);
        Assert.Equal(2, probe.Said.Count);
        Assert.All(probe.Held, esc => Assert.True(esc.Released));
    }

    [Fact]
    public async Task ARecordingThatEndedWithAnErrorIsNeverSentEvenWhenTheUserStopsIt()
    {
        using var dir = new TempFolder();
        var path = Recorded(dir);
        var probe = new Probe();
        var recorder = new FakeRecorder();
        using var recording = probe.Start(recorder);

        await recording.Begin(Config(path), ai: true, string.Empty, TestContext.Current.CancellationToken);
        recorder.Last!.End(RecordError.DiskFull);

        // The user's stop races the recording's own end; either way it ended by itself and is reported once.
        await recording.Stop(StopCause.User);
        for (var waited = 0; probe.Said.Count == 0 && waited < 100; waited++)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        Assert.Empty(probe.Sent);
        Assert.StartsWith(RecordError.DiskFull.Message + " Saved ", probe.Said.Single(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AStartThatFailsHoldsNothingAndRemovesTheEmptyFile()
    {
        using var dir = new TempFolder();
        var path = dir.File("rec-empty.mp4");
        File.WriteAllBytes(path, []);
        var probe = new Probe();
        using var recording = probe.Start(new FakeRecorder { Refuse = RecordError.NoAudioDevice });

        var e = await Assert.ThrowsAsync<RecordStartException>(() => recording.Begin(Config(path), ai: false, string.Empty, TestContext.Current.CancellationToken));
        Assert.Equal("no_audio_device", e.Error.Code);
        Assert.False(File.Exists(path));
        Assert.Empty(probe.Held);
        Assert.Empty(probe.Tips);
        Assert.Null(recording.Kind);
    }

    [Fact]
    public async Task OneRecordingAtATime()
    {
        using var dir = new TempFolder();
        var path = Recorded(dir);
        using var recording = new Probe().Start(new FakeRecorder());
        await recording.Begin(Config(path), ai: false, string.Empty, TestContext.Current.CancellationToken);

        var e = await Assert.ThrowsAsync<RecordStartException>(() => recording.Begin(Config(path), ai: false, string.Empty, TestContext.Current.CancellationToken));
        Assert.Equal(RecordFlow.Running, e.Error);
    }

    [Fact]
    public async Task AnyStartFailureLeavesTheRecordingIdleAndRemovesTheEmptyFile()
    {
        using var dir = new TempFolder();
        var path = dir.File("rec-20261216-100000.mp4");
        File.WriteAllBytes(path, []);
        var probe = new Probe();
        using var recording = probe.Start(new FakeRecorder { Crash = new InvalidOperationException("no display") });

        await Assert.ThrowsAsync<InvalidOperationException>(() => recording.Begin(Config(path), ai: false, string.Empty, TestContext.Current.CancellationToken));

        Assert.Null(recording.Kind);
        Assert.False(File.Exists(path));
        Assert.Empty(probe.Held);
    }

    [Fact]
    public async Task EscGoesToAnOpenOverlayAndOnlyStopsTheRecordingWhenNoneIsOpen()
    {
        using var dir = new TempFolder();
        var path = Recorded(dir);
        var probe = new Probe();
        var overlayOpen = true;
        var taken = 0;
        using var recording = probe.Start(new FakeRecorder());
        recording.EscTaken = () =>
        {
            taken++;
            return overlayOpen;
        };
        await recording.Begin(Config(path), ai: false, string.Empty, TestContext.Current.CancellationToken);

        probe.Held[0].Press();
        Assert.Equal(1, taken);
        Assert.Equal(SnipFn.Record, recording.Kind);

        overlayOpen = false;
        probe.Held[0].Press();
        await Task.Delay(200, TestContext.Current.CancellationToken);
        Assert.Null(recording.Kind);
    }

    private sealed class Probe
    {
        public List<Hold> Held { get; } = [];

        public List<string?> Tips { get; } = [];

        public List<string> Said { get; } = [];

        public List<RecordedFile> Sent { get; } = [];

        public Recording Start(IRecorder recorder) => new(recorder, press => Hold(press), Said.Add, Tips.Add) { Upload = Sent.Add };

        private Hold Hold(Action press)
        {
            var hold = new Hold(press);
            Held.Add(hold);
            return hold;
        }
    }

    private sealed class Hold(Action press) : IDisposable
    {
        public bool Released { get; private set; }

        public void Press() => press();

        public void Dispose() => Released = true;
    }

    private sealed class FakeRecorder : IRecorder
    {
        public RecordError? Refuse { get; init; }

        public Exception? Crash { get; init; }

        public FakeRecording? Last { get; private set; }

        public Availability Check(RecordConfig config) => Availability.Yes;

        public IReadOnlyList<RecordFormat> Formats() => [RecordFormat.Mp4];

        public Task<IRecording> Start(RecordConfig config, CancellationToken cancellationToken)
        {
            if (Crash is not null)
            {
                throw Crash;
            }

            if (Refuse is { } error)
            {
                throw new RecordStartException(error);
            }

            Last = new FakeRecording(config.Path);
            return Task.FromResult<IRecording>(Last);
        }
    }

    private sealed class FakeRecording(string path) : IRecording
    {
        private readonly TaskCompletionSource<RecordError?> done = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public string Path => path;

        public Task<RecordError?> Finished => done.Task;

        public void End(RecordError error) => done.TrySetResult(error);

        public Task<RecordError?> Stop()
        {
            done.TrySetResult(null);
            return done.Task;
        }
    }
}
