namespace Flick;

public class SkipRulesTests
{
    [Theory]
    [InlineData("", "Empty")]
    [InlineData("   ", "Empty")]
    [InlineData("a\u0007b", "Control")]
    [InlineData("a\nb", "Control")]
    [InlineData(@"..\x", "ParentDir")]
    [InlineData(@"C:\a\..\b", "ParentDir")]
    [InlineData(@"\\?\C:\x", "Unc")]
    [InlineData(@"\\.\pipe", "Unc")]
    [InlineData(@"\\server\share", "Unc")]
    [InlineData(@"\rooted", "Unc")]
    [InlineData("a?b", "BadChar")]
    [InlineData("a:b", "BadChar")]
    [InlineData("C:foo", "BadChar")]
    [InlineData("*", "OnlyWildcards")]
    [InlineData("**", "OnlyWildcards")]
    [InlineData(@"a\\b", "Malformed")]
    [InlineData(@"C:\*", "WildcardWithDrive")]
    [InlineData(@"D:\x*", "WildcardWithDrive")]
    public void EntriesTheRustRulesRejectAreRejected(string entry, string expected) =>
        Assert.Equal(Enum.Parse<SkipError>(expected), SkipRules.Validate([entry], out _));

    [Fact]
    public void TooLongIsRejected() =>
        Assert.Equal(SkipError.TooLong, SkipRules.Validate([new string('a', SkipRules.MaxLength + 1)], out _));

    [Fact]
    public void ALengthOfTheLimitIsFine() =>
        Assert.Null(SkipRules.Validate([new string('a', SkipRules.MaxLength)], out _));

    [Fact]
    public void ValidateNormalisesAndDeduplicatesCaseInsensitively()
    {
        var error = SkipRules.Validate([" e: ", "d:/Games/", "Node_Modules", "node_modules", "target/*/deps", ".*", "*cache*"], out var result);

        Assert.Null(error);
        Assert.Equal([@"E:\", @"D:\Games", "Node_Modules", @"target\*\deps", ".*", "*cache*"], result);
    }

    [Fact]
    public void ValidateCapsTheCount()
    {
        var ok = Enumerable.Range(0, SkipRules.MaxEntries).Select(i => $"f{i}").ToList();

        Assert.Null(SkipRules.Validate(ok, out var result));
        Assert.Equal(SkipRules.MaxEntries, result.Count);
        Assert.Equal(SkipError.TooMany, SkipRules.Validate([.. ok, "extra"], out _));
    }

    [Fact]
    public void TheDefaultsAreValidAndUnchanged()
    {
        Assert.Null(SkipRules.Validate(SkipRules.Defaults, out var result));
        Assert.Equal(SkipRules.Defaults, result);
    }

    [Fact]
    public void SanitizeDropsInvalidEntriesAndRepeats() =>
        Assert.Equal(["Good", @"E:\"], SkipRules.Sanitize(["Good", @"..\x", string.Empty, @"\\srv\s", "good", "e:"]));

    [Fact]
    public void SanitizeCutsAtTheLimit() =>
        Assert.Equal(SkipRules.MaxEntries, SkipRules.Sanitize(Enumerable.Range(0, SkipRules.MaxEntries + 20).Select(i => $"f{i}")).Count);

    [Fact]
    public void EveryErrorHasAMessage()
    {
        foreach (var error in Enum.GetValues<SkipError>())
        {
            Assert.NotEmpty(SkipRules.Message(error));
        }
    }
}
