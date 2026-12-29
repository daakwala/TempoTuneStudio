using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace TempoTuneStudio.Desktop;

/// <summary>
/// Sets pitch and tempo with one movement: up is higher, right is faster. The original is in the
/// middle. The sliders offer the same to the keyboard and to screen readers.
/// </summary>
public sealed class TunePad : Control
{
    private const double HandleRadius = 11;
    private const double Inset = 18;
    private const double SnapDistance = 5;

    public static readonly StyledProperty<double> PitchProperty = AvaloniaProperty.Register<TunePad, double>(nameof(Pitch));
    public static readonly StyledProperty<double> TempoProperty =
        AvaloniaProperty.Register<TunePad, double>(nameof(Tempo), 100);
    public static readonly StyledProperty<IBrush?> PitchBrushProperty =
        AvaloniaProperty.Register<TunePad, IBrush?>(nameof(PitchBrush));
    public static readonly StyledProperty<IBrush?> TempoBrushProperty =
        AvaloniaProperty.Register<TunePad, IBrush?>(nameof(TempoBrush));
    public static readonly StyledProperty<IBrush?> BackgroundProperty =
        AvaloniaProperty.Register<TunePad, IBrush?>(nameof(Background));
    public static readonly StyledProperty<IBrush?> LineBrushProperty =
        AvaloniaProperty.Register<TunePad, IBrush?>(nameof(LineBrush));
    public static readonly StyledProperty<IBrush?> InkBrushProperty =
        AvaloniaProperty.Register<TunePad, IBrush?>(nameof(InkBrush));
    public static readonly StyledProperty<IBrush?> TextBrushProperty =
        AvaloniaProperty.Register<TunePad, IBrush?>(nameof(TextBrush));

    static TunePad() => AffectsRender<TunePad>(
        PitchProperty, TempoProperty, PitchBrushProperty, TempoBrushProperty, BackgroundProperty, LineBrushProperty,
        InkBrushProperty, TextBrushProperty);

    /// <summary>In semitones.</summary>
    public double Pitch { get => GetValue(PitchProperty); set => SetValue(PitchProperty, value); }

    /// <summary>In percent.</summary>
    public double Tempo { get => GetValue(TempoProperty); set => SetValue(TempoProperty, value); }

    public IBrush? PitchBrush { get => GetValue(PitchBrushProperty); set => SetValue(PitchBrushProperty, value); }
    public IBrush? TempoBrush { get => GetValue(TempoBrushProperty); set => SetValue(TempoBrushProperty, value); }
    public IBrush? Background { get => GetValue(BackgroundProperty); set => SetValue(BackgroundProperty, value); }
    public IBrush? LineBrush { get => GetValue(LineBrushProperty); set => SetValue(LineBrushProperty, value); }
    public IBrush? InkBrush { get => GetValue(InkBrushProperty); set => SetValue(InkBrushProperty, value); }
    public IBrush? TextBrush { get => GetValue(TextBrushProperty); set => SetValue(TextBrushProperty, value); }

    /// <summary>The user chose a pitch in semitones and a tempo in percent.</summary>
    public event Action<double, double>? Chosen;

    private Rect Area => new Rect(Bounds.Size).Deflate(Inset);

    // Half and double the tempo are equally far from the original
    private double XOf(double tempo) => Area.X + (Math.Log2(tempo / 100) + 1) / 2 * Area.Width;

    private double YOf(double pitch) => Area.Y + (Edit.MaxPitch - pitch) / (2 * Edit.MaxPitch) * Area.Height;

    /// <summary>Where a pitch and tempo lie on the pad.</summary>
    internal Point PointOf(double pitch, double tempo) => new(XOf(tempo), YOf(pitch));

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        e.Handled = true;
        if (e.ClickCount == 2)
        {
            Chosen?.Invoke(0, 100);
            return;
        }
        e.Pointer.Capture(this);
        Choose(e.GetPosition(this));
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (ReferenceEquals(e.Pointer.Captured, this)) Choose(e.GetPosition(this));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e) => e.Pointer.Capture(null);

    private void Choose(Point point)
    {
        if (Area.Width <= 0 || Area.Height <= 0) return;
        var tempo = 100 * Math.Pow(2, Math.Clamp((point.X - Area.X) / Area.Width, 0, 1) * 2 - 1);
        var pitch = Edit.MaxPitch - Math.Clamp((point.Y - Area.Y) / Area.Height, 0, 1) * 2 * Edit.MaxPitch;
        // Makes it easy to change only one of the two
        if (Math.Abs(point.X - XOf(100)) < SnapDistance) tempo = 100;
        if (Math.Abs(point.Y - YOf(0)) < SnapDistance) pitch = 0;
        var edit = Edit.Nearest(pitch, tempo / 100);
        Chosen?.Invoke(edit.Pitch, Math.Round(edit.Tempo * 100));
    }

    public override void Render(DrawingContext context)
    {
        context.DrawRectangle(Background, null, new RoundedRect(new Rect(Bounds.Size), 10));
        var thin = new Pen(LineBrush);
        var dotted = new Pen(LineBrush, 1, new DashStyle([1, 5], 0));
        foreach (var tempo in new[] { 50, 75, 150, 200 }) Vertical(dotted, tempo);
        foreach (var pitch in new[] { -12, -6, 6, 12 }) Horizontal(dotted, pitch);
        Vertical(thin, 100);
        Horizontal(thin, 0);

        foreach (var preset in Preset.All)
        {
            context.DrawEllipse(TextBrush, null, PointOf(preset.Edit.Pitch, preset.Edit.Tempo * 100), 2, 2);
        }

        Label(context, "higher", new Point(XOf(100) + 6, Area.Y - 13));
        Label(context, "lower", new Point(XOf(100) + 6, Area.Bottom - 1));
        Label(context, "slower", new Point(Area.X, YOf(0) - 16));
        Label(context, "faster", new Point(Area.Right, YOf(0) - 16), alignRight: true);

        // How far it is from the original: along for tempo, then up or down for pitch
        var handle = PointOf(Pitch, Tempo);
        var original = PointOf(0, 100);
        var corner = new Point(handle.X, original.Y);
        context.DrawLine(new Pen(TempoBrush, 3, lineCap: PenLineCap.Round), original, corner);
        context.DrawLine(new Pen(PitchBrush, 3, lineCap: PenLineCap.Round), corner, handle);
        context.DrawEllipse(InkBrush, new Pen(Background, 3), handle, HandleRadius, HandleRadius);

        void Vertical(Pen pen, double tempo) =>
            context.DrawLine(pen, new Point(XOf(tempo), Area.Y), new Point(XOf(tempo), Area.Bottom));
        void Horizontal(Pen pen, double pitch) =>
            context.DrawLine(pen, new Point(Area.X, YOf(pitch)), new Point(Area.Right, YOf(pitch)));
    }

    private void Label(DrawingContext context, string text, Point at, bool alignRight = false)
    {
        var typeface = new Typeface(TextElementFont);
        var label = new FormattedText(
            text, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 11, TextBrush);
        context.DrawText(label, alignRight ? at.WithX(at.X - label.Width) : at);
    }

    private FontFamily TextElementFont => GetValue(Avalonia.Controls.Documents.TextElement.FontFamilyProperty);
}
