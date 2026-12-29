using Xunit.Abstractions;

namespace TempoTuneStudio.Desktop.Tests;

public class ExporterTests(TestMedia media, ITestOutputHelper log) : IClassFixture<TestMedia>
{
    private static readonly Edit Slowed = new(-2f, 0.85f);

    private (string Path, ExportResult Result) Export(
        string source, Edit edit, ExportFormat format = ExportFormat.Video, Action<double>? progress = null)
    {
        var target = media.PathOf($"{Guid.NewGuid():N}{(format == ExportFormat.Video ? ".mp4" : ".m4a")}");
        var result = Exporter.Run(source, MediaInfo.Read(source), edit, format, target, progress);
        return (target, result);
    }

    /// <summary>An H.264 file as phones make them, with pictures that depend on later ones.</summary>
    private string Phone(string name, int rate = 30, params string[] extra) => media.Make(name,
    [
        "-f", "lavfi", "-i", $"color=black:s=320x180:r={rate}:d=6,drawbox=c=white:t=fill:enable='lt(mod(t,1),0.2)'",
        "-f", "lavfi", "-i", "aevalsrc='0.8*sin(2*PI*1000*t)*lt(mod(t,1),0.2)':s=44100:d=6",
        "-c:v", "libopenh264", "-b:v", "500k", "-g", "45", "-c:a", "aac", "-pix_fmt", "yuv420p", .. extra
    ]);

    /// <summary>The first channel of all the sound in a file, starting at time 0.</summary>
    private static short[] Sound(string path)
    {
        var info = MediaInfo.Read(path);
        using var reader = new SoundReader(path, info);
        reader.Seek(0);
        List<short> all = [];
        while (reader.Read() is { } samples) all.AddRange(samples.Where((_, i) => i % info.SoundChannels == 0));
        return [.. all];
    }

    private static List<double> Beeps(string path)
    {
        var rate = MediaInfo.Read(path).SoundRate;
        var sound = Sound(path);
        List<double> starts = [];
        var loudAt = -rate;
        for (var i = 0; i < sound.Length; i++)
        {
            if (Math.Abs((int)sound[i]) < 8_000) continue;
            if (i - loudAt > rate / 20) starts.Add(i * 1000.0 / rate);
            loudAt = i;
        }
        return starts;
    }

    private static List<double> Flashes(string path)
    {
        using var reader = new PictureReader(path, MediaInfo.Read(path).Picture!);
        reader.Seek(0);
        List<double> starts = [];
        var white = false;
        while (reader.Read(0) is { } frame)
        {
            var now = frame.Pixels[frame.Pixels.Length / 2 + frame.Width * 2] > 128;
            if (now && !white) starts.Add(frame.TimeUs / 1000.0);
            white = now;
            reader.Recycle(frame);
        }
        return starts;
    }

    private static List<long> PictureTimes(string path)
    {
        using var reader = new PictureReader(path, MediaInfo.Read(path).Picture!);
        reader.Seek(0);
        List<long> times = [];
        while (reader.Read(0) is { } frame)
        {
            times.Add(frame.TimeUs);
            reader.Recycle(frame);
        }
        return times;
    }

    [Theory]
    [InlineData(-2f, 0.85f)]
    [InlineData(3f, 1.25f)]
    [InlineData(0f, 0.5f)]
    [InlineData(0f, 2f)]
    [InlineData(5f, 1f)]
    [InlineData(0f, 1f)]
    public void FlashesAndBeepsStayTogetherAndTheLengthFollowsTheTempo(float pitch, float tempo)
    {
        var (path, result) = Export(Phone($"phone{pitch}{tempo}.mp4"), new Edit(pitch, tempo));
        Assert.Null(result.PictureEncoder);
        Assert.InRange(MediaInfo.Read(path).DurationUs, 6_000_000 / tempo - 60_000, 6_000_000 / tempo + 100_000);
        CheckTogether(path, tempo);
    }

    private void CheckTogether(string path, float tempo)
    {
        var (flashes, beeps) = (Flashes(path), Beeps(path));
        log.WriteLine($"Flashes {string.Join(", ", flashes.Select(f => f.ToString("0")))}");
        log.WriteLine($"Beeps   {string.Join(", ", beeps.Select(b => b.ToString("0")))}");
        Assert.Equal(6, flashes.Count);
        Assert.Equal(6, beeps.Count);
        for (var i = 0; i < 6; i++)
        {
            Assert.InRange(flashes[i], i * 1000 / tempo - 40, i * 1000 / tempo + 40);
            Assert.InRange(beeps[i] - flashes[i], -45, 45);
        }
    }

