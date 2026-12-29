using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace TempoTuneStudio.Desktop;

/// <summary>Small windows on top of the main one.</summary>
internal static class Dialogs
{
    /// <summary>Asks to go on with something. Closing the window means no.</summary>
    public static Task<bool> Ask(Window owner, string title, string text, string no, string yes)
    {
        var window = Create(title, 440);
        var noButton = new Button { Classes = { "main" }, Content = no, IsCancel = true, IsDefault = true };
        var yesButton = new Button { Classes = { "soft" }, Content = yes };
        noButton.Click += (_, _) => window.Close(false);
        yesButton.Click += (_, _) => window.Close(true);
        window.Content = Column(
            new TextBlock { Text = title, FontWeight = FontWeight.SemiBold },
            new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
            Buttons(yesButton, noButton));
        window.Opened += (_, _) => noButton.Focus();
        return window.ShowDialog<bool>(owner);
    }

    public static Task About(Window owner)
    {
        var window = Create("About TempoTuneStudio", 560);
        var close = new Button { Classes = { "soft" }, Content = "Close", IsCancel = true, IsDefault = true };
        close.Click += (_, _) => window.Close();
        var parts = Path.Combine(AppContext.BaseDirectory, "THIRD_PARTY.md");
        window.Content = Column(
            new TextBlock { Text = "TempoTuneStudio", FontSize = 20, FontWeight = FontWeight.SemiBold },
            new TextBlock { Text = $"Version {typeof(Dialogs).Assembly.GetName().Version?.ToString(3)}" },
            new ScrollViewer
            {
                Height = 260,
                Content = new SelectableTextBlock
                {
                    Text = File.Exists(parts) ? File.ReadAllText(parts) : "",
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 12
                }
            },
            Buttons(close));
        return window.ShowDialog(owner);
    }

    private static Window Create(string title, double width) => new()
    {
        Title = title,
        Width = width,
        SizeToContent = SizeToContent.Height,
        CanResize = false,
        ShowInTaskbar = false,
        WindowStartupLocation = WindowStartupLocation.CenterOwner
    };

    private static StackPanel Column(params Control[] children)
    {
        var panel = new StackPanel { Margin = new Thickness(20), Spacing = 12 };
        panel.Children.AddRange(children);
        return panel;
    }

    private static StackPanel Buttons(params Control[] children)
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 12, HorizontalAlignment = HorizontalAlignment.Right
        };
        panel.Children.AddRange(children);
        return panel;
    }
}
