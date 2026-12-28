using System.Diagnostics;

namespace TempoTuneStudio.Desktop.Tests;

/// <summary>Makes short test files with the FFmpeg program that comes with the libraries.</summary>
public sealed class TestMedia : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("tempotune-test").FullName;

    public TestMedia()
    {
        FlashAndBeep = Make(
            "flash and beep.mp4",
            "-f", "lavfi", "-i", "color=black:s=320x180:r=30:d=9,drawbox=c=white:t=fill:enable='lt(mod(t,1),0.2)'",
            "-f", "lavfi", "-i", "aevalsrc='0.8*sin(2*PI*1000*t)*lt(mod(t,1),0.2)':s=44100:d=9",
            "-c:v", "mpeg4", "-q:v", "3", "-g", "45", "-c:a", "aac", "-pix_fmt", "yuv420p");
    }

    /// <summary>Once a second, a white flash and a beep start together and last 0.2 seconds.</summary>
    public string FlashAndBeep { get; }

    public string PathOf(string name) => Path.Combine(folder, name);

    public string Make(string name, params string[] arguments)
    {
        Run([.. arguments, PathOf(name)]);
        return PathOf(name);
    }

    /// <summary>Runs FFmpeg and returns what it prints.</summary>
    public string Describe(params string[] arguments) => Run(arguments);

    private static string Run(string[] arguments)
    {
        var libraries = Path.Combine(AppContext.BaseDirectory, "ffmpeg");
        var program = Path.Combine(libraries, OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg");
        var start = new ProcessStartInfo(program) { RedirectStandardError = true, RedirectStandardOutput = true };
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(program, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            start.Environment["LD_LIBRARY_PATH"] = libraries;
            start.Environment["DYLD_LIBRARY_PATH"] = libraries;
        }
        string[] all = ["-v", "error", "-y", .. arguments];
        foreach (var argument in all) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var errors = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"FFmpeg failed on {string.Join(' ', arguments)}: {errors.Result}");
        return output;
    }

    public void Dispose() => Directory.Delete(folder, recursive: true);
}
