using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace TempoTuneStudio.Desktop;

/// <summary>How loud a file is from beginning to end, measured in even steps.</summary>
public sealed class LoudnessMap(MediaInfo info)
{
    public const int Steps = 600;

    private readonly float[] peaks = new float[Steps];
    private readonly long framesInAll = Math.Max(1, info.DurationUs * info.SoundRate / 1_000_000);
    private long frame;

    public void Listen(ReadOnlySpan<short> samples)
    {
        for (var i = 0; i + info.SoundChannels <= samples.Length; i += info.SoundChannels, frame++)
        {
            var step = (int)Math.Min(Steps - 1, frame * Steps / framesInAll);
            for (var c = 0; c < info.SoundChannels; c++)
            {
                peaks[step] = Math.Max(peaks[step], Math.Abs(samples[i + c] / 32768f));
            }
        }
    }

    /// <summary>From 0 to 1, where 1 is the loudest moment in the file.</summary>
    public IReadOnlyList<float> Result()
    {
        var loudest = peaks.Max();
        return loudest < 0.001f ? peaks : [.. peaks.Select(p => p / loudest)];
    }
}

/// <summary>
/// Draws the loudness of a file as bars, darker up to the position. While nothing is known yet the
/// bars are only dots. Without a file it draws a pattern whose bars move apart, like a slowed song.
/// </summary>
public sealed class Waveform : Control
{
    private const double BarWidth = 3;
    private const double BarStep = 5;

    public static readonly StyledProperty<IReadOnlyList<float>?> LoudnessProperty =
        AvaloniaProperty.Register<Waveform, IReadOnlyList<float>?>(nameof(Loudness));
    public static readonly StyledProperty<double> PlayedProperty =
        AvaloniaProperty.Register<Waveform, double>(nameof(Played));
    public static readonly StyledProperty<bool> IsPatternProperty =
        AvaloniaProperty.Register<Waveform, bool>(nameof(IsPattern));
    public static readonly StyledProperty<IBrush?> PlayedBrushProperty =
        AvaloniaProperty.Register<Waveform, IBrush?>(nameof(PlayedBrush));
    public static readonly StyledProperty<IBrush?> RestBrushProperty =
        AvaloniaProperty.Register<Waveform, IBrush?>(nameof(RestBrush));

    static Waveform() => AffectsRender<Waveform>(
        LoudnessProperty, PlayedProperty, IsPatternProperty, PlayedBrushProperty, RestBrushProperty);

    public IReadOnlyList<float>? Loudness { get => GetValue(LoudnessProperty); set => SetValue(LoudnessProperty, value); }

    /// <summary>The position, from 0 to 1.</summary>
    public double Played { get => GetValue(PlayedProperty); set => SetValue(PlayedProperty, value); }

    public bool IsPattern { get => GetValue(IsPatternProperty); set => SetValue(IsPatternProperty, value); }
    public IBrush? PlayedBrush { get => GetValue(PlayedBrushProperty); set => SetValue(PlayedBrushProperty, value); }
    public IBrush? RestBrush { get => GetValue(RestBrushProperty); set => SetValue(RestBrushProperty, value); }

    public override void Render(DrawingContext context)
    {
        if (IsPattern) RenderPattern(context);
        else RenderLoudness(context);
    }

    private void RenderLoudness(DrawingContext context)
    {
        var bars = Math.Max(1, (int)(Bounds.Width / BarStep));
        for (var bar = 0; bar < bars; bar++)
        {
            var height = 0f;
            if (Loudness is { Count: > 0 } loudness)
            {
                var last = Math.Max(bar * loudness.Count / bars + 1, (bar + 1) * loudness.Count / bars);
                for (var i = bar * loudness.Count / bars; i < last; i++) height = Math.Max(height, loudness[i]);
            }
            var isPlayed = (bar + 0.5) / bars <= Played;
            Bar(context, isPlayed ? PlayedBrush : RestBrush, bar * BarStep, height);
        }
    }

    private void RenderPattern(DrawingContext context)
    {
        var x = 0.0;
        for (var i = 0; x < Bounds.Width; i++)
        {
            var along = x / Bounds.Width;
            var height = 0.16 + 0.84 * Math.Abs(Math.Sin(i * 0.37) * Math.Sin(i * 0.113 + 0.9));
            Bar(context, along < 0.36 ? PlayedBrush : RestBrush, x, height);
            x += BarStep + 1 + 17 * along * along;
        }
    }

    private void Bar(DrawingContext context, IBrush? brush, double x, double height)
    {
        var size = Math.Max(BarWidth, height * Bounds.Height);
        context.DrawRectangle(
            brush, null, new RoundedRect(new Rect(x, (Bounds.Height - size) / 2, BarWidth, size), BarWidth / 2));
    }
}

/// <summary>The line behind a slider, filled between the original value and the chosen one.</summary>
public sealed class FaderLine : Control
{
    // The middle of the slider's handle cannot reach the very ends
    private const double Inset = 9;

    public static readonly StyledProperty<double> FromProperty = AvaloniaProperty.Register<FaderLine, double>(nameof(From));
    public static readonly StyledProperty<double> ToProperty = AvaloniaProperty.Register<FaderLine, double>(nameof(To));
    public static readonly StyledProperty<double> OriginalProperty =
        AvaloniaProperty.Register<FaderLine, double>(nameof(Original));
    public static readonly StyledProperty<double> ValueProperty = AvaloniaProperty.Register<FaderLine, double>(nameof(Value));
    public static readonly StyledProperty<IBrush?> FillProperty =
        AvaloniaProperty.Register<FaderLine, IBrush?>(nameof(Fill));
    public static readonly StyledProperty<IBrush?> LineBrushProperty =
        AvaloniaProperty.Register<FaderLine, IBrush?>(nameof(LineBrush));

    static FaderLine() => AffectsRender<FaderLine>(
        FromProperty, ToProperty, OriginalProperty, ValueProperty, FillProperty, LineBrushProperty);

    public double From { get => GetValue(FromProperty); set => SetValue(FromProperty, value); }
    public double To { get => GetValue(ToProperty); set => SetValue(ToProperty, value); }
    public double Original { get => GetValue(OriginalProperty); set => SetValue(OriginalProperty, value); }
    public double Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public IBrush? Fill { get => GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public IBrush? LineBrush { get => GetValue(LineBrushProperty); set => SetValue(LineBrushProperty, value); }

    public override void Render(DrawingContext context)
    {
        var y = Bounds.Height / 2;
        double X(double value) => Inset + (value - From) / (To - From) * (Bounds.Width - 2 * Inset);
        context.DrawLine(new Pen(LineBrush, 3, lineCap: PenLineCap.Round), new Point(X(From), y), new Point(X(To), y));
        context.DrawLine(new Pen(LineBrush, 2), new Point(X(Original), y - 7), new Point(X(Original), y + 7));
        if (Value != Original)
        {
            context.DrawLine(new Pen(Fill, 4, lineCap: PenLineCap.Round), new Point(X(Original), y), new Point(X(Value), y));
        }
    }
}
