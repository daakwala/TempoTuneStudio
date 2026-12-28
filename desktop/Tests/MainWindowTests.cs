using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;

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
        Assert.False(Get<Control>(window, "PitchRow").IsEnabled);
        Assert.False(Get<Button>(window, "OpenButton").IsEnabled);
        Assert.False(Menu(window, "Slowed").IsEnabled);
        Assert.True(Menu(window, "Cancel export").IsEnabled);
        Assert.True(Get<Control>(window, "ExportPanel").IsVisible);
        await export;
        Assert.Equal("Export complete: from window.mp4", Get<TextBlock>(window, "Result").Text);
        Assert.InRange(MediaInfo.Read(target).DurationUs, 17_900_000, 18_200_000);
        Assert.True(Get<Control>(window, "PitchRow").IsEnabled);
        Assert.False(Get<Control>(window, "ExportPanel").IsVisible);
        Assert.True(Menu(window, "Show last export in folder").IsEnabled);
    });

    [Fact]
    public Task AnExportCanBeCancelled() => OnWindow(async window =>
    {
        await window.Open(media.FlashAndBeep);
        var target = media.PathOf("cancelled.mp4");
        var export = window.Export(ExportFormat.Video, target);
        ((Avalonia.Interactivity.Interactive)Get<Button>(window, "CancelButton"))
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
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
        await WaitUntil(() => line.Text!.StartsWith("Estimated key: A major"));
        Get<Slider>(window, "Pitch").Value = 2;
        Assert.Matches("→  B major", line.Text!);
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
