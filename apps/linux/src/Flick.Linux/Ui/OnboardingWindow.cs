using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Flick.Platform;
using Flick.Ui.Settings;
using Tomlyn.Model;

namespace Flick.Ui;

/// <summary>
/// First run and the tour (<c>FirstRun.tsx</c>, <c>firstrun/Welcome.tsx</c>, <c>firstrun/Detect.tsx</c>, <c>tour/Tour.tsx</c>): the welcome
/// with the tour question, the tour, the hotkey, the capture folder, and the Ask step that offers the local servers detection found. Picking one enables that
/// provider only; Ask itself is never switched on here. Finish marks first run done and shows the bar. Opened with <c>tourOnly</c> (Settings
/// &gt; General &gt; Take the tour) it shows the tour alone. The tour is keyboard-driven: PageDown or Right for the next card, PageUp or Left
/// for the previous, Esc to leave. The decisions live in <see cref="Onboarding"/>; this window only draws them.
/// </summary>
internal sealed class OnboardingWindow : Window
{
    private const double StartWidth = 640;
    private const double StartHeight = 520;

    private static readonly Mode[] Chips = [Mode.Find, Mode.Commands, Mode.Calc, Mode.Query];

    private readonly SettingsStore settings;
    private readonly Look look;
    private readonly bool tourOnly;
    private readonly Action finished;
    private Stage stage;
    private int step;
    private bool skipped;
    private List<ServerOffer>? offers;
    private string? chosen;
    private string? error;

    /// <summary>Opens on the welcome, or on the tour when <paramref name="tourOnly"/>. <paramref name="finished"/> runs on the UI thread after Finish.</summary>
    public OnboardingWindow(SettingsStore settings, Look look, bool tourOnly, Action finished)
    {
        this.settings = settings;
        this.look = look;
        this.tourOnly = tourOnly;
        this.finished = finished;
        stage = tourOnly ? Stage.Tour : Stage.Welcome;
        Title = tourOnly ? Brand.DisplayName + " tour" : "Welcome to " + Brand.DisplayName;
        Width = StartWidth;
        Height = StartHeight;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = look.Bg;
        Render();
    }

    private enum Stage
    {
        Welcome,
        Note,
        Tour,
        Hotkey,
        Folder,
        Ask,
    }

