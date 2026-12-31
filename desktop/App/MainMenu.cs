using Avalonia.Controls;
using Avalonia.Input;

namespace TempoTuneStudio.Desktop;

/// <summary>The menus: at the top of the screen on a Mac, and of the window elsewhere.</summary>
public sealed partial class MainWindow
{
    private readonly List<(NativeMenuItem Item, Func<bool> IsUsable)> menuItems = [];

    private void BuildMenu()
    {
        const KeyModifiers shift = KeyModifiers.Shift;
        var file = new NativeMenu
        {
            Item("Open…", () => ChooseFile(), () => CanOpen, Key.O),
            Item("Open link…", FocusLink, () => CanOpen, Key.L),
            Item("Close file", GoHome, () => CanOpen && player != null, Key.W),
            new NativeMenuItemSeparator(),
            Item("Export video with sound…", () => ChooseTarget(ExportFormat.Video), () => IsReady && HasPicture, Key.E),
            Item("Export sound only…", () => ChooseTarget(ExportFormat.Sound), () => IsReady, Key.E, shift),
            Item("Cancel export", CancelExport, () => export != null),
            new NativeMenuItemSeparator(),
            Item("Show last export in folder", ShowLastExport, () => lastExport != null)
        };
        var playback = new NativeMenu
        {
            Item("Play or pause", TogglePlaying, () => IsReady, Key.P),
            Item("Back 5 seconds", () => Skip(-SkipUs), () => IsReady, Key.Left),
            Item("Forward 5 seconds", () => Skip(SkipUs), () => IsReady, Key.Right),
            Item("Back to the start", () => player?.SeekTo(0), () => IsReady, Key.Left, shift),
            new NativeMenuItemSeparator(),
            Item("Full screen", ToggleFullScreen, () => IsFullScreen || CanFillScreen, FullScreenKey)
        };
        bool CanEdit() => export == null;
        var presets = new NativeMenu();
        foreach (var preset in Preset.All) presets.Add(Item(preset.Name, () => Apply(preset), CanEdit));
        var adjust = new NativeMenu
        {
            new NativeMenuItem("Presets") { Menu = presets },
            new NativeMenuItemSeparator(),
            Item("Compare with the original", () => Compare(!comparing), () => IsReady && CurrentEdit != Edit.None, Key.B),
            new NativeMenuItemSeparator(),
            Item("Raise pitch", () => StepPitch(1), CanEdit, Key.Up),
            Item("Lower pitch", () => StepPitch(-1), CanEdit, Key.Down),
            Item("Reset pitch", () => Pitch.Value = 0, CanEdit),
            new NativeMenuItemSeparator(),
            Item("Faster", () => StepTempo(1), CanEdit, Key.Up, shift),
            Item("Slower", () => StepTempo(-1), CanEdit, Key.Down, shift),
            Item("Reset tempo", () => Tempo.Value = 100, CanEdit)
        };
        var menu = new NativeMenu
        {
            new NativeMenuItem("File") { Menu = file },
            new NativeMenuItem("Playback") { Menu = playback },
            new NativeMenuItem("Adjust") { Menu = adjust }
        };
        if (!OperatingSystem.IsMacOS())
        {
            // A Mac has these in the menu with the app's name
            file.Add(new NativeMenuItemSeparator());
            file.Add(Item("Exit", Close, () => true));
            menu.Add(new NativeMenuItem("Help")
            {
                Menu = new NativeMenu { Item("About TempoTuneStudio", () => Dialogs.About(this), () => true) }
            });
        }
        NativeMenu.SetMenu(this, menu);
        UpdateMenu();
    }

    private NativeMenuItem Item(string name, Func<Task> run, Func<bool> isUsable, Key key, KeyModifiers extra = 0) =>
        Item(name, () => { _ = run(); }, isUsable, key, extra);

    private NativeMenuItem Item(string name, Action run, Func<bool> isUsable, Key key, KeyModifiers extra = 0)
    {
        var main = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
        return Item(name, run, isUsable, new KeyGesture(key, main | extra));
    }

    private NativeMenuItem Item(
        string name, Action run, Func<bool> isUsable, KeyGesture? gesture = null)
    {
        var item = new NativeMenuItem(name);
        void RunIfUsable()
        {
            if (isUsable()) run();
        }
        item.Click += (_, _) => RunIfUsable();
        if (gesture != null)
        {
            item.Gesture = gesture;
            // A Mac's own menu bar listens for the keys. Elsewhere the menu only shows them.
            if (!OperatingSystem.IsMacOS())
            {
                KeyBindings.Add(new KeyBinding { Gesture = item.Gesture, Command = new Shortcut(RunIfUsable) });
            }
        }
        menuItems.Add((item, isUsable));
        return item;
    }

    private void UpdateMenu() => menuItems.ForEach(m => m.Item.IsEnabled = m.IsUsable());

    private sealed class Shortcut(Action run) : System.Windows.Input.ICommand
    {
        public event EventHandler? CanExecuteChanged
        {
            add { }
            remove { }
        }

        public bool CanExecute(object? parameter) => true;

        public void Execute(object? parameter) => run();
    }
}
