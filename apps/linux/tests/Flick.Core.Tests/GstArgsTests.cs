namespace Flick;

/// <summary>The Wayland <c>gst-launch-1.0</c> argument list: PipeWire source, crop, encoders, sound and the fragmented MP4 muxer.</summary>
public class GstArgsTests
{
    private static readonly CastStream Monitor = new(57, (1920, 1080), IsMonitor: true);

    [Fact]
    public void AScreenIsReadFromTheInheritedFdIntoAFragmentedMp4()
    {
        var args = GstArgs.Build(Config(new RecordArea.Screen(), RecordSound.None), 9, Monitor, GstArgs.H264, null, null, null);
        string[] expected =
        [
            "-e", "-q", "pipewiresrc", "fd=9", "path=57", "keepalive-time=1000", "!", "queue", "!",
            "videoconvert", "!", "video/x-raw,format=I420", "!", "x264enc", "speed-preset=veryfast", "tune=zerolatency", "key-int-max=30", "!",
            "h264parse", "!", "queue", "!", "mux.",
            "mp4mux", "name=mux", "fragment-duration=1000", "!", "filesink", "location=/home/u/My Videos/r.mp4",
        ];
        Assert.Equal(expected, args);
    }

    [Fact]
    public void ARectangleIsACropOfTheMonitorWithEvenSides()
    {
        var config = Config(new RecordArea.Rect(new SnipPixelRect(100, 50, 641, 481)), RecordSound.None);
        Assert.Equal((100, 50, 1920 - 100 - 640, 1080 - 50 - 480), GstArgs.Crop(config, Monitor));
        var args = GstArgs.Build(config, 9, Monitor, GstArgs.H265, null, null, null);
        Assert.Contains("videocrop", args);
        Assert.Contains("right=1180", args);
        Assert.Contains("x265enc", args);
        Assert.Contains("h265parse", args);

        // A window stream, or a stream of unknown size, is not cropped; an odd one loses a column.
        Assert.Null(GstArgs.Crop(config, Monitor with { IsMonitor = false }));
        Assert.Null(GstArgs.Crop(config, Monitor with { Size = null }));
        Assert.Equal((0, 0, 1, 0), GstArgs.Crop(Config(new RecordArea.Screen(), RecordSound.None), Monitor with { Size = (1281, 720) }));
    }

    [Fact]
    public void SoundIsEncodedToAacAndBothSourcesAreMixed()
    {
        var mic = GstArgs.Build(Config(new RecordArea.Screen(), RecordSound.Mic), 9, Monitor, GstArgs.H264, "avenc_aac", "default", null);
        Assert.Contains("device=default", mic);
        Assert.DoesNotContain("audiomixer", mic);
        Assert.Equal("aenc.", mic[^1]);

        var both = GstArgs.Build(Config(new RecordArea.Screen(), RecordSound.Both), 9, Monitor, GstArgs.H264, "avenc_aac", "default", "sink.monitor");
        Assert.Contains("audiomixer", both);
        Assert.Contains("device=sink.monitor", both);
        Assert.Equal(2, both.Count(a => a == "amix."));
        Assert.Equal(2, both.Count(a => a == "mux."));

        Assert.Throws<ArgumentException>(() => GstArgs.Build(Config(new RecordArea.Screen(), RecordSound.Mic), 9, Monitor, GstArgs.H264, null, "default", null));
        Assert.Throws<ArgumentException>(() => GstArgs.Build(Config(new RecordArea.Screen(), RecordSound.System), 9, Monitor, GstArgs.H264, "avenc_aac", null, null));
    }

    private static RecordConfig Config(RecordArea area, RecordSound sound) =>
        new(new SnipPixelRect(0, 0, 1920, 1080), area, sound, RecordFormat.Mp4, "/home/u/My Videos/r.mp4");
}