    /// <inheritdoc />
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || stage != Stage.Tour)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.PageDown or Key.Right:
                Forward();
                break;
            case Key.PageUp or Key.Left:
                step = Onboarding.Previous(step);
                Render();
                break;
            case Key.Escape:
                EndTour();
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private void Render()
    {
        Button? primary = null;
        var body = new StackPanel { Spacing = Tokens.Sp8, Margin = new Thickness(Tokens.Sp9 + Tokens.Sp9), VerticalAlignment = VerticalAlignment.Center };
        switch (stage)
        {
            case Stage.Welcome:
                body.Children.Add(new Mark(look) { HorizontalAlignment = HorizontalAlignment.Left });
                body.Children.Add(Kit.Text(Brand.DisplayName + " to anything.", look, Tokens.FsTitle, FontWeight.SemiBold));
                body.Children.Add(Kit.Caption("Apps, files, answers and the text on your screen, one keystroke away.", look));
                body.Children.Add(Kit.Line([.. Chips.Select(mode => (Control)Kit.Mono(mode.DefaultPrefix() + " " + mode.Label(), look))]));
                body.Children.Add(Kit.Text("Take a 2-minute tour?", look));
                primary = Kit.Button(look, "Take the tour", () => Go(Stage.Tour), kind: ButtonKind.Primary);
                body.Children.Add(Kit.Line(Kit.Button(look, "Not now", () =>
                {
                    skipped = true;
                    Go(Stage.Note);
                }), primary));
                break;
            case Stage.Note:
                body.Children.Add(Kit.Text("No problem. You can take the tour any time from Settings > General > Take the tour.", look, Tokens.FsTitle, FontWeight.SemiBold));
                primary = Kit.Button(look, "Continue", () => Go(Stage.Hotkey), kind: ButtonKind.Primary);
                body.Children.Add(primary);
                break;
            case Stage.Tour:
                primary = Tour(body);
                break;
            case Stage.Hotkey:
                primary = HotkeyStep(body);
                break;
            case Stage.Folder:
                primary = FolderStep(body);
                break;
            default:
                primary = AskStep(body);
                break;
        }

        if (error is { } shown)
        {
            body.Children.Add(Kit.Alert(shown, look));
        }

        Content = new ScrollViewer { Content = body };
        if (primary is { } focus)
        {
            Dispatcher.UIThread.Post(() => focus.Focus(), DispatcherPriority.Loaded);
        }
    }

    private Button Tour(StackPanel body)
    {
        var card = Onboarding.Steps[step];
        var general = settings.Box.Current.General;
        var keys = card.Hotkey switch
        {
            TourHotkey.Launcher => [HotkeySettings.Display(general.Hotkey)],
            TourHotkey.Explain => [HotkeySettings.Display(general.ExplainHotkey)],
            _ => card.Keys,
        };
        body.Children.Add(Kit.Caption($"Step {step + 1} of {Onboarding.Steps.Count}", look));
        body.Children.Add(Kit.Text(card.Title, look, Tokens.FsTitle, FontWeight.SemiBold));
        body.Children.Add(Kit.Text(card.Body, look));
        if (keys.Count > 0)
        {
            body.Children.Add(Kit.Line([.. keys.Select(key => (Control)Kit.Mono(key, look))]));
        }

        body.Children.Add(Kit.Caption("PageDown next, PageUp back, Esc to leave the tour.", look));
        var last = Onboarding.Next(step) is null;
        var next = Kit.Button(look, last ? "Finish" : "Next", Forward, kind: ButtonKind.Primary);
        body.Children.Add(Kit.Line(
            Kit.Button(look, "Back", () =>
            {
                step = Onboarding.Previous(step);
                Render();
            }, enabled: step > 0),
            Kit.Button(look, "Skip tour", EndTour),
            next));
        return next;
    }

    private Button HotkeyStep(StackPanel body)
    {
        var general = settings.Box.Current.General;
        body.Children.Add(Kit.Caption("Step 3 of 5", look));
        body.Children.Add(Kit.Text("Your " + Brand.DisplayName + " shortcut", look, Tokens.FsTitle, FontWeight.SemiBold));
        body.Children.Add(Kit.Line(Kit.Text("The bar opens with", look), Kit.Mono(HotkeySettings.Display(general.Hotkey), look)));
        var availability = Session.Hotkey(Session.Current);
        body.Children.Add(Kit.Caption(availability.Reason ?? "Change it any time in Settings > General.", look));
        if (skipped)
        {
            body.Children.Add(Kit.Caption("Tour skipped.", look));
        }

        var next = Kit.Button(look, "Next", () => Go(Stage.Folder), kind: ButtonKind.Primary);
        body.Children.Add(next);
        return next;
    }

    // Where screenshots go: Pictures/<App> unless the user picks another folder, checked before it is saved.
    private Button FolderStep(StackPanel body)
    {
        var options = SnipOptions.From(settings.Box.Current.Features.TryGetValue("snip", out var table) ? table : new TomlTable());
        body.Children.Add(Kit.Caption("Step 4 of 5", look));
        body.Children.Add(Kit.Text("Where should screenshots go?", look, Tokens.FsTitle, FontWeight.SemiBold));
        body.Children.Add(Kit.Mono(UserDirs.CaptureFolder(options), look));
        body.Children.Add(Kit.Caption("Change it any time in Settings > Snip.", look));
        var next = Kit.Button(look, "Next", () => Go(Stage.Ask), kind: ButtonKind.Primary);
        body.Children.Add(Kit.Line(Kit.Button(look, "Change", () => _ = PickFolder()), next));
        return next;
    }

    private async Task PickFolder()
    {
        var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Capture folder" }).ConfigureAwait(true);
        if (picked.Count > 0 && picked[0].TryGetLocalPath() is { } path)
        {
            error = SnipFiles.Check(path);
            if (error is null)
            {
                Save(c => SnipFiles.SetFolder(c, path));
            }
        }

        Render();
    }

    private Button AskStep(StackPanel body)
    {
        body.Children.Add(Kit.Caption("Step 5 of 5", look));
        body.Children.Add(Kit.Text("How should Ask answer?", look, Tokens.FsTitle, FontWeight.SemiBold));
        if (offers is null)
        {
            body.Children.Add(Kit.Caption("Looking for local servers…", look));
        }
        else if (offers.Count == 0)
        {
            body.Children.Add(Kit.Caption(Onboarding.NoneFound, look));
        }
        else
        {
            var choices = Kit.Stack();
            foreach (var offer in offers)
            {
                choices.Children.Add(Radio(offer.Label, offer.Hint, offer.Id));
            }

            choices.Children.Add(Radio("Skip, keep Ask off", "Turn it on later in Settings", null));
            body.Children.Add(choices);
        }

        var finish = Kit.Button(look, "Finish", Finish, kind: ButtonKind.Primary);
        body.Children.Add(Kit.Line(Kit.Button(look, "Check again", Detect), finish));
        return finish;
    }

    private RadioButton Radio(string label, string hint, string? id)
    {
        var radio = new RadioButton
        {
            GroupName = "ask-provider",
            IsChecked = chosen == id,
            Foreground = look.Text,
            Content = Kit.Stack(Kit.Text(label, look), Kit.Caption(hint, look)),
        };
        radio.Click += (_, _) => Choose(id);
        return radio;
    }

    private void Go(Stage next)
    {
        stage = next;
        error = null;
        if (next == Stage.Ask)
        {
            Detect();
        }

        Render();
    }

    private void Forward()
    {
        if (Onboarding.Next(step) is { } following)
        {
            step = following;
            Render();
            return;
        }

        EndTour();
    }

    // Finished or skipped, the tutorial counts as done, as on Windows; first run goes on to the hotkey.
    private void EndTour()
    {
        Save(c => c.General.TutorialDone = true);
        if (tourOnly)
        {
            Close();
            return;
        }

        step = 0;
        Go(Stage.Hotkey);
    }

    // Probes only the local presets' localhost ports, off the UI thread; nothing is enabled until the user picks.
    private void Detect()
    {
        offers = null;
        _ = Task.Run(async () =>
        {
            using var http = new HttpClient(ProviderHttp.PlainHandler());
            var found = await LocalDetect.Detect(http, LocalDetect.ProbeTimeout, CancellationToken.None).ConfigureAwait(false);
            Dispatcher.UIThread.Post(() =>
            {
                offers = Onboarding.Offers(found);
                if (stage == Stage.Ask)
                {
                    Render();
                }
            });
        });
        Render();
    }

    private void Choose(string? id)
    {
        var previous = chosen;
        if (Save(c => Onboarding.Choose(previous, id, c)))
        {
            chosen = id;
        }

        Render();
    }

    private void Finish()
    {
        if (!Save(c => c.General.FirstRunDone = true))
        {
            Render();
            return;
        }

        Close();
        finished();
    }

    private bool Save(Action<AppConfig> edit)
    {
        try
        {
            settings.Edit(edit);
            error = null;
            return true;
        }
        catch (FeatureException e)
        {
            error = e.Message;
            return false;
        }
    }
}
