using System.Globalization;

namespace TempoTuneStudio.Desktop.Tests;

/// <summary>The same checks as the Android app's PitchCalculationTest and EditorFormatTest.</summary>
public class RulesTests
{
    [Theory]
    [InlineData(0f, 1f)]
    [InlineData(12f, 2f)]
    [InlineData(-12f, 0.5f)]
    [InlineData(7f, 1.4983f)]
    [InlineData(-5f, 0.7491f)]
    public void SemitonesBecomeAFrequencyFactor(float semitones, float factor) =>
        Assert.Equal(factor, new Edit(semitones).PitchFactor, 0.0001f);

    [Theory]
    [InlineData(0f, "0")]
    [InlineData(3f, "+3")]
    [InlineData(-1.5f, "−1.5")]
    public void PitchShowsASignAndOnlyNeededDecimals(float semitones, string shown) =>
        Assert.Equal(shown, EditorFormat.Pitch(semitones, CultureInfo.InvariantCulture));

    [Theory]
    [InlineData(9_400, "0:09")]
    [InlineData(222_000, "3:42")]
    [InlineData(3_605_000, "1:00:05")]
    public void LengthUsesMinutesAndHoursWhenNeeded(long milliseconds, string shown) =>
        Assert.Equal(shown, EditorFormat.Length(milliseconds));

    [Fact]
    public void ControlsGiveHalfSemitonesAndWholePercents() =>
        Assert.Equal(new Edit(-1.5f, 0.85f), Edit.Nearest(-1.49, 0.8512));
}
