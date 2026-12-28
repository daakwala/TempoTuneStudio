using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace TempoTuneStudio.Desktop;

public sealed partial class MainWindow : Window
{
    private const long SkipUs = 5_000_000;

    private string? path;
    private PreviewPlayer? player;
    private bool opening;
    private bool showingPosition; // the slider is following the player, not the user

    private CancellationTokenSource? keySearch;
    private KeyEstimate? key;
    private string keyMessage = "";

    private CancellationTokenSource? export; // set while an export is running
    private Task exportTask = Task.CompletedTask;
    private double exportProgress;
    private string? lastExport;
    private bool closing;

    // Needed by Avalonia's previewer
    public MainWindow() : this(null)
    {
    }

    public MainWindow(string? initialFile)
    {
        InitializeComponent();
        BuildMenu();
        Opened += async (_, _) =>
        {
            RequestAnimationFrame(OnFrame);
            if (initialFile != null) await Open(initialFile);
        };
        Closing += OnClosing;
        Closed += (_, _) =>
        {
            keySearch?.Cancel();
            player?.Dispose();
            player = null; // one more frame may still be on its way
        };
        KeyDown += OnKeyDown;
    }

    private Edit CurrentEdit => Edit.Nearest(Pitch.Value, Tempo.Value / 100);
    private bool IsReady => player != null && export == null;
    private bool HasPicture => player?.Info.Picture != null;

    // Opening

    private async void OnOpenClick(object? sender, RoutedEventArgs e) => await ChooseFile();

    private async Task ChooseFile()
    {
        var files = await StorageProvider.OpenFilePickerAsync(
            new FilePickerOpenOptions { Title = "Choose a video or audio file" });
        var chosen = files.FirstOrDefault()?.TryGetLocalPath();
        if (chosen != null) await Open(chosen);
    }

    internal async Task Open(string file)
    {
        if (opening || export != null) return;
        opening = true;
        var name = Path.GetFileName(file);
        Message.Text = $"Opening {name}…";
        ResultPanel.IsVisible = false;
        keySearch?.Cancel();
        key = null;
        keyMessage = "";
        var previous = player;
        player = null;
        UpdateControls();
        try
        {
            var opened = await Task.Run(() =>
            {
                previous?.Dispose();
                return new PreviewPlayer(file, MediaInfo.Read(file));
            });
            opened.Edit = CurrentEdit;
            Picture.Reset(opened.Info.Picture);
            SoundOnly.IsVisible = opened.Info.Picture == null;
            Message.Text = name;
            path = file;
            player = opened;
            opened.Play();
            _ = FindKey(file, opened.Info);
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
            opening = false;
            UpdateControls();
        }
    }

    private async Task FindKey(string file, MediaInfo info)
    {
        var search = keySearch = new CancellationTokenSource();
        keyMessage = "Estimating the key…";
        KeyEstimate? found = null;
        try
        {
            found = await Task.Run(() => KeyEstimator.Estimate(file, info, search.Token));
        }
        catch (Exception e)
        {
            if (e is not (OperationCanceledException or MediaException)) Console.Error.WriteLine(e);
        }
        if (search != keySearch || search.IsCancellationRequested) return;
        key = found;
        keyMessage = found == null ? "No clear key found" : "";
        UpdateControls();
    }

    // Playing

    /// <summary>Runs once for each picture the screen shows.</summary>
    private void OnFrame(TimeSpan time)
    {
        RequestAnimationFrame(OnFrame);
        if (export != null)
        {
            var progress = Volatile.Read(ref exportProgress);
            ExportProgress.Value = progress;
            ExportPercent.Text = $"{Math.Floor(progress * 100)}%";
        }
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
        if (player.Error is { } error) Message.Text = error;
    }

    private void OnPlayClick(object? sender, RoutedEventArgs e) => TogglePlaying();

    private void TogglePlaying()
    {
        if (!IsReady) return;
        if (player!.IsPlaying) player.Pause();
        else player.Play();
    }

    private void Skip(long us) => player?.SeekTo(player.PositionUs + us);

