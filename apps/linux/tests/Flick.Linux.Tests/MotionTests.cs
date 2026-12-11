using Flick.Native;
using Flick.Platform;

namespace Flick;

public class MotionTests
{
    [Theory]
    [InlineData("true\n", true)]
    [InlineData("false\n", false)]
    [InlineData(" false ", false)]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("garbage", true)]
    public void OnlyAnExplicitFalseTurnsAnimationOff(string? answer, bool expected) =>
        Assert.Equal(expected, Motion.EnabledFrom(answer));

    [Fact]
    public void TheActivateMessageIsAnXClientMessage()
    {
        var message = X11.ActivateMessage(window: 0x1234, messageType: 0x55);

        Assert.Equal(X11.EventSize, message.Length);
        Assert.Equal(33, BitConverter.ToInt32(message, 0));
        Assert.Equal(0x1234ul, BitConverter.ToUInt64(message, 32));
        Assert.Equal(0x55ul, BitConverter.ToUInt64(message, 40));
        Assert.Equal(32, BitConverter.ToInt32(message, 48));
        Assert.Equal(2L, BitConverter.ToInt64(message, 56));
    }
}
