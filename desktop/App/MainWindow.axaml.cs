using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace TempoTuneStudio.Desktop;

public sealed partial class MainWindow : Window
{
    private PreviewPlayer? player;
    private bool opening;
    private bool showingPosition; // the slider is following the player, not the user

    // Needed by Avalonia's previewer
    public MainWindow() : this(null)
    {
    }

    public MainWindow(string? initialFile)
    {
        InitializeComponent();
        Opened += async (_, _) =>
        {
            RequestAnimationFrame(OnFrame);
            if (initialFile != null) await Open(initialFile);
        };
        Closed += (_, _) => player?.Dispose();
    }

    private Edit CurrentEdit => Edit.Nearest(Pitch.Value, Tempo.Value / 100);

    private async void OnOpenClick(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(
            new FilePickerOpenOptions { Title = "Choose a video or audio file" });
        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (path != null) await Open(path);
    }

    private async Task Open(string path)
    {
        if (opening) return;
        opening = true;
        OpenButton.IsEnabled = false;
        var name = Path.GetFileName(path);
        Message.Text = $"Opening {name}…";
        var previous = player;
        player = null;
        try
        {
            var opened = await Task.Run(() =>
            {
                previous?.Dispose();
                return new PreviewPlayer(path, MediaInfo.Read(path));
            });
            opened.Edit = CurrentEdit;
            Picture.Reset(opened.Info.Picture);
            SoundOnly.IsVisible = opened.Info.Picture == null;
            Message.Text = name;
            player = opened;
            opened.Play();
        }
        catch (Exception e)
        {
            if (e is not MediaException) Console.Error.WriteLine(e);
            Picture.Reset(null);
            SoundOnly.IsVisible = false;
            Message.Text = $"{name}: {(e is MediaException ? e.Message : "Could not read file")}";
        }
        finally
        {
            Transport.IsEnabled = player != null;
            OpenButton.IsEnabled = true;
            opening = false;
        }
    }

    /// <summary>Runs once for each picture the screen shows.</summary>
    private void OnFrame(TimeSpan time)
    {
        RequestAnimationFrame(OnFrame);
        if (player == null) return;

        if (player.TakeFrame() is { } frame) Picture.Show(frame);
        var position = player.PositionUs / 1000;
        var duration = player.Info.DurationUs / 1000;
        showingPosition = true;
        Seek.Maximum = Math.Max(1, duration);
        Seek.Value = position;
        showingPosition = false;
        Time.Text = $"{EditorFormat.Length(position)} / {EditorFormat.Length(duration)}";
        PlayButton.Content = player.IsPlaying ? "Pause" : "Play";
        Status.Text = player.Error ??
            (player.Info.Picture == null ? "" : $"Skipped frames: {player.SkippedFrames}");
    }

    private void OnPlayClick(object? sender, RoutedEventArgs e)
    {
        if (player is { IsPlaying: true }) player.Pause();
        else player?.Play();
    }

    private void OnPositionChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (!showingPosition) player?.SeekTo((long)(e.NewValue * 1000));
    }

    private void OnEditChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        // Also called while the window is being built
        if (PitchValue == null || TempoValue == null) return;
        var edit = CurrentEdit;
        PitchValue.Text = $"{EditorFormat.Pitch(edit.Pitch)} st";
        TempoValue.Text = $"{Math.Round(edit.Tempo * 100)}%";
        if (player != null) player.Edit = edit;
    }

    private void OnResetPitch(object? sender, RoutedEventArgs e) => Pitch.Value = 0;

    private void OnResetTempo(object? sender, RoutedEventArgs e) => Tempo.Value = 100;
}
