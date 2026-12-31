using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace TempoTuneStudio.Desktop;

/// <summary>Lets the video fill the screen, with the timeline and buttons over it when needed.</summary>
public sealed partial class MainWindow
{
    private static readonly TimeSpan BarTime = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan SwitchTime = TimeSpan.FromSeconds(2);

    /// <summary>The usual keys of each system.</summary>
    private static readonly KeyGesture FullScreenKey = OperatingSystem.IsMacOS()
        ? new KeyGesture(Key.F, KeyModifiers.Meta | KeyModifiers.Control)
        : new KeyGesture(Key.F11);

    private WindowState stateBefore;
    private long switchedAt;
    private long usedAt; // when the mouse or the keyboard was last used
    private Point mouse;

    internal bool IsFullScreen { get; private set; }
    private bool CanFillScreen => IsReady && HasPicture;

    private void WatchFullScreen()
    {
        ShowFullScreen();
        AddHandler(PointerMovedEvent, (_, e) =>
        {
            // Also reported when something appears or goes under a mouse that rests
            var position = e.GetPosition(this);
            if (position == mouse) return;
            mouse = position;
            ShowBar();
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerPressedEvent, (_, _) => ShowBar(), RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyDownEvent, (_, _) => ShowBar(), RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    private void OnFullScreenClick(object? sender, RoutedEventArgs e) => ToggleFullScreen();

    private void OnStageDoubleTapped(object? sender, TappedEventArgs e) => ToggleFullScreen();

    private void ToggleFullScreen()
    {
        if (IsFullScreen) LeaveFullScreen();
        else if (CanFillScreen) EnterFullScreen();
    }

    private void EnterFullScreen()
    {
        IsFullScreen = true;
        stateBefore = WindowState;
        switchedAt = Stopwatch.GetTimestamp();
        ResultPanel.IsVisible = false;
        ShowFullScreen();
        WindowState = WindowState.FullScreen;
    }

    private void LeaveFullScreen()
    {
        if (!IsFullScreen) return;
        IsFullScreen = false;
        ShowFullScreen();
        // The system may have ended it already, for example with the green button on a Mac
        if (WindowState == WindowState.FullScreen) WindowState = stateBefore;
    }

    private void ShowFullScreen()
    {
        Editor.Classes.Set("full", IsFullScreen);
        MenuBar.IsVisible = !IsFullScreen;
        var name = IsFullScreen ? "Leave full screen" : "Full screen";
        AutomationProperties.SetName(FullScreenButton, name);
        ToolTip.SetTip(FullScreenButton, IsFullScreen ? $"{name} (Esc)" : name);
        FullScreenIcon.Data = (Geometry)this.FindResource(IsFullScreen ? "LeaveFullScreenIcon" : "FullScreenIcon")!;
        // Otherwise the space bar would press the full screen button again
        if (FullScreenButton.IsFocused) PlayButton.Focus();
        ShowBar();
    }

    private void ShowBar()
    {
        usedAt = Stopwatch.GetTimestamp();
        SetIdle(false);
    }

    private void SetIdle(bool idle)
    {
        if (Editor.Classes.Contains("idle") == idle) return;
        Editor.Classes.Set("idle", idle);
        Cursor = idle ? new Cursor(StandardCursorType.None) : Cursor.Default;
    }

    /// <summary>Runs once for each picture the screen shows.</summary>
    private void UpdateFullScreen()
    {
        if (!IsFullScreen) return;
        // Systems report other states while they are still switching
        if (WindowState != WindowState.FullScreen && Stopwatch.GetElapsedTime(switchedAt) > SwitchTime ||
            player?.Error != null) // which is shown above the video
        {
            LeaveFullScreen();
        }
        else if (IsPlaying && !Bar.IsPointerOver && Stopwatch.GetElapsedTime(usedAt) > BarTime)
        {
            SetIdle(true);
        }
        else if (!IsPlaying)
        {
            SetIdle(false);
        }
    }
}
