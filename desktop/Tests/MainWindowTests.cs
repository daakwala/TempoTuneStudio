using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace TempoTuneStudio.Desktop.Tests;

/// <summary>Uses the real window, only without a screen.</summary>
public sealed class MainWindowTests(TestMedia media) : IClassFixture<TestMedia>, IDisposable
{
    private readonly HeadlessUnitTestSession session = HeadlessUnitTestSession.StartNew(typeof(MainWindowTests));

    // Found by name by the session
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<DesktopApp>().UseHeadless(new AvaloniaHeadlessPlatformOptions());

    public void Dispose() => session.Dispose();

    private Task OnWindow(Func<MainWindow, Task> test) => session.Dispatch(async () =>
    {
        SDL.SDL3.SDL_SetHint(SDL.SDL3.SDL_HINT_AUDIO_DRIVER, "dummy"u8);
        var window = new MainWindow();
        window.Show();
        await test(window);
        window.Close();
        return true;
    }, CancellationToken.None);

    private static T Get<T>(MainWindow window, string name) where T : Control => window.FindControl<T>(name)!;

    private static NativeMenuItem Menu(MainWindow window, string name)
    {
        static IEnumerable<NativeMenuItem> All(NativeMenu menu) => menu.Items.OfType<NativeMenuItem>()
            .SelectMany(i => i.Menu == null ? [i] : All(i.Menu).Prepend(i));
        return All(NativeMenu.GetMenu(window)!).Single(i => i.Header == name);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var i = 0; !condition(); i++)
        {
            Assert.True(i < 500, "Timed out");
            await Task.Delay(10);
        }
    }

    [Fact]
    public Task MenusOfferWhatCanBeDone() => OnWindow(async window =>
    {
        Assert.True(Menu(window, "Open…").IsEnabled);
        Assert.False(Menu(window, "Export video with sound…").IsEnabled);
        Assert.False(Menu(window, "Play or pause").IsEnabled);

        await window.Open(media.FlashAndBeep);
        Assert.True(Menu(window, "Export video with sound…").IsEnabled);
        Assert.True(Get<Button>(window, "ExportButton").IsEnabled);

        await window.Open(media.Make("tone.m4a", "-f", "lavfi", "-i", "sine=d=1", "-c:a", "aac"));
        Assert.False(Menu(window, "Export video with sound…").IsEnabled);
        Assert.True(Menu(window, "Export sound only…").IsEnabled);
    });

    [Fact]
    public Task ExportingSavesTheFileAndLocksTheControlsMeanwhile() => OnWindow(async window =>
    {
        await window.Open(media.FlashAndBeep);
        Get<Slider>(window, "Tempo").Value = 50;
        Assert.Equal("Length 0:09 → 0:18", Get<TextBlock>(window, "Status").Text);
        var target = media.PathOf("from window.mp4");
        var export = window.Export(ExportFormat.Video, target);
        Assert.False(Get<Control>(window, "Controls").IsEnabled);
        Assert.False(Get<Button>(window, "OpenButton").IsEnabled);
        Assert.False(Menu(window, "Slowed").IsEnabled);
        Assert.True(Menu(window, "Cancel export").IsEnabled);
        Assert.True(Get<Control>(window, "ExportPanel").IsVisible);
        await export;
        Assert.Equal("Export complete: from window.mp4", Get<TextBlock>(window, "Result").Text);
        Assert.InRange(MediaInfo.Read(target).DurationUs, 17_900_000, 18_200_000);
        Assert.True(Get<Control>(window, "Controls").IsEnabled);
        Assert.False(Get<Control>(window, "ExportPanel").IsVisible);
        Assert.True(Menu(window, "Show last export in folder").IsEnabled);
    });

    [Fact]
    public Task AnExportCanBeCancelled() => OnWindow(async window =>
    {
        await window.Open(media.FlashAndBeep);
        var target = media.PathOf("cancelled.mp4");
        var export = window.Export(ExportFormat.Video, target);
        await Click(window, "CancelButton");
        await export;
        Assert.Equal("Export cancelled", Get<TextBlock>(window, "Result").Text);
        Assert.False(File.Exists(target));
    });

    [Fact]
    public Task ClosingDuringAnExportAsksFirst() => OnWindow(async window =>
    {
        await window.Open(media.FlashAndBeep);
        var export = window.Export(ExportFormat.Video, media.PathOf("closing.mp4"));
        window.Close();
        Assert.True(window.IsVisible);
        var question = Assert.Single(window.OwnedWindows);
        question.Close(true);
        await WaitUntil(() => !window.IsVisible);
        Assert.True(export.IsCompleted);
        Assert.False(File.Exists(media.PathOf("closing.mp4")));
    });

    [Fact]
    public Task TheKeyFollowsThePitch() => OnWindow(async window =>
    {
        await window.Open(media.Make("chord.m4a", "-f", "lavfi", "-i",
            "aevalsrc='0.2*sin(2*PI*110*t)+0.2*sin(2*PI*440*t)+0.2*sin(2*PI*554.37*t)+0.2*sin(2*PI*659.26*t)':d=5",
            "-c:a", "aac"));
        var line = Get<TextBlock>(window, "KeyLine");
        await WaitUntil(() => line.Text!.StartsWith("Key A major"));
        Get<Slider>(window, "Pitch").Value = 2;
        Assert.Matches("^Key A major → B major", line.Text!);
    });

    private static Task Click(MainWindow window, string name)
    {
        Get<Button>(window, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        return Task.CompletedTask;
    }

    private static Point CentreOf(MainWindow window, Control control) =>
        control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;

    [Fact]
    public Task TheWindowFitsOnALaptop() => OnWindow(window =>
    {
        window.FitInto(new Size(1280, 672));
        Assert.Equal((1160, 632), (window.Width, window.Height));
        return Task.CompletedTask;
    });

    [Fact]
    public Task TheStartScreenComesBackAndExplainsProblems() => OnWindow(async window =>
    {
        var (home, editor) = (Get<Control>(window, "Home"), Get<Control>(window, "Editor"));
        Assert.True(home.IsVisible && !editor.IsVisible);
        await window.Open(media.FlashAndBeep);
        Assert.True(!home.IsVisible && editor.IsVisible);
        await Click(window, "BackButton");
        Assert.True(home.IsVisible && !editor.IsVisible);
        Assert.False(Menu(window, "Export sound only…").IsEnabled);

        var broken = media.PathOf("broken.mp4");
        File.WriteAllText(broken, "not a video");
        await window.Open(broken);
        Assert.True(home.IsVisible);
        Assert.StartsWith("Couldn't load broken.mp4.", Get<TextBlock>(window, "HomeError").Text);
        await window.Open(media.FlashAndBeep);
        Assert.True(editor.IsVisible);
        Assert.False(Get<Control>(window, "HomeError").IsVisible);
    });

    [Fact]
    public Task LinksAreCheckedWhileTyping() => OnWindow(async window =>
    {
        var (link, open) = (Get<TextBox>(window, "Link"), Get<Button>(window, "OpenLinkButton"));
        link.Text = "ftp://example.com/a.mp4";
        await WaitUntil(() => Get<Control>(window, "LinkProblem").IsVisible);
        Assert.False(open.IsEnabled);
        link.Text = "https://example.com/a.mp4";
        await WaitUntil(() => open.IsEnabled);
        Assert.False(Get<Control>(window, "LinkProblem").IsVisible);
    });

    [Fact]
    public Task ALinkOpensAndItsDownloadIsDeletedAfterwards() => OnWindow(async window =>
    {
        using var server = new TestServer(File.ReadAllBytes(media.FlashAndBeep));
        await window.OpenLink(server.Address + "my%20clip.mp4");
        Assert.Equal("my clip.mp4", Get<TextBlock>(window, "Message").Text);
        Assert.Single(TestServer.Downloads("my clip.mp4"));
        await Click(window, "BackButton");
        Assert.Empty(TestServer.Downloads("my clip.mp4"));

        await window.OpenLink(server.Address + "missing");
        Assert.Equal("The server answered with error 404", Get<TextBlock>(window, "HomeError").Text);
        Assert.True(Get<Control>(window, "LinkPanel").IsVisible);
    });

    [Fact]
    public Task ThePresetThatMatchesIsMarked() => OnWindow(async window =>
    {
        await window.Open(media.FlashAndBeep);
        string[] Marked() => [.. Get<Panel>(window, "Presets").Children.OfType<Button>()
            .Where(b => b.Classes.Contains("on")).Select(b => (string)b.Content!)];
        Assert.Equal(["Original"], Marked());
        Get<Slider>(window, "Pitch").Value = -1;
        Assert.Equal(["Half step down"], Marked());
        Get<Slider>(window, "Tempo").Value = 99;
        Assert.Empty(Marked());
    });

    [Fact]
    public Task ThePadChangesBothValues() => OnWindow(async window =>
    {
        await window.Open(media.FlashAndBeep);
        window.UpdateLayout();
        var pad = Get<TunePad>(window, "Pad");
        var (pitch, tempo) = (Get<Slider>(window, "Pitch"), Get<Slider>(window, "Tempo"));
        Point At(double p, double t) => pad.TranslatePoint(pad.PointOf(p, t), window)!.Value;

        window.MouseDown(At(0, 100), MouseButton.Left);
        window.MouseMove(At(6, 150));
        Assert.InRange(pitch.Value, 5.5, 6.5);
        Assert.InRange(tempo.Value, 148, 152);
        window.MouseMove(new Point(0, 5000)); // stops at the edge
        Assert.Equal((-12, 50), (pitch.Value, tempo.Value));
        window.MouseMove(At(4, 100) + new Point(2, 0)); // close to the original tempo
        Assert.Equal(100, tempo.Value);
        window.MouseUp(At(4, 100), MouseButton.Left);
        window.MouseMove(At(-6, 60));
        Assert.Equal(100, tempo.Value);
    });

    [Fact]
    public Task HoldingPlaysTheOriginalAndGoesBackToThePause() => OnWindow(async window =>
    {
        await window.Open(media.FlashAndBeep);
        var button = Get<HoldButton>(window, "CompareButton");
        Assert.False(button.IsEnabled);
        Get<Slider>(window, "Pitch").Value = 3;
        Assert.True(button.IsEnabled);
        window.UpdateLayout();
        await Click(window, "PlayButton");
        Assert.False(window.IsPlaying);

        window.MouseDown(CentreOf(window, button), MouseButton.Left);
        Assert.Equal((true, Edit.None), (window.IsPlaying, window.PlayedEdit));
        Assert.Equal(3, Get<Slider>(window, "Pitch").Value);
        window.MouseUp(CentreOf(window, button), MouseButton.Left);
        Assert.Equal((false, new Edit(3, 1)), (window.IsPlaying, window.PlayedEdit));
    });

    [Fact]
    public Task ShortcutsWorkWhereTheWindowHasTheMenu() => OnWindow(async window =>
    {
        if (OperatingSystem.IsMacOS()) return; // the system's menu bar does this
        await window.Open(media.FlashAndBeep);
        window.KeyPress(Key.Up, RawInputModifiers.Control, PhysicalKey.ArrowUp, null);
        Assert.Equal(0.5, Get<Slider>(window, "Pitch").Value);
        window.KeyPress(Key.Down, RawInputModifiers.Control | RawInputModifiers.Shift, PhysicalKey.ArrowDown, null);
        Assert.Equal(99, Get<Slider>(window, "Tempo").Value);
    });

    [Fact]
    public Task AVideoFillsTheScreenAndGoesBack() => OnWindow(async window =>
    {
        var (button, item) = (Get<Button>(window, "FullScreenButton"), Menu(window, "Full screen"));
        var (stage, side, header) =
            (Get<Control>(window, "Stage"), Get<Control>(window, "Side"), Get<Control>(window, "Header"));
        Assert.False(item.IsEnabled);
        await window.Open(media.FlashAndBeep);
        Assert.True(button.IsVisible && item.IsEnabled);
        window.UpdateLayout();
        var before = stage.Bounds;

        void AssertFull(bool full)
        {
            window.UpdateLayout();
            Assert.Equal(full, window.IsFullScreen);
            Assert.Equal(full ? WindowState.FullScreen : WindowState.Maximized, window.WindowState);
            Assert.Equal((!full, !full), (side.IsVisible, header.IsVisible));
            if (full) Assert.Equal(window.ClientSize, stage.Bounds.Size);
            else Assert.Equal(before, stage.Bounds);
        }

        window.WindowState = WindowState.Maximized;
        window.UpdateLayout();
        before = stage.Bounds;
        window.MouseDown(CentreOf(window, button), MouseButton.Left);
        window.MouseUp(CentreOf(window, button), MouseButton.Left);
        AssertFull(true);
        // The space bar pauses, although the full screen button was used last
        window.KeyPress(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
        window.KeyRelease(Key.Space, RawInputModifiers.None, PhysicalKey.Space, " ");
        Assert.False(window.IsPlaying);
        AssertFull(true);
        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        AssertFull(false);

        if (!OperatingSystem.IsMacOS())
        {
            window.KeyPress(Key.F11, RawInputModifiers.None, PhysicalKey.F11, null);
            AssertFull(true);
            window.KeyPress(Key.F11, RawInputModifiers.None, PhysicalKey.F11, null);
            AssertFull(false);
        }

        await Click(window, "FullScreenButton");
        AssertFull(true);
        await window.Export(ExportFormat.Sound, media.PathOf("from full screen.m4a"));
        AssertFull(false);

        await Click(window, "FullScreenButton");
        await window.Open(media.Make("song.m4a", "-f", "lavfi", "-i", "sine=d=1", "-c:a", "aac"));
        AssertFull(false);
        Assert.False(button.IsVisible || item.IsEnabled);
    });

    [Fact]
    public Task TheBarOverAFullScreenVideoHidesUntilTheMouseMoves() => OnWindow(async window =>
    {
        await window.Open(media.FlashAndBeep);
        await Click(window, "FullScreenButton");
        var bar = Get<Control>(window, "Bar");
        Assert.Equal(1, bar.Opacity);
        await WaitUntil(() => bar.Opacity == 0);
        Assert.False(bar.IsHitTestVisible);
        window.MouseMove(new Point(100, 100));
        Assert.Equal(1, bar.Opacity);
        Assert.True(bar.IsHitTestVisible);
    });

    [Theory]
    [InlineData(0f, 1f, "a.b (copy)")]
    [InlineData(-2f, 0.85f, "a.b (pitch -2, tempo 85%)")]
    [InlineData(3f, 1f, "a.b (pitch +3)")]
    public void ExportsGetANameThatSaysWhatChanged(float pitch, float tempo, string expected) =>
        Assert.Equal(expected, MainWindow.SuggestedName(media.PathOf("a.b.mp4"), new Edit(pitch, tempo)));

    [Fact]
    public void AMissingEndingIsAddedWithoutReplacingAnotherFile()
    {
        File.WriteAllText(media.PathOf("taken.mp4"), "");
        Assert.Equal(media.PathOf("taken 2.mp4"), MainWindow.WithExtension(media.PathOf("taken"), "mp4"));
        Assert.Equal(media.PathOf("taken.mp4"), MainWindow.WithExtension(media.PathOf("taken.mp4"), "mp4"));
        Assert.Equal(media.PathOf("v1.5.mp4"), MainWindow.WithExtension(media.PathOf("v1.5"), "mp4"));
    }
}
