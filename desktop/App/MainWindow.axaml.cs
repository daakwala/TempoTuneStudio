using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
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

    private CancellationTokenSource? download; // set while a link is being opened
    private double? downloadProgress;

    // While comparing, the preview plays the untouched sound
    private bool comparing;
    private bool playedBeforeComparing;

    // Needed by Avalonia's previewer
    public MainWindow() : this(null)
    {
    }

    public MainWindow(string? initialFile)
    {
        InitializeComponent();
        if (Screens.Primary is { } screen) FitInto(screen.WorkingArea.Size.ToSize(screen.Scaling));
        BuildPresets();
        BuildMenu();
        UpdateControls();
        Pad.Chosen += (pitch, tempo) => (Pitch.Value, Tempo.Value) = (pitch, tempo);
        CompareButton.Switched += on => Compare(on ?? !comparing);
        Opened += async (_, _) =>
        {
            RequestAnimationFrame(OnFrame);
            _ = Task.Run(Links.RemoveOld);
            if (initialFile != null) await Open(initialFile);
        };
        Closing += OnClosing;
        Closed += (_, _) =>
        {
            download?.Cancel();
            CloseFile();
        };
        KeyDown += OnKeyDown;
        WatchFullScreen();
    }

    /// <summary>Laptops with enlarged text have little room, often no more than 1280 by 672.</summary>
    internal void FitInto(Size room)
    {
        const double titleBar = 40;
        Width = Math.Clamp(Width, MinWidth, Math.Max(MinWidth, room.Width));
        Height = Math.Clamp(Height, MinHeight, Math.Max(MinHeight, room.Height - titleBar));
    }

    private Edit CurrentEdit => Edit.Nearest(Pitch.Value, Tempo.Value / 100);
    internal bool IsPlaying => player?.IsPlaying == true;
    internal Edit? PlayedEdit => player?.Edit;
    private bool IsReady => player != null && export == null;
    private bool CanOpen => !opening && export == null && download == null;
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
        if (!CanOpen) return;
        opening = true;
        var name = Path.GetFileName(file);
        HomeError.IsVisible = false;
        ResultPanel.IsVisible = false;
        var previous = CloseFile(dispose: false);
        Message.Text = $"Opening {name}…";
        UpdateControls();
        try
        {
            var opened = await Task.Run(() =>
            {
                previous?.Dispose();
                if (path != null && path != file) Links.Forget(path);
                return new PreviewPlayer(file, MediaInfo.Read(file));
            });
            opened.Edit = CurrentEdit;
            Picture.Reset(opened.Info.Picture);
            SoundOnly.IsVisible = opened.Info.Picture == null;
            Message.Text = name;
            path = file;
            player = opened;
            opened.Play();
            _ = Survey(file, opened.Info);
        }
        catch (Exception e)
        {
            if (e is not MediaException) Console.Error.WriteLine(e);
            path = null;
            Links.Forget(file);
            ShowHomeError($"Couldn't load {name}. {(e is MediaException ? e.Message : "Could not read file")}");
        }
        finally
        {
            opening = false;
            UpdateControls();
        }
    }

    /// <summary>Stops playing and forgets the file. The player is returned if the caller disposes it.</summary>
    private PreviewPlayer? CloseFile(bool dispose = true)
    {
        Compare(false);
        keySearch?.Cancel();
        key = null;
        keyMessage = "";
        Wave.Loudness = null;
        var previous = player;
        player = null; // one more frame may still be on its way
        if (!dispose) return previous;
        previous?.Dispose();
        if (path != null) Links.Forget(path);
        path = null;
        return null;
    }

    private void OnBackClick(object? sender, RoutedEventArgs e) => GoHome();

    private void GoHome()
    {
        if (!CanOpen) return;
        CloseFile();
        Picture.Reset(null);
        ResultPanel.IsVisible = false;
        UpdateControls();
    }

    private void ShowHomeError(string text)
    {
        HomeError.Text = text;
        HomeError.IsVisible = true;
    }

    // Links

    private void OnLinkChanged(object? sender, TextChangedEventArgs e)
    {
        var problem = Links.Problem(LinkText);
        LinkProblem.Text = problem;
        LinkProblem.IsVisible = problem != null;
        OpenLinkButton.IsEnabled = Links.CanOpen(LinkText);
    }

    private string LinkText => Link.Text?.Trim() ?? "";

    private async void OnLinkKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || !Links.CanOpen(LinkText)) return;
        e.Handled = true;
        await OpenLink(LinkText);
    }

    private async void OnPasteClick(object? sender, RoutedEventArgs e)
    {
        var text = Clipboard == null ? null : await Clipboard.TryGetTextAsync();
        if (!string.IsNullOrWhiteSpace(text)) Link.Text = text.Trim();
    }

    private async void OnOpenLinkClick(object? sender, RoutedEventArgs e) => await OpenLink(LinkText);

    internal async Task OpenLink(string link)
    {
        if (!CanOpen) return;
        HomeError.IsVisible = false;
        downloadProgress = null;
        string? file = null;
        using (var cancel = download = new CancellationTokenSource())
        {
            UpdateControls();
            try
            {
                file = await Task.Run(() => Links.Download(link, p => downloadProgress = p, cancel.Token));
            }
            catch (OperationCanceledException)
            {
                // Nothing to report: the user asked for it
            }
            catch (Exception e)
            {
                if (e is not MediaException) Console.Error.WriteLine(e);
                ShowHomeError(e is MediaException ? e.Message : "The link could not be opened.");
            }
            download = null;
        }
        UpdateControls();
        if (file != null) await Open(file);
    }

    private void OnCancelDownloadClick(object? sender, RoutedEventArgs e) => download?.Cancel();

    private void FocusLink()
    {
        GoHome();
        Link.Focus();
        Link.SelectAll();
    }

    /// <summary>Reads the whole file once, for its key and for the picture of its loudness.</summary>
    private async Task Survey(string file, MediaInfo info)
    {
        var search = keySearch = new CancellationTokenSource();
        keyMessage = "Finding the key…";
        KeyEstimate? found = null;
        IReadOnlyList<float>? loudness = null;
        try
        {
            (found, loudness) = await Task.Run(() =>
            {
                using var reader = new SoundReader(file, info);
                var estimator = new KeyEstimator(info.SoundRate, info.SoundChannels);
                var map = new LoudnessMap(info);
                while (reader.Read() is { } samples)
                {
                    search.Token.ThrowIfCancellationRequested();
                    estimator.Listen(samples);
                    map.Listen(samples);
                }
                return (estimator.Result(), map.Result());
            });
        }
        catch (Exception e)
        {
            if (e is not (OperationCanceledException or MediaException)) Console.Error.WriteLine(e);
        }
        if (search != keySearch || search.IsCancellationRequested) return;
        key = found;
        keyMessage = found == null ? "No clear key" : "";
        Wave.Loudness = loudness;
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
            ExportPercent.Text = $"Exporting… {Math.Floor(progress * 100)}%";
            // Can be followed in the taskbar while the window is out of sight
            Title = $"{Math.Floor(progress * 100)}% exported - TempoTuneStudio";
        }
        if (download != null)
        {
            DownloadProgress.IsIndeterminate = downloadProgress == null;
            DownloadProgress.Value = downloadProgress ?? 0;
            DownloadText.Text = downloadProgress is { } done ? $"Downloading… {Math.Floor(done * 100)}%" : "Downloading…";
        }
        UpdateFullScreen();
        if (player == null) return;

        if (player.TakeFrame() is { } frame) Picture.Show(frame);
        var position = player.PositionUs / 1000;
        var duration = player.Info.DurationUs / 1000;
        showingPosition = true;
        Seek.Maximum = Math.Max(1, duration);
        Seek.Value = position;
        showingPosition = false;
        Wave.Played = Seek.Value / Seek.Maximum;
        Time.Text = $"{EditorFormat.Length(position)} / {EditorFormat.Length(duration)}";
        ShowPlaying(player.IsPlaying);
        if (player.Error is { } error) Message.Text = error;
    }

    private void ShowPlaying(bool isPlaying)
    {
        var name = isPlaying ? "Pause" : "Play";
        if (AutomationProperties.GetName(PlayButton) == name) return;
        AutomationProperties.SetName(PlayButton, name);
        PlayIcon.Data = (Geometry)this.FindResource(name + "Icon")!;
    }

    private void OnPlayClick(object? sender, RoutedEventArgs e) => TogglePlaying();

    private void TogglePlaying()
    {
        if (!IsReady) return;
        Compare(false);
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
        if (e.Key == Key.Escape && IsFullScreen)
        {
            LeaveFullScreen();
            e.Handled = true;
            return;
        }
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
        PitchValue.Text = EditorFormat.Pitch(edit.Pitch);
        TempoValue.Text = $"{Math.Round(edit.Tempo * 100)}%";
        if (edit == Edit.None) Compare(false);
        if (player != null && !comparing) player.Edit = edit;
        UpdateControls();
    }

    private void StepPitch(int steps) => Pitch.Value += steps * 0.5;

    private void StepTempo(int steps) => Tempo.Value += steps;

    private void OnPitchDown(object? sender, RoutedEventArgs e) => StepPitch(-1);

    private void OnPitchUp(object? sender, RoutedEventArgs e) => StepPitch(1);

    private void OnTempoDown(object? sender, RoutedEventArgs e) => StepTempo(-1);

    private void OnTempoUp(object? sender, RoutedEventArgs e) => StepTempo(1);

    private void OnResetPitch(object? sender, RoutedEventArgs e) => Pitch.Value = 0;

    private void OnResetTempo(object? sender, RoutedEventArgs e) => Tempo.Value = 100;

    private void Apply(Preset preset)
    {
        Pitch.Value = preset.Edit.Pitch;
        Tempo.Value = preset.Edit.Tempo * 100;
    }

    private void BuildPresets()
    {
        foreach (var preset in Preset.All)
        {
            var button = new Button { Content = preset.Name, Tag = preset, Classes = { "soft", "preset" } };
            button.Click += (_, _) => Apply(preset);
            Presets.Children.Add(button);
        }
    }

    // Comparing with the original

    /// <summary>Plays the untouched sound, or goes back to the values and to a pause from before.</summary>
    private void Compare(bool on)
    {
        if (on == comparing || (on && (!IsReady || CurrentEdit == Edit.None))) return;
        comparing = on;
        if (player != null)
        {
            player.Edit = on ? Edit.None : CurrentEdit;
            if (on)
            {
                playedBeforeComparing = player.IsPlaying;
                player.Play();
            }
            else if (!playedBeforeComparing)
            {
                player.Pause();
            }
        }
        CompareButton.Content = on ? "Playing the original" : "Hold to hear the original";
        CompareButton.Classes.Set("on", on);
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
        new MenuFlyout { Items = { video, sound }, Placement = PlacementMode.Top }
            .ShowAt(ExportButton);
    }

    private async Task ChooseTarget(ExportFormat format)
    {
        if (!IsReady || path == null) return;
        LeaveFullScreen(); // the progress is shown beside the video
        Compare(false);
        player!.Pause();
        // A download has no folder of the user's to go back to
        var folder = Links.IsDownload(path) ? null : Path.GetDirectoryName(path);
        var isVideo = format == ExportFormat.Video;
        var extension = isVideo ? "mp4" : "m4a";
        var target = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = isVideo ? "Export video with sound" : "Export sound only",
            SuggestedFileName = SuggestedName(path, CurrentEdit) + "." + extension,
            SuggestedStartLocation = string.IsNullOrEmpty(folder)
                ? await StorageProvider.TryGetWellKnownFolderAsync(
                    isVideo ? WellKnownFolder.Videos : WellKnownFolder.Music)
                : await StorageProvider.TryGetFolderFromPathAsync(folder),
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
        Compare(false);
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
        Title = "TempoTuneStudio";
        Attention.Ask(this);
        Result.Text = problem ?? $"Export complete: {Path.GetFileName(target)}";
        ResultActions.IsVisible = problem == null;
        ResultPanel.IsVisible = true;
        UpdateControls();
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => CancelExport();

    private void CancelExport() => export?.Cancel();

    private void OnDoneClick(object? sender, RoutedEventArgs e) => ResultPanel.IsVisible = false;

    private async void OnOpenResultClick(object? sender, RoutedEventArgs e)
    {
        if (lastExport == null || !await Launcher.LaunchFileInfoAsync(new FileInfo(lastExport)))
        {
            Result.Text = $"No app could open {Path.GetFileName(lastExport)}";
        }
    }

    private async void OnCopyResultClick(object? sender, RoutedEventArgs e)
    {
        if (lastExport == null || Clipboard == null) return;
        if (await StorageProvider.TryGetFileFromPathAsync(lastExport) is not { } file)
        {
            Result.Text = $"{Path.GetFileName(lastExport)} is no longer there";
            return;
        }
        await Clipboard.SetFileAsync(file);
        Result.Text = "Copied. Paste it into a message or an email.";
    }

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
        Home.IsVisible = player == null && (!opening || !Editor.IsVisible);
        Editor.IsVisible = !Home.IsVisible;
        OpenButton.IsEnabled = CanOpen;
        LinkPanel.IsVisible = download == null;
        LinkPanel.IsEnabled = CanOpen;
        DownloadPanel.IsVisible = download != null;

        BackButton.IsEnabled = CanOpen;
        Transport.IsEnabled = IsReady;
        Presets.IsEnabled = Controls.IsEnabled = export == null;
        foreach (var button in Presets.Children) button.Classes.Set("on", ((Preset)button.Tag!).Edit == edit);
        // Keep their place, so that nothing else moves
        ResetPitch.Opacity = edit.Pitch == 0 ? 0 : 1;
        ResetPitch.IsEnabled = edit.Pitch != 0;
        ResetTempo.Opacity = edit.Tempo == 1 ? 0 : 1;
        ResetTempo.IsEnabled = edit.Tempo != 1;
        CompareButton.IsEnabled = IsReady && edit != Edit.None;
        FullScreenButton.IsVisible = HasPicture;
        if (!HasPicture || export != null) LeaveFullScreen();

        ExportButton.IsEnabled = IsReady;
        ExportButton.IsVisible = export == null;
        ExportPanel.IsVisible = export != null;
        if (export != null) ResultPanel.IsVisible = false;
        var keyName = key?.Describe(edit.Pitch) ?? keyMessage;
        var other = key?.DescribeAlternative(edit.Pitch);
        KeyLine.Text = key == null ? keyMessage
            : edit.Pitch == 0 ? $"Key {keyName}" : $"Key {key.Describe(0)} → {keyName}";
        KeyOther.Text = other == null ? "" : $"or {other}";
        KeyOther.IsVisible = other != null;
        StageKey.Text = keyName;
        StageCaption.Text = key == null ? "" : edit.Pitch == 0 ? "Estimated key" : "Estimated key after the change";
        var duration = (player?.Info.DurationUs ?? 0) / 1000;
        Status.Text = player == null ? "" : edit.Tempo == 1
            ? $"Length {EditorFormat.Length(duration)}"
            : $"Length {EditorFormat.Length(duration)} → {EditorFormat.Length((long)(duration / edit.Tempo))}";
        UpdateMenu();
    }
}
