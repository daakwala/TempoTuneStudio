using Avalonia.Controls;
using Avalonia.Input;

namespace TempoTuneStudio.Desktop;

/// <summary>
/// A button that is on while the mouse holds it down. With the keyboard or a screen reader, where
/// holding is impractical, each press switches it instead.
/// </summary>
public sealed class HoldButton : Button
{
    private bool held;

    protected override Type StyleKeyOverride => typeof(Button);

    /// <summary>True when switched on, false when off, and null to change to the other.</summary>
    public event Action<bool?>? Switched;

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        e.Handled = true;
        e.Pointer.Capture(this);
        held = true;
        Switched?.Invoke(true);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        e.Handled = true;
        e.Pointer.Capture(null);
        Release();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        Release();
    }

    protected override void OnClick() => Switched?.Invoke(null);

    private void Release()
    {
        if (!held) return;
        held = false;
        Switched?.Invoke(false);
    }
}