    private void OnPositionChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (!showingPosition) player?.SeekTo((long)(e.NewValue * 1000));
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        // Buttons use the space bar too, and have had their turn by now
        if (e.Key != Key.Space || e.KeyModifiers != KeyModifiers.None || !IsReady) return;
        TogglePlaying();
        e.Handled = true;
    }

    // Pitch and tempo

    private void OnEditChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        // Also called while the window is being built
        if (PitchValue == null || TempoValue == null) return;
        var edit = CurrentEdit;
        PitchValue.Text = $"{EditorFormat.Pitch(edit.Pitch)} st";
        TempoValue.Text = $"{Math.Round(edit.Tempo * 100)}%";
        if (player != null) player.Edit = edit;
        UpdateControls();
    }

    private void OnResetPitch(object? sender, RoutedEventArgs e) => Pitch.Value = 0;

    private void OnResetTempo(object? sender, RoutedEventArgs e) => Tempo.Value = 100;

    private void Apply(Preset preset)
    {
        Pitch.Value = preset.Edit.Pitch;
        Tempo.Value = preset.Edit.Tempo * 100;
    }

    // Exporting

    private async void OnExportClick(object? sender, RoutedEventArgs e)
    {
        if (!HasPicture)
        {
            await ChooseTarget(ExportFormat.Sound);
            return;
        }
        var video = new MenuItem { Header = "Video with sound…" };
        video.Click += async (_, _) => await ChooseTarget(ExportFormat.Video);
        var sound = new MenuItem { Header = "Sound only…" };
        sound.Click += async (_, _) => await ChooseTarget(ExportFormat.Sound);
        new MenuFlyout { Items = { video, sound }, Placement = PlacementMode.BottomEdgeAlignedRight }
            .ShowAt(ExportButton);
    }

    private async Task ChooseTarget(ExportFormat format)
    {
        if (!IsReady || path == null) return;
        player!.Pause();
        var isVideo = format == ExportFormat.Video;
        var extension = isVideo ? "mp4" : "m4a";
        var target = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = isVideo ? "Export video with sound" : "Export sound only",
            SuggestedFileName = SuggestedName(path, CurrentEdit) + "." + extension,
            SuggestedStartLocation = Path.GetDirectoryName(path) is { Length: > 0 } folder
                ? await StorageProvider.TryGetFolderFromPathAsync(folder)
                : null,
            DefaultExtension = extension,
            FileTypeChoices =
            [
                new FilePickerFileType(isVideo ? "MP4 video" : "M4A sound")
                {
                    Patterns = [$"*.{extension}"],
                    AppleUniformTypeIdentifiers = [isVideo ? "public.mpeg-4" : "com.apple.m4a-audio"]
                }
            ],
            ShowOverwritePrompt = true
        });
        if (target?.TryGetLocalPath() is { } chosen) await Export(format, WithExtension(chosen, extension));
    }

    /// <summary>For example "song (pitch -2, tempo 85%)".</summary>
    internal static string SuggestedName(string source, Edit edit)
    {
        List<string> changes = [];
        if (edit.Pitch != 0) changes.Add($"pitch {EditorFormat.Pitch(edit.Pitch).Replace('−', '-')}");
        if (edit.Tempo != 1) changes.Add($"tempo {Math.Round(edit.Tempo * 100)}%");
        return $"{Path.GetFileNameWithoutExtension(source)} ({(changes.Count == 0 ? "copy" : string.Join(", ", changes))})";
    }

    /// <summary>
    /// Adds the ending if the user left it out. The save window has not asked about replacing a
    /// file by that name, so another name is used if there is one.
    /// </summary>
    internal static string WithExtension(string chosen, string extension)
    {
        if (chosen.EndsWith("." + extension, StringComparison.OrdinalIgnoreCase)) return chosen;
        var result = $"{chosen}.{extension}";
        for (var i = 2; File.Exists(result); i++) result = $"{chosen} {i}.{extension}";
        return result;
    }

    internal Task Export(ExportFormat format, string target)
    {
        if (!IsReady) return Task.CompletedTask;
        return exportTask = RunExport(format, target);
    }

    private async Task RunExport(ExportFormat format, string target)
    {
        var (source, info, edit) = (path!, player!.Info, CurrentEdit);
        player.Pause();
        using var cancel = export = new CancellationTokenSource();
        Volatile.Write(ref exportProgress, 0);
        UpdateControls();
        string? problem;
        try
        {
            await Task.Run(() => Exporter.Run(
                source, info, edit, format, target, p => Volatile.Write(ref exportProgress, p), cancel.Token));
            lastExport = target;
            problem = null;
        }
        catch (OperationCanceledException)
        {
            problem = "Export cancelled";
        }
        catch (Exception e)
        {
            if (e is not MediaException) Console.Error.WriteLine(e);
            problem = e is MediaException ? e.Message : ExportFile.Failed().Message;
        }
        export = null;
        Result.Text = problem ?? $"Export complete: {Path.GetFileName(target)}";
        ShowButton.IsVisible = problem == null;
        ResultPanel.IsVisible = true;
        UpdateControls();
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => CancelExport();

    private void CancelExport() => export?.Cancel();

    private void OnShowClick(object? sender, RoutedEventArgs e) => ShowLastExport();

    private void ShowLastExport()
    {
        if (lastExport == null) return;
        try
        {
            if (OperatingSystem.IsWindows()) Process.Start("explorer.exe", $"/select,\"{lastExport}\"");
            else if (OperatingSystem.IsMacOS()) Process.Start("open", ["-R", lastExport]);
            else Process.Start("xdg-open", [Path.GetDirectoryName(lastExport)!]);
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e);
            Result.Text = $"Saved as {lastExport}";
        }
    }

    // Closing

    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (export == null || closing) return;
        e.Cancel = true;
        var stop = await Dialogs.Ask(
            this, "An export is still running", "If you close the app now, the export is stopped and not saved.",
            "Keep exporting", "Stop and close");
        if (!stop) return;
        closing = true;
        CancelExport();
        await exportTask;
        Close();
    }

    /// <summary>Makes everything on screen, including the menus, fit what can be done now.</summary>
    private void UpdateControls()
    {
        var edit = CurrentEdit;
        OpenButton.IsEnabled = !opening && export == null;
        ExportButton.IsEnabled = IsReady;
        Transport.IsEnabled = IsReady;
        PitchRow.IsEnabled = TempoRow.IsEnabled = export == null;
        ExportPanel.IsVisible = export != null;
        if (export != null) ResultPanel.IsVisible = false;
        KeyLine.Text = key == null
            ? keyMessage
            : $"Estimated key: {key.Describe(0)}" + (edit.Pitch == 0 ? "" : $"  →  {key.Describe(edit.Pitch)}");
        var duration = (player?.Info.DurationUs ?? 0) / 1000;
        Status.Text = player == null || edit.Tempo == 1
            ? ""
            : $"Length {EditorFormat.Length(duration)} → {EditorFormat.Length((long)(duration / edit.Tempo))}";
        UpdateMenu();
    }
}
