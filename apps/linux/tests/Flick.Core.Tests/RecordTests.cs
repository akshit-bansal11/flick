using System.Globalization;

namespace Flick;

/// <summary>Recording pure parts: <c>vectors/record.txt</c> (timeline, mix, MP4 boxes), names, and the ffmpeg argument list.</summary>
public class RecordTests
{
    private static readonly SnipPixelRect Monitor = new(1920, 0, 2560, 1440);

    [Fact]
    public void TimelineRowsMatchTheVectors()
    {
        var rows = Vectors.Rows("record.txt").Where(r => r[0] == "T").ToList();
        Assert.NotEmpty(rows);
        foreach (var row in rows)
        {
            var timeline = new AudioTimeline();
            List<string> results = [];
            foreach (var push in row[1].Split(';'))
            {
                var parts = push.Split(':');
                var frames = int.Parse(parts[1], CultureInfo.InvariantCulture);
                var samples = new float[frames * Mixer.Channels];
                for (var i = 0; i < samples.Length; i++)
                {
                    samples[i] = (i / Mixer.Channels) + 1;
                }

                var output = timeline.Push(long.Parse(parts[0], CultureInfo.InvariantCulture), samples);
                var silence = 0;
                while (silence < output.Length / Mixer.Channels && output[silence * Mixer.Channels] == 0)
                {
                    silence++;
                }

                var kept = (output.Length / Mixer.Channels) - silence;
                var first = kept > 0 ? "@" + output[silence * Mixer.Channels].ToString(CultureInfo.InvariantCulture) : string.Empty;
                results.Add(string.Create(CultureInfo.InvariantCulture, $"{silence}+{kept}{first}"));
            }

            Assert.Equal(row[2], string.Join(';', results));
            Assert.Equal(long.Parse(row[3], CultureInfo.InvariantCulture), timeline.PositionHns);
        }
    }

    [Fact]
    public void MixRowsMatchTheVectors()
    {
        var rows = Vectors.Rows("record.txt").Where(r => r[0] == "X").ToList();
        Assert.NotEmpty(rows);
        foreach (var row in rows)
        {
            var mixed = Mixer.Mix(Floats(row[1]), Floats(row[2]));
            var expected = Floats(row[3]);
            Assert.Equal(expected.Length, mixed.Length);
            for (var i = 0; i < mixed.Length; i++)
            {
                Assert.True(Math.Abs(expected[i] - mixed[i]) <= 1e-6, $"{row[1]} + {row[2]} at {i}");
            }
        }
    }

    [Fact]
    public void BoxRowsMatchTheVectors()
    {
        var rows = Vectors.Rows("record.txt").Where(r => r[0] == "B").ToList();
        Assert.NotEmpty(rows);
        foreach (var row in rows)
        {
            var data = row[1] == "-" ? Array.Empty<byte>() : Convert.FromHexString(row[1]);
            var boxes = Mp4Boxes.Boxes(data);
            var listed = boxes.Count == 0 ? "-" : string.Join(';', boxes.Select(b => string.Create(CultureInfo.InvariantCulture, $"{b.Type}:{b.Size}")));
            Assert.Equal(row[2], listed);
            Assert.Equal(bool.Parse(row[3]), Mp4Boxes.IsFragmented(data));
        }
    }

    [Fact]
    public void NamesRoundTripAndWmvIsNotOffered()
    {
        foreach (var sound in Enum.GetValues<RecordSound>())
        {
            Assert.Equal(sound, RecordNames.ParseSound(sound.Id()));
        }

        Assert.Equal(RecordFormat.Mp4Hevc, RecordNames.ParseFormat("mp4-hevc"));
        Assert.Null(RecordNames.ParseFormat("wmv"));
        Assert.Null(RecordNames.ParseFormat("webm"));
        Assert.Null(RecordNames.ParseSound("loud"));
        Assert.True(RecordSound.Both.HasMic() && RecordSound.Both.HasSystem());
        Assert.False(RecordSound.None.HasMic() || RecordSound.None.HasSystem());
    }

    [Fact]
    public void ARectangleIsGrabbedAtItsDesktopOffsetWithEvenSides()
    {
        var args = FfmpegArgs.Build(Config(new RecordArea.Rect(new SnipPixelRect(10, 20, 301, 199)), RecordSound.None), ":0", "libx264", null, null);
        Assert.Equal("300x198", After(args, "-video_size"));
        Assert.Equal(":0+1930,20", After(args, "-i"));
        Assert.Equal("0:v", After(args, "-map"));
        Assert.DoesNotContain("-c:a", args);
        Assert.Equal("+frag_keyframe+empty_moov+default_base_moof", After(args, "-movflags"));
        Assert.Equal("/tmp/a b.mp4", args[^1]);
        Assert.Equal("veryfast", After(args, "-preset"));
        Assert.Equal("30", After(args, "-g"));
    }