    [Fact]
    public void PicturesKeepTheirQualityWhenOnlyTheirTimingChanges()
    {
        var source = Phone("quality.mp4");
        string Hashes(string path) => media.Describe("-i", path, "-map", "0:v", "-f", "framehash", "-hash", "md5", "-");
        List<string> Pictures(string path) =>
            [.. Hashes(path).Split('\n').Where(l => l.Length > 0 && l[0] != '#').Select(l => l.Split(',')[^1].Trim())];
        var (path, result) = Export(source, Slowed);
        Assert.Null(result.PictureEncoder);
        Assert.Equal(180, Pictures(source).Count);
        Assert.Equal(Pictures(source), Pictures(path));
    }

    [Theory]
    [InlineData(ExportFormat.Video)]
    [InlineData(ExportFormat.Sound)]
    public void TheExportSoundsLikeThePreview(ExportFormat format)
    {
        var source = media.Make($"music{format}.mp4",
            "-f", "lavfi", "-i", "testsrc=s=320x180:d=4",
            "-f", "lavfi", "-i", "aevalsrc='0.3*sin(2*PI*220*t)+0.2*sin(2*PI*(500+200*t)*t)|0.3*sin(2*PI*330*t)':d=4",
            "-c:v", "libopenh264", "-c:a", "aac");
        var info = MediaInfo.Read(source);
        using var reader = new SoundReader(source, info);
        reader.Seek(0);
        var processor = new SoundProcessor(info.SoundRate, info.SoundChannels, Slowed);
        List<short> all = [];
        while (reader.Read() is { } samples) all.AddRange(processor.Process(samples));
        all.AddRange(processor.Finish());
        var preview = all.Where((_, i) => i % info.SoundChannels == 0).ToArray();

        var export = Sound(Export(source, Slowed, format).Path);
        var length = Math.Min(preview.Length, export.Length);
        Assert.InRange(export.Length - preview.Length, -10, 2048);
        double difference = 0, total = 0;
        for (var i = 0; i < length; i++)
        {
            difference += Math.Pow(preview[i] - export[i], 2);
            total += Math.Pow(preview[i], 2);
        }
        log.WriteLine($"Difference from the preview {Math.Sqrt(difference / total):0.0%}");
        // AAC leaves out what cannot be heard. A shift of even one sample would be far above this.
        Assert.InRange(Math.Sqrt(difference / total), 0, 0.03);
    }

    [Fact]
    public void DrumBeatsStayClean()
    {
        var source = media.Make("drums.wav", "-f", "lavfi", "-i",
            "aevalsrc='0.15*(sin(2*PI*220*t)+sin(2*PI*277*t)+sin(2*PI*330*t))" +
            "+0.5*exp(-18*mod(t\\,0.5))*sin(2*PI*60*t)+0.25*exp(-40*mod(t+0.25\\,0.5))*(2*random(0)-1)':d=20:s=44100");
        var info = MediaInfo.Read(source);
        List<short> Sound(string path)
        {
            using var reader = new SoundReader(path, MediaInfo.Read(path));
            var all = new List<short>();
            while (reader.Read() is { } samples) all.AddRange(samples);
            return all;
        }
        var (before, after) = (Sound(source), Sound(Export(source, Edit.None, ExportFormat.Sound).Path));
        const int block = 512;
        var worst = double.MinValue;
        for (var start = 0; start + block <= Math.Min(before.Count, after.Count); start += block)
        {
            double wanted = 1, wrong = 1;
            for (var i = start; i < start + block; i++)
            {
                wanted += Math.Pow(before[i], 2);
                wrong += Math.Pow(before[i] - after[i], 2);
            }
            worst = Math.Max(worst, 10 * Math.Log10(wrong / wanted));
        }
        log.WriteLine($"Distortion at most {worst:0} dB");
        Assert.InRange(worst, -100, -10);
    }

    [Fact]
    public void FastVideoIsLimitedToSixtyPicturesASecond()
    {
        var progress = new List<double>();
        var (path, result) = Export(Phone("fast.mp4", rate: 60), new Edit(0f, 1.5f), progress: progress.Add);
        log.WriteLine($"Compressed with {result.PictureEncoder}");
        Assert.NotNull(result.PictureEncoder);
        CheckTogether(path, 1.5f);
        Assert.InRange(PictureTimes(path).Count, 200, 242);
        Assert.All(progress, p => Assert.InRange(p, 0, 1));
        Assert.InRange(progress[^1], 0.95, 1);
    }

