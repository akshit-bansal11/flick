using Flick.Ui.Bar;

namespace Flick;

/// <summary>An action that throws anything shows a notice; only a feature's own message is passed through.</summary>
public class BarFailureTests
{
    [Fact]
    public void EveryFailureGetsAPlainNoticeThatNamesNoPathOrUrl()
    {
        Assert.Equal("Set a Markdown file", BarController.FailureNotice(FeatureException.Other("Set a Markdown file")));

        var denied = BarController.FailureNotice(new UnauthorizedAccessException("Access to the path '/home/me/notes.md' is denied."));
        Assert.DoesNotContain("/home", denied, StringComparison.Ordinal);
        Assert.NotEmpty(denied);

        var reset = BarController.FailureNotice(new HttpIOException(HttpRequestError.ResponseEnded, "https://hooks.example/abc?key=secret"));
        Assert.DoesNotContain("secret", reset, StringComparison.Ordinal);
        Assert.Equal("Could not reach the service.", reset);

        Assert.NotEmpty(BarController.FailureNotice(new InvalidOperationException("boom")));
    }
}
