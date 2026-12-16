using Tomlyn.Model;

namespace Flick;

/// <summary>The recording rules of the shell, as recording.rs tests them on Windows.</summary>
public class RecordingStateTests
{
    [Fact]
    public void APressMovesIdleChoosingRecordingIdle()
    {
        Assert.Equal(RecordPress.Choose, RecordFlow.Press(recording: false, choosing: false));
        Assert.Equal(RecordPress.Ignore, RecordFlow.Press(recording: false, choosing: true));
        Assert.Equal(RecordPress.Stop, RecordFlow.Press(recording: true, choosing: false));
        Assert.Equal(RecordPress.Stop, RecordFlow.Press(recording: true, choosing: true));
    }

    [Fact]
    public void OnlyAUserStopSendsARecordingToAi()
    {
        Assert.True(RecordFlow.Uploads(StopCause.User, ai: true));
        Assert.False(RecordFlow.Uploads(StopCause.Off, ai: true));
        Assert.False(RecordFlow.Uploads(StopCause.Ended, ai: true));
        Assert.False(RecordFlow.Uploads(StopCause.User, ai: false));
    }

    [Fact]
    public void RecordingToAiIsAlwaysMp4AndAFormatLinuxCannotWriteIsMp4()
    {
        var hevc = SnipOptions.From(new TomlTable { ["record_format"] = "mp4-hevc" });
        Assert.Equal(RecordFormat.Mp4Hevc, RecordFlow.Format(hevc, ai: false));
        Assert.Equal(RecordFormat.Mp4, RecordFlow.Format(hevc, ai: true));
        Assert.Equal(RecordFormat.Mp4, RecordFlow.Format(SnipOptions.From(new TomlTable { ["record_format"] = "wmv" }), ai: false));
    }

    [Fact]
    public void TheTipAndTheNotificationSayHowToStopAndWhereTheFileIs()
    {
        Assert.Equal("Recording. Alt+Shift+R, Esc or Stop recording in this menu stops it.", RecordFlow.Tip("Alt+Shift+R", esc: true));
        Assert.Equal("Recording. Stop recording in this menu stops it.", RecordFlow.Tip(" ", esc: false));
        Assert.Equal("Saved rec-20261215-093000.mp4 in /home/u/Pictures/Caps", RecordFlow.Saved("rec-20261215-093000.mp4", "/home/u/Pictures/Caps", null));
        var full = RecordError.DiskFull.Message;
        Assert.Equal(full + " Saved a.mp4 in /c", RecordFlow.Saved("a.mp4", "/c", full));
        Assert.Equal("rec-20261215-093000", RecordFlow.Stem(new DateTime(2026, 12, 15, 9, 30, 0, DateTimeKind.Local)));
    }
}