    [Fact]
    public void OtherKindsOfVideoAreCompressedAgain()
    {
        var (path, result) = Export(media.FlashAndBeep, Slowed);
        Assert.NotNull(result.PictureEncoder);
        Assert.Equal(9, Flashes(path).Count);
        Assert.Equal(270, PictureTimes(path).Count);
        // Odd sizes cannot be stored as they are
        var odd = media.Make("odd.mkv", "-f", "lavfi", "-i", "testsrc=s=321x181:d=1", "-f", "lavfi", "-i", "sine=d=1",
            "-c:v", "ffv1", "-c:a", "pcm_s16le");
        var picture = MediaInfo.Read(Export(odd, Slowed).Path).Picture;
        Assert.Equal((320, 180), (picture?.Width, picture?.Height));
    }

    [Theory]
    [InlineData("libopenh264", false)]
    [InlineData("mpeg4", true)]
    public void PortraitVideoStaysUpright(string codec, bool compressedAgain)
    {
        var sideways = media.Make($"sideways-{codec}.mp4", "-f", "lavfi", "-i", "testsrc=s=320x180:d=1",
            "-f", "lavfi", "-i", "sine=d=1", "-c:v", codec, "-c:a", "aac");
        var phone = media.Make($"phone-{codec}.mp4", "-display_rotation", "-90", "-i", sideways, "-c", "copy");
        var (path, result) = Export(phone, Slowed);
        Assert.Equal(compressedAgain, result.PictureEncoder != null);
        Assert.Equal(90, MediaInfo.Read(path).Picture?.Rotation);
    }

    [Fact]
    public void SoundOnlyExportsHaveNoPictures()
    {
        Assert.Null(MediaInfo.Read(Export(media.FlashAndBeep, Slowed, ExportFormat.Sound).Path).Picture);
        var tone = media.Make("tone.mp3", "-f", "lavfi", "-i", "sine=d=2", "-c:a", "libmp3lame");
        var info = MediaInfo.Read(Export(tone, new Edit(0f, 0.5f), ExportFormat.Sound).Path);
        Assert.InRange(info.DurationUs, 3_950_000, 4_150_000);
    }

    [Fact]
    public void SoundThatStartsLateStaysInPlace()
    {
        var late = media.Make("late.mp4", "-f", "lavfi", "-i", "testsrc=s=320x180:d=3",
            "-itsoffset", "1", "-f", "lavfi", "-i", "aevalsrc='0.8*sin(2*PI*1000*t)':d=1",
            "-c:v", "libopenh264", "-c:a", "aac");
        var start = Assert.Single(Beeps(Export(late, new Edit(0f, 0.5f)).Path));
        Assert.InRange(start, 1_940, 2_060);
    }

    [Fact]
    public void CancellingLeavesNothingBehind()
    {
        var folder = Directory.CreateDirectory(media.PathOf("cancel")).FullName;
        var target = Path.Combine(folder, "song.mp4");
        File.WriteAllText(target, "older export");
        using var cancel = new CancellationTokenSource();
        Assert.ThrowsAny<OperationCanceledException>(() => Exporter.Run(
            media.FlashAndBeep, MediaInfo.Read(media.FlashAndBeep), Slowed, ExportFormat.Video, target,
            p => { if (p > 0.3) cancel.Cancel(); }, cancel.Token));
        Assert.Equal([target], Directory.GetFiles(folder));
        Assert.Equal("older export", File.ReadAllText(target));
    }

    [Fact]
    public void TheOriginalIsNeverOverwritten()
    {
        var info = MediaInfo.Read(media.FlashAndBeep);
        var length = new FileInfo(media.FlashAndBeep).Length;
        Assert.Throws<MediaException>(
            () => Exporter.Run(media.FlashAndBeep, info, Slowed, ExportFormat.Video, media.FlashAndBeep));
        Assert.Equal(length, new FileInfo(media.FlashAndBeep).Length);
    }

    [Fact]
    public void AFolderThatCannotBeUsedIsExplained()
    {
        var e = Assert.Throws<MediaException>(() => Exporter.Run(
            media.FlashAndBeep, MediaInfo.Read(media.FlashAndBeep), Slowed, ExportFormat.Video,
            Path.Combine(media.PathOf("missing"), "a.mp4")));
        Assert.Equal("The export could not be saved there. Try another folder.", e.Message);
    }
}