    [Fact]
    public void AWindowIsGrabbedByIdAndTheScreenWhole()
    {
        var window = FfmpegArgs.Build(Config(new RecordArea.Window(0x3a00007, 801, 600), RecordSound.Mic), ":1", "libx264", "default", null);
        Assert.Equal("60817415", After(window, "-window_id"));
        Assert.Equal("800x600", After(window, "-video_size"));
        Assert.Equal(":1", After(window, "-i"));
        Assert.Contains("pulse", window);
        Assert.Equal("default", window[window.ToList().LastIndexOf("-i") + 1]);

        var screen = FfmpegArgs.Build(Config(new RecordArea.Screen(), RecordSound.System), ":0", "libx264", null, "sink.monitor");
        Assert.Equal("2560x1440", After(screen, "-video_size"));
        Assert.Equal(":0+1920,0", After(screen, "-i"));
        Assert.Contains("sink.monitor", screen);
        string[] maps = ["-map", "0:v", "-map", "1:a"];
        Assert.Equal(maps, Slice(screen, "-map", 4));
        Assert.Equal("aac", After(screen, "-c:a"));
    }

    [Fact]
    public void BothSoundsAreMixedAndEachSourceIsRequired()
    {
        var args = FfmpegArgs.Build(Config(new RecordArea.Screen(), RecordSound.Both), ":0", "libx264", "default", "sink.monitor");
        Assert.Equal("[1:a][2:a]amix=inputs=2:duration=longest[a]", After(args, "-filter_complex"));
        Assert.Equal(2, args.Count(a => a == "pulse"));
        Assert.Equal("[a]", args[args.ToList().LastIndexOf("-map") + 1]);
        Assert.Throws<ArgumentException>(() => FfmpegArgs.Build(Config(new RecordArea.Screen(), RecordSound.Both), ":0", "libx264", "default", null));
        Assert.Throws<ArgumentException>(() => FfmpegArgs.Build(Config(new RecordArea.Screen(), RecordSound.None) with { Path = "rel.mp4" }, ":0", "libx264", null, null));
    }

    [Fact]
    public void HevcIsOfferedOnlyWithAnHevcEncoder()
    {
        const string listing = """
            Encoders:
             V..... = Video
             A..... = Audio
             ------
             V....D libx264              libx264 H.264 / AVC / MPEG-4 AVC (codec h264)
             V....D hevc_nvenc           NVIDIA NVENC hevc encoder (codec hevc)
             A....D aac                  AAC (Advanced Audio Coding)
            """;
        var encoders = FfmpegArgs.ParseEncoders(listing.Replace("\r", string.Empty, StringComparison.Ordinal));
        string[] names = ["aac", "hevc_nvenc", "libx264"];
        Assert.Equal(names, encoders.Order(StringComparer.Ordinal));
        Assert.Equal("libx264", FfmpegArgs.VideoEncoder(RecordFormat.Mp4, encoders));
        Assert.Equal("hevc_nvenc", FfmpegArgs.VideoEncoder(RecordFormat.Mp4Hevc, encoders));
        Assert.Null(FfmpegArgs.VideoEncoder(RecordFormat.Mp4Hevc, FfmpegArgs.ParseEncoders(" ------\n V....D libx264 x\n")));
        Assert.Equal("libx265", FfmpegArgs.VideoEncoder(RecordFormat.Mp4Hevc, new HashSet<string> { "libx265", "hevc_qsv" }));

        var hevc = FfmpegArgs.Build(Config(new RecordArea.Screen(), RecordSound.None), ":0", "hevc_nvenc", null, null);
        Assert.Equal("hevc_nvenc", After(hevc, "-c:v"));
        Assert.DoesNotContain("-preset", hevc);
    }

    private static RecordConfig Config(RecordArea area, RecordSound sound) => new(Monitor, area, sound, RecordFormat.Mp4, "/tmp/a b.mp4");

    private static string After(IReadOnlyList<string> args, string flag)
    {
        var at = args.ToList().IndexOf(flag);
        Assert.True(at >= 0, flag + " is missing");
        return args[at + 1];
    }

    private static string[] Slice(IReadOnlyList<string> args, string flag, int count)
    {
        var at = args.ToList().IndexOf(flag);
        return [.. args.Skip(at).Take(count)];
    }

    private static float[] Floats(string cell) =>
        cell == "-" ? [] : [.. cell.Split(';').Select(v => float.Parse(v, CultureInfo.InvariantCulture))];
}
