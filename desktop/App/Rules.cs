using System.Globalization;

namespace TempoTuneStudio.Desktop;

/// <summary>Pitch in semitones and tempo as a multiplier, as in the Android editor.</summary>
public sealed record Edit(float Pitch = 0f, float Tempo = 1f)
{
    public static readonly Edit None = new();

    public const float MaxPitch = 12f;
    public const float MinTempo = 0.5f;
    public const float MaxTempo = 2f;

    /// <summary>The nearest values the controls offer: half semitones and whole percents.</summary>
    public static Edit Nearest(double pitch, double tempo) => new(
        (float)Math.Round(pitch * 2, MidpointRounding.AwayFromZero) / 2f,
        (float)Math.Round(tempo * 100, MidpointRounding.AwayFromZero) / 100f);

    /// <summary>The pitch as the frequency factor used by preview and export.</summary>
    public float PitchFactor => (float)Math.Pow(2.0, Pitch / 12.0);
}

/// <summary>A combination that is offered by name. The same ones as on Android.</summary>
public sealed record Preset(string Name, Edit Edit)
{
    public static readonly IReadOnlyList<Preset> All =
    [
        new("Original", Edit.None),
        new("Practice", new Edit(0f, 0.75f)),
        new("Half step down", new Edit(-1f)),
        new("Half step up", new Edit(1f)),
        new("Slowed", new Edit(-2f, 0.85f)),
        new("Sped up", new Edit(3f, 1.25f)),
        new("Deep voice", new Edit(-5f)),
        new("High voice", new Edit(5f))
    ];
}

/// <summary>How numbers are shown. Matches EditorFormat.kt in the Android app.</summary>
public static class EditorFormat
{
    /// <summary>Formats semitones with a sign, dropping ".0": 0, +3, −1.5.</summary>
    public static string Pitch(float semitones, CultureInfo? culture = null)
    {
        var sign = semitones > 0 ? "+" : semitones < 0 ? "−" : "";
        var size = Math.Abs(semitones);
        return sign + size.ToString(size % 1f == 0f ? "0" : "0.0", culture ?? CultureInfo.CurrentCulture);
    }

    /// <summary>Formats a length as m:ss, or h:mm:ss from one hour.</summary>
    public static string Length(long milliseconds)
    {
        var seconds = (milliseconds + 500) / 1000;
        var (h, m, s) = (seconds / 3600, seconds / 60 % 60, seconds % 60);
        return h > 0 ? $"{h}:{m:00}:{s:00}" : $"{m}:{s:00}";
    }
}
