using System.Text.Json.Nodes;

namespace Flick;

/// <summary>The window switcher (<c>@</c>): ports of the tests in <c>crates/features/src/windows/mod.rs</c>, over a fake window list.</summary>
public class WindowsTests
{
    internal static Input Typed(string text) => new("@" + text, text, SearchMode.Windows, 1);

    internal static WinInfo W(ulong handle, string title, string program, bool minimised = false) => new(handle, title, program, minimised);

    internal static List<WinInfo> Sample() =>
    [
        W(1, "main.rs - Visual Studio Code", "code"),
        W(2, "Inbox - Mail", "thunderbird", true),
        W(3, "Untitled - Text Editor", "gedit"),
    ];

    internal static async Task<WindowsFeature> Started(FakeWindows system)
    {
        var feature = new WindowsFeature(system, Availability.Yes);
        feature.Start(new FeatureCtx(new ConfigBox(new AppConfig()), null, new DiscardSink(), new TaskScope()));
        await feature.Prepare(Typed(string.Empty), TestContext.Current.CancellationToken);
        return feature;
    }

    [Fact]
    public async Task EmptyTextListsInZOrderWithWindowIds()
    {
        var feature = await Started(new FakeWindows(Sample()));
        var rows = feature.Query(Typed(string.Empty));
        Assert.Equal(["win:1", "win:2", "win:3"], rows.Select(row => row.Id));
        Assert.Equal("code", rows[0].Subtitle);
        Assert.Equal("thunderbird - Minimised", rows[1].Subtitle);
        Assert.Equal(ItemKind.Window, rows[0].Kind);
        Assert.Equal([ActionKind.Primary, ActionKind.Custom("close")], rows[0].Actions);
    }

    [Fact]
    public async Task AMinimisedWindowWithNoProgramSaysOnlyMinimised()
    {
        var feature = await Started(new FakeWindows([W(7, "Notes", string.Empty, true)]));
        Assert.Equal("Minimised", feature.Query(Typed(string.Empty))[0].Subtitle);
    }

    [Fact]
    public async Task FiltersByTitleOrProgramAndRanks()
    {
        var feature = await Started(new FakeWindows(Sample()));
        var rows = feature.Query(Typed("text editor"));
        Assert.Single(rows);
        Assert.Equal("win:3", rows[0].Id);

        // The program name matches too.
        Assert.Equal("win:3", feature.Query(Typed("gedit"))[0].Id);
        Assert.Equal("win:1", feature.Query(Typed("code"))[0].Id);
        Assert.Empty(feature.Query(Typed("zzzz")));
        Assert.Equal("win:2", feature.Query(Typed("mail"))[0].Id);
    }

    [Fact]
    public async Task CapsAtSixteenRows()
    {
        var feature = await Started(new FakeWindows([.. Enumerable.Range(0, 40).Select(i => W((ulong)i, "App", "a"))]));
        Assert.Equal(16, feature.Query(Typed(string.Empty)).Count);
        Assert.Equal(16, feature.Query(Typed("app")).Count);
    }

    [Fact]
    public async Task StopClearsTheSnapshot()
    {
        var feature = await Started(new FakeWindows(Sample()));
        feature.Stop();
        Assert.Empty(feature.Query(Typed(string.Empty)));
    }

    [Fact]
    public async Task PrepareKeepsAFreshSnapshot()
    {
        var system = new FakeWindows(Sample());
        var feature = await Started(system);
        await feature.Prepare(Typed(string.Empty), TestContext.Current.CancellationToken);
        Assert.Equal(1, system.Lists);
        Assert.Equal(3, feature.Query(Typed(string.Empty)).Count);
    }

    [Fact]
    public async Task AListThatFailsLeavesNoRows()
    {
        var feature = new WindowsFeature(new FakeWindows(Sample()) { Broken = true }, Availability.Yes);
        feature.Start(new FeatureCtx(new ConfigBox(new AppConfig()), null, new DiscardSink(), new TaskScope()));
        await feature.Prepare(Typed(string.Empty), TestContext.Current.CancellationToken);
        Assert.Empty(feature.Query(Typed(string.Empty)));
    }

    [Fact]
    public async Task EnterFocusesAndHides()
    {
        var system = new FakeWindows(Sample());
        var feature = await Started(system);
        var row = feature.Query(Typed(string.Empty))[2];
        var outcome = await feature.Execute(row, new FeatureAction(ActionKind.Primary), TestContext.Current.CancellationToken);
        Assert.IsType<Outcome.HideLauncher>(outcome);
        Assert.Equal([3UL], system.Focused);
    }

    [Fact]
    public async Task ClosingRemovesTheRowFromTheList()
    {
        var system = new FakeWindows(Sample());
        var feature = await Started(system);
        var row = feature.Query(Typed(string.Empty))[1];
        var outcome = await feature.Execute(row, new FeatureAction(ActionKind.Custom("close")), TestContext.Current.CancellationToken);
        var shown = Assert.IsType<Outcome.ShowItems>(outcome);
        Assert.Equal(["win:1", "win:3"], shown.Items.Select(item => item.Id));
        Assert.Equal([2UL], system.Closed);
        Assert.Empty(feature.Query(Typed("inbox")));
    }

    [Fact]
    public async Task ClosingKeepsTheTypedFilter()
    {
        var feature = await Started(new FakeWindows(
        [
            W(1, "Docs - Chrome", "chrome"),
            W(2, "Untitled - Text Editor", "gedit"),
            W(3, "Mail - Chrome", "chrome"),
        ]));
        var rows = feature.Query(Typed("chrome"));
        Assert.Equal(2, rows.Count);
        var row = Assert.Single(rows, item => item.Id == "win:1");
        var shown = Assert.IsType<Outcome.ShowItems>(await feature.Execute(row, new FeatureAction(ActionKind.Custom("close")), TestContext.Current.CancellationToken));
        Assert.Equal(["win:3"], shown.Items.Select(item => item.Id));
    }

    [Fact]
    public async Task AGoneWindowSaysSo()
    {
        var system = new FakeWindows(Sample());
        var feature = await Started(system);
        var row = feature.Query(Typed(string.Empty))[0];
        system.Gone = true;
        var error = await Assert.ThrowsAsync<FeatureException>(() => feature.Execute(row, new FeatureAction(ActionKind.Primary), TestContext.Current.CancellationToken));
        Assert.Equal("That window is gone.", error.Message);
    }

    [Fact]
    public void WaylandMakesItNotAvailable()
    {
        var feature = new WindowsFeature(new FakeWindows([]), Availability.No(WindowsFeature.WaylandReason));
        Assert.False(feature.Availability.IsAvailable);
        Assert.Equal("windows", feature.Id);
        Assert.Equal([SearchMode.Windows], feature.Modes);
    }

    internal sealed class FakeWindows(List<WinInfo> windows) : IWindowSystem
    {
        public bool Broken { get; init; }

        public bool Gone { get; set; }

        public int Lists { get; private set; }

        public List<ulong> Focused { get; } = [];

        public List<ulong> Closed { get; } = [];

        public IReadOnlyList<WinInfo> List()
        {
            Lists++;
            return Broken ? throw FeatureException.Other("no display") : windows;
        }

        public void Focus(ulong handle)
        {
            Check();
            Focused.Add(handle);
        }

        public void Close(ulong handle)
        {
            Check();
            Closed.Add(handle);
        }

        private void Check()
        {
            if (Gone)
            {
                throw FeatureException.Other("That window is gone.");
            }
        }
    }

    private sealed class DiscardSink : IEventSink
    {
        public void Emit(string name, JsonNode? payload)
        {
        }
    }
}
