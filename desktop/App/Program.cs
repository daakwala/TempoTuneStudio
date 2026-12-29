using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;

namespace TempoTuneStudio.Desktop;

internal static class Program
{
    /// <summary>Opens the file given on the command line, if there is one.</summary>
    [STAThread]
    public static int Main(string[] args) =>
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<DesktopApp>().UsePlatformDetect().LogToTrace();
}

public sealed partial class DesktopApp : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow(desktop.Args?.FirstOrDefault());
            desktop.MainWindow = window;
            // A Mac sends files opened with the app this way, not on the command line
            if (this.TryGetFeature<IActivatableLifetime>() is { } activation)
            {
                activation.Activated += async (_, e) =>
                {
                    if (e is FileActivatedEventArgs { Files: [var file, ..] } && file.TryGetLocalPath() is { } path)
                    {
                        await window.Open(path);
                    }
                };
            }
        }
        base.OnFrameworkInitializationCompleted();
    }

    private void OnAboutClick(object? sender, EventArgs e)
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: { } window })
        {
            _ = Dialogs.About(window);
        }
    }
}
