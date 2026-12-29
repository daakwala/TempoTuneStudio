namespace TempoTuneStudio.Desktop.Tests;

public sealed class LoudnessMapTests(TestMedia media) : IClassFixture<TestMedia>
{
    [Fact]
    public void LoudAndQuietPartsAreWhereTheyAreHeard()
    {
        // Quiet for two seconds, then loud for two
        var file = media.Make("steps.wav", "-f", "lavfi", "-i", "aevalsrc='(0.1+0.4*gte(t,2))*sin(2*PI*440*t)':d=4");
        var info = MediaInfo.Read(file);
        var map = new LoudnessMap(info);
        using var reader = new SoundReader(file, info);
        while (reader.Read() is { } samples) map.Listen(samples);
        var result = map.Result();
        Assert.All(result.Take(LoudnessMap.Steps / 2 - 2), p => Assert.InRange(p, 0.15f, 0.25f));
        Assert.All(result.Skip(LoudnessMap.Steps / 2 + 2).SkipLast(2), p => Assert.InRange(p, 0.95f, 1f));
    }

    [Fact]
    public void SilenceStaysFlat()
    {
        var info = MediaInfo.Read(media.Make("silence.wav", "-f", "lavfi", "-i", "anullsrc=d=1"));
        var map = new LoudnessMap(info);
        map.Listen(new short[info.SoundRate]);
        Assert.All(map.Result(), p => Assert.Equal(0, p));
    }
}
