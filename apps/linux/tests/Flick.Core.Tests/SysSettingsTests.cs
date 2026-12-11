using System.Text.Json.Nodes;

namespace Flick;

public class SysSettingsTests
{
    private sealed class NullSink : IEventSink
    {
        public void Emit(string name, JsonNode? payload)
        {
        }
    }

    private sealed class FakeLauncher : IProcessLauncher
    {
        public List<string[]> Started { get; } = [];

        public string? Start(IReadOnlyList<string> argv, string? workingDirectory)
        {
            Started.Add([.. argv]);
            return null;
        }
    }

    private sealed class FakeBackend(SettingsDesktop desktop, bool dark = false, string? failure = null) : ISettingsBackend
    {
        public List<bool> Set { get; } = [];

        public SettingsDesktop Desktop => desktop;

        public bool? PrefersDark() => dark;

        public Task<string?> SetDark(bool value, CancellationToken cancellationToken)
        {
            Set.Add(value);
            return Task.FromResult(failure);
        }
    }

    private static Input Req(string text) => new(text, text, SearchMode.Command, 1);

    private static SysSettingsFeature Started(ISettingsBackend backend, FakeLauncher? launcher = null)
    {
        var feature = new SysSettingsFeature(backend, launcher ?? new FakeLauncher());
        feature.Start(new FeatureCtx(new ConfigBox(new AppConfig()), null, new NullSink(), new TaskScope()));
        return feature;
    }

    [Fact]
    public void PanelIdsAreUniqueAndTakenFromTheGnomeLoaderList()
    {
        // cc-panel-loader.c default_panels, minus the build-conditional wacom and wwan.
        string[] known =
        [
            "applications", "background", "bluetooth", "color", "display", "keyboard", "mouse", "multitasking", "network", "wifi", "notifications",
            "online-accounts", "power", "printers", "privacy", "search", "sharing", "sound", "system", "universal-access", "wellbeing",
        ];
        Assert.Equal(known.Order(), SysSettingsFeature.PageTable.Select(page => page.Panel).Order());
        Assert.Equal(SysSettingsFeature.PageTable.Count, SysSettingsFeature.PageTable.Select(page => page.Id).Distinct().Count());
    }

    [Fact]
    public void TheCommandsPrefixSearchesTheSettingsRows()
    {
        Assert.Contains("syssettings", Mode.Commands.Search().Sources);
        Assert.Contains("syssettings", Mode.Commands.Search().Needs);
        Assert.Contains(PrefixGroups.All, group => group.Mode == Mode.Commands && group.Features.Contains("syssettings"));
    }

    [Theory]
    [InlineData("ubuntu:GNOME", nameof(SettingsDesktop.Gnome))]
    [InlineData("GNOME", nameof(SettingsDesktop.Gnome))]
    [InlineData("KDE", nameof(SettingsDesktop.Kde))]
    [InlineData("X-Cinnamon", nameof(SettingsDesktop.Other))]
    [InlineData("", nameof(SettingsDesktop.Other))]
    [InlineData(null, nameof(SettingsDesktop.Other))]
    public void TheDesktopComesFromXdgCurrentDesktop(string? value, string expected) =>
        Assert.Equal(Enum.Parse<SettingsDesktop>(expected), SysSettingsFeature.DesktopOf(value));

    [Fact]
    public void ARankedPageComesFirstAndRowsAreCapped()
    {
        var feature = Started(new FakeBackend(SettingsDesktop.Gnome));
        var rows = feature.Query(Req("bluetooth"));
        Assert.Equal("syssettings:bluetooth", rows[0].Id);
        Assert.True(rows.Count <= 5);
        Assert.Equal(rows.OrderByDescending(row => row.Score), rows);
        Assert.Equal("syssettings:wifi", feature.Query(Req("wifi"))[0].Id);
        Assert.Empty(feature.Query(Req("  ")));
    }

    [Fact]
    public void AnUnsupportedDesktopOffersNothingAndKdeOffersTheMainWindowAndDarkMode()
    {
        Assert.Empty(Started(new FakeBackend(SettingsDesktop.Other)).Query(Req("dark mode")));
        var kde = Started(new FakeBackend(SettingsDesktop.Kde));
        Assert.Equal("syssettings:kde", kde.Query(Req("system settings"))[0].Id);
        Assert.Equal("syssettings:dark_toggle", kde.Query(Req("toggle dark mode"))[0].Id);
    }

    [Fact]
    public async Task APageRowOpensItsPanelWithoutAShell()
    {
        var launcher = new FakeLauncher();
        var feature = Started(new FakeBackend(SettingsDesktop.Gnome), launcher);
        var outcome = await feature.Execute(feature.Query(Req("sound"))[0], new FeatureAction(ActionKind.Primary), CancellationToken.None);
        Assert.IsType<Outcome.HideLauncher>(outcome);
        Assert.Equal(["gnome-control-center", "sound"], Assert.Single(launcher.Started));
    }

    [Fact]
    public async Task ToggleRowsSetTheSchemeAndTheSubtitleShowsTheLastState()
    {
        var backend = new FakeBackend(SettingsDesktop.Gnome, dark: false);
        var feature = Started(backend);
        await feature.Execute(feature.Query(Req("dark mode off"))[0], new FeatureAction(ActionKind.Primary), CancellationToken.None);
        Assert.Equal("Dark mode is off", feature.Query(Req("toggle dark mode"))[0].Subtitle);
        await feature.Execute(feature.Query(Req("toggle dark mode"))[0], new FeatureAction(ActionKind.Primary), CancellationToken.None);
        Assert.Equal([false, true], backend.Set);
        Assert.Equal("Dark mode is on", feature.Query(Req("toggle dark mode"))[0].Subtitle);
        Assert.Equal("syssettings:dark_off", feature.Query(Req("light mode"))[0].Id);
    }

    [Fact]
    public async Task AFailedSwitchSurfacesTheReasonAndStopForgetsTheState()
    {
        var feature = Started(new FakeBackend(SettingsDesktop.Gnome, failure: "Could not change dark mode on this desktop"));
        var error = await Assert.ThrowsAsync<FeatureException>(() => feature.Execute(feature.Query(Req("dark on"))[0], new FeatureAction(ActionKind.Primary), CancellationToken.None));
        Assert.Contains("Could not change", error.Message, StringComparison.Ordinal);

        var ok = Started(new FakeBackend(SettingsDesktop.Gnome));
        await ok.Execute(ok.Query(Req("dark on"))[0], new FeatureAction(ActionKind.Primary), CancellationToken.None);
        ok.Stop();
        ok.Start(new FeatureCtx(new ConfigBox(new AppConfig()), null, new NullSink(), new TaskScope()));
        Assert.Equal("Switch between dark and light", ok.Query(Req("dark mode"))[0].Subtitle);
    }

    [Fact]
    public void ToggleIdsMapToTargets()
    {
        Assert.True(SysSettingsFeature.ToggleTarget("dark_on"));
        Assert.False(SysSettingsFeature.ToggleTarget("dark_off"));
        Assert.Null(SysSettingsFeature.ToggleTarget("dark_toggle"));
        Assert.Throws<FeatureException>(() => SysSettingsFeature.ToggleTarget("wifi"));
    }
}
