using System.Diagnostics;
using Xunit.Abstractions;

namespace TempoTuneStudio.Desktop.Tests;

/// <summary>
/// These tests measure time, so nothing else may keep the computer busy meanwhile. Otherwise a pause
/// in the test itself looks like a pause in the sound.
/// </summary>
[CollectionDefinition(nameof(Alone), DisableParallelization = true)]
public sealed class Alone;

[Collection(nameof(Alone))]
public class PreviewPlayerTests(TestMedia media, ITestOutputHelper log) : IClassFixture<TestMedia>
{
    private SilentOutput output = null!;

    private PreviewPlayer Open(string path) =>
        new(path, MediaInfo.Read(path), (rate, channels) => output = new SilentOutput(rate, channels));

    private static void WaitUntil(string what, Func<bool> condition, double seconds = 5)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(watch.Elapsed.TotalSeconds < seconds, $"Timed out waiting for {what}");
            Thread.Sleep(1);
        }
    }

    private static bool IsWhite(VideoFrame frame) => frame.Pixels[frame.Pixels.Length / 2 + frame.Width * 2] > 128;

    [Fact]
    public void FlashesAndBeepsStayTogetherWhilePitchAndTempoChange()
    {
        using var player = Open(media.FlashAndBeep);
        (long AtUs, Edit Edit)[] changes =
        [
            (1_300_000, new Edit(4f, 1.5f)), (3_100_000, new Edit(-3f, 0.7f)),
            (4_500_000, Edit.None), (5_050_000, new Edit(0f, 2f))
        ];
        var flashes = new List<double>();
        var beeps = new List<double>();
        var white = false;
        var loudAt = -1000.0;
        var watch = Stopwatch.StartNew();
        player.Play();
        while (player.IsPlaying)
        {
            var now = watch.Elapsed.TotalMilliseconds;
            Assert.True(now < 20_000, "Playing did not end");
            var due = changes.LastOrDefault(c => c.AtUs <= player.PositionUs);
            if (due.Edit != null) player.Edit = due.Edit;
            if (player.TakeFrame() is { } frame)
            {
                if (IsWhite(frame) && !white) flashes.Add(now);
                white = IsWhite(frame);
            }
            if (output.Loudness > 8_000)
            {
                if (now - loudAt > 60) beeps.Add(now);
                loudAt = now;
            }
            Thread.Sleep(1);
        }
        Assert.Equal(9, flashes.Count);
        Assert.Equal(9, beeps.Count);
        var apart = flashes.Zip(beeps, (flash, beep) => flash - beep).ToList();
        log.WriteLine($"Flash after beep, in ms: {string.Join(", ", apart.Select(a => a.ToString("0")))}");
        log.WriteLine($"Skipped frames: {player.SkippedFrames}");
        Assert.All(apart, ms => Assert.InRange(ms, -60, 60));
    }

    [Fact]
    public void ANewTempoIsHeardSoon()
    {
        using var player = Open(media.FlashAndBeep);
        player.Play();
        WaitUntil("playing", () => player.PositionUs > 500_000);
        player.Edit = new Edit(0f, 2f);
        var watch = Stopwatch.StartNew();
        var from = player.PositionUs;
        // Twice the speed shows as the position pulling ahead of the clock on the wall
        WaitUntil("the new tempo", () => player.PositionUs - from > watch.Elapsed.TotalMicroseconds + 20_000);
        var delay = watch.Elapsed.TotalMilliseconds - 20;
        log.WriteLine($"New tempo heard after {delay:0} ms");
        Assert.InRange(delay, 0, 250);
    }

    [Fact]
    public void SeekingLandsOnTheRightPictureAndPosition()
    {
        using var player = Open(media.FlashAndBeep);
        foreach (var (time, white) in new[] { (5_100_000L, true), (2_500_000L, false), (7_000_000L, true), (0L, true) })
        {
            player.SeekTo(time);
            Assert.Equal(time, player.PositionUs);
            var found = false;
            WaitUntil($"a picture at {time}", () =>
            {
                if (player.TakeFrame() is not { } frame) return false;
                found = IsWhite(frame) == white;
                return frame.TimeUs >= time - 1_000 && frame.TimeUs <= time + 34_000;
            });
            Assert.True(found, $"wrong picture at {time}");
        }
        Assert.False(player.IsPlaying);
    }

    [Fact]
    public void PausingHoldsThePositionAndPlayingContinuesFromIt()
    {
        using var player = Open(media.FlashAndBeep);
        player.Play();
        WaitUntil("playing", () => player.PositionUs > 400_000);
        player.Pause();
        Thread.Sleep(60);
        var held = player.PositionUs;
        Thread.Sleep(200);
        Assert.Equal(held, player.PositionUs);
        player.Play();
        WaitUntil("playing again", () => player.PositionUs > held + 100_000);
    }

    [Fact]
    public void PlayingAgainAtTheEndStartsOver()
    {
        using var player = Open(media.FlashAndBeep);
        player.SeekTo(8_700_000);
        player.Play();
        WaitUntil("the end", () => !player.IsPlaying);
        player.Play();
        WaitUntil("the start", () => player.PositionUs is > 0 and < 1_000_000);
    }

    [Fact]
    public void PortraitPhoneVideoIsTurnedUpright()
    {
        var sideways = media.Make(
            "sideways.mp4", "-f", "lavfi", "-i", "testsrc=s=320x180:d=1", "-f", "lavfi", "-i", "sine=d=1",
            "-c:v", "mpeg4", "-c:a", "aac");
        Assert.Equal(0, MediaInfo.Read(sideways).Picture?.Rotation);
        foreach (var (note, clockwise) in new[] { ("-90", 90), ("180", 180), ("90", 270) })
        {
            var phone = media.Make($"phone{note}.mp4", "-display_rotation", note, "-i", sideways, "-c", "copy");
            Assert.Equal(clockwise, MediaInfo.Read(phone).Picture?.Rotation);
        }
    }

    [Fact]
    public void SoundThatStartsLateStaysInStep()
    {
        using var player = Open(media.Make(
            "late.mp4", "-f", "lavfi", "-i", "testsrc=s=320x180:d=3",
            "-itsoffset", "1", "-f", "lavfi", "-i", "sine=d=1", "-c:v", "mpeg4", "-c:a", "aac"));
        player.Play();
        WaitUntil("sound", () => output.Loudness > 1_000);
        Assert.InRange(player.PositionUs, 940_000, 1_060_000);
        WaitUntil("the end, after the sound has finished", () => !player.IsPlaying);
        Assert.InRange(player.PositionUs, 2_940_000, 3_060_000);
    }

    [Fact]
    public void LargeVideoIsShownSmallerAndUnusualSoundIsConverted()
    {
        var info = MediaInfo.Read(media.Make(
            "large.mkv", "-f", "lavfi", "-i", "testsrc=s=3840x2160:d=0.2", "-f", "lavfi", "-i", "sine=r=22050:d=0.2",
            "-c:v", "mpeg4", "-c:a", "pcm_s16le"));
        Assert.Equal((1280, 720), (info.Picture?.Width, info.Picture?.Height));
        Assert.Equal(48_000, info.SoundRate);
    }

    [Fact]
    public void AudioFilePlaysWithoutAPicture()
    {
        using var player = Open(media.Make("tone.m4a", "-f", "lavfi", "-i", "sine=d=1", "-c:a", "aac"));
        Assert.Null(player.Info.Picture);
        player.Play();
        WaitUntil("the end", () => !player.IsPlaying);
        Assert.Null(player.Error);
    }

    [Fact]
    public void FilesThatCannotBeEditedAreRefusedWithAReason()
    {
        var silent = media.Make("silent.mp4", "-f", "lavfi", "-i", "testsrc=d=1", "-c:v", "mpeg4");
        Assert.Equal("File contains no audio track", Assert.Throws<MediaException>(() => MediaInfo.Read(silent)).Message);
        var text = media.PathOf("text.mp4");
        File.WriteAllText(text, "not a video");
        Assert.Equal("Could not read file", Assert.Throws<MediaException>(() => MediaInfo.Read(text)).Message);
    }

    [Fact]
    public void FileNamesInAnyLanguageCanBeOpened()
    {
        var copy = media.PathOf("chanson é 歌.mp4");
        File.Copy(media.FlashAndBeep, copy);
        Assert.NotNull(MediaInfo.Read(copy).Picture);
    }

    /// <summary>
    /// Uses SDL's stand-in for speakers, so this covers all of the real output except the speakers
    /// themselves. The stand-in waits between blocks of sound, which makes it slow, and more so on a
    /// busy computer. So the test looks for a steady pace rather than an exact one.
    /// </summary>
    [Fact]
    public void TheRealSoundOutputMovesSteadily()
    {
        SDL.SDL3.SDL_SetHint(SDL.SDL3.SDL_HINT_AUDIO_DRIVER, "dummy"u8);
        using var player = new PreviewPlayer(media.FlashAndBeep, MediaInfo.Read(media.FlashAndBeep));
        player.Play();
        WaitUntil("playing", () => player.PositionUs > 300_000);
        var points = new List<(double At, double Position)>();
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed.TotalSeconds < 2)
        {
            points.Add((watch.Elapsed.TotalMilliseconds, player.PositionUs / 1000.0));
            Thread.Sleep(1);
        }
        var pace = (points[^1].Position - points[0].Position) / (points[^1].At - points[0].At);
        // How far each tenth of a second is from that pace. A position that moves in jumps, or stands
        // still at times, is off in most of them. The stand-in itself may be late once in a while.
        var off = points.TakeWhile(p => p.At + 100 <= points[^1].At).Select(from =>
        {
            var to = points.First(p => p.At >= from.At + 100);
            return Math.Abs(to.Position - from.Position - (to.At - from.At) * pace);
        }).Order().ToList();
        var usual = off[off.Count * 8 / 10];
        log.WriteLine($"Pace {pace:0.000}, usually at most {usual:0} ms off, once {off[^1]:0} ms");
        Assert.InRange(pace, 0.7, 1.15);
        Assert.InRange(usual, 0, 20);
        player.SeekTo(8_800_000);
        WaitUntil("the end", () => !player.IsPlaying);
        Assert.InRange(player.PositionUs, 8_950_000, 9_100_000);
    }
}
