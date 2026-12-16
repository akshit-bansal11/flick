namespace Flick;

/// <summary>How an encoder's exit becomes the recording's result, shared by the ffmpeg and GStreamer recorders.</summary>
public class RecorderSeamTests
{
    [Fact]
    public void ARequestedStopIsCleanWhateverTheExitCode()
    {
        Assert.Null(RecordError.FromExit(0, null, stopRequested: true));
        Assert.Null(RecordError.FromExit(255, "Exiting normally, received signal 2.", stopRequested: true));
    }

    [Fact]
    public void AFullDiskAlwaysReports()
    {
        Assert.Equal(RecordError.DiskFull, RecordError.FromExit(1, "av_interleaved_write_frame(): No space left on device", stopRequested: true));
        Assert.Equal(RecordError.DiskFull, RecordError.FromExit(1, "Error writing trailer: No space left on device", stopRequested: false));
    }

    [Fact]
    public void AnEncoderThatEndsByItselfSaysWhy()
    {
        Assert.Equal(RecordError.SourceGone, RecordError.FromExit(0, null, stopRequested: false));
        var failed = RecordError.FromExit(1, "default: Input/output error", stopRequested: false);
        Assert.Equal("failed", failed?.Code);
        Assert.Equal("The recording stopped: default: Input/output error", failed?.Message);
        Assert.Equal("The recording stopped: the encoder exited with code 139", RecordError.FromExit(139, null, stopRequested: false)?.Message);
    }

    [Fact]
    public void AStartErrorCarriesItsReason()
    {
        var error = RecordError.NotAvailable("Install ffmpeg to record the screen.");
        var thrown = new RecordStartException(error);
        Assert.Same(error, thrown.Error);
        Assert.Equal(error.Message, thrown.Message);
    }
}
