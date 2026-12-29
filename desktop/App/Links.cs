using System.Net;

namespace TempoTuneStudio.Desktop;

/// <summary>Opens links that lead straight to a video or audio file. Matches the Android app.</summary>
public static class Links
{
    private static readonly TimeSpan LongestPause = TimeSpan.FromSeconds(120);

    private static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        ConnectTimeout = TimeSpan.FromSeconds(30)
    })
    {
        Timeout = Timeout.InfiniteTimeSpan // large files take long; pauses are limited instead
    };

    /// <summary>What is wrong with a link, or null. Unfinished links are not wrong yet.</summary>
    public static string? Problem(string link) => link switch
    {
        _ when IsUnfinished(link) => null,
        _ when !link.StartsWith("http://") && !link.StartsWith("https://") =>
            "The link must start with http:// or https://",
        _ when !link.Contains('.') || !Uri.TryCreate(link, UriKind.Absolute, out _) => "Enter a valid link",
        _ => null
    };

    public static bool CanOpen(string link) => !IsUnfinished(link) && Problem(link) == null;

    private static bool IsUnfinished(string link) =>
        string.IsNullOrWhiteSpace(link) || "http://".StartsWith(link) || "https://".StartsWith(link);

    /// <summary>
    /// Downloads a file to a folder of its own and returns its path. Progress is from 0 to 1, and
    /// is not reported if the server does not say how large the file is.
    /// </summary>
    public static async Task<string> Download(string link, Action<double>? progress, CancellationToken cancel)
    {
        var folder = Directory.CreateDirectory(Path.Combine(Folder, Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            // Starts again with every piece that arrives
            using var pause = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            pause.CancelAfter(LongestPause);
            using var response = await Client.GetAsync(link, HttpCompletionOption.ResponseHeadersRead, pause.Token);
            if (!response.IsSuccessStatusCode)
            {
                throw new MediaException($"The server answered with error {(int)response.StatusCode}");
            }
            if (response.Content.Headers.ContentType?.MediaType is "text/html" or "application/xhtml+xml")
            {
                throw new MediaException(
                    "This link opens a web page, not a media file. Use a direct link to a video or audio file.");
            }
            var length = response.Content.Headers.ContentLength;
            var path = Path.Combine(folder, NameOf(link));
            await using var input = await response.Content.ReadAsStreamAsync(pause.Token);
            await using var output = File.Create(path);
            var buffer = new byte[81_920];
            long received = 0;
            while (await input.ReadAsync(buffer, pause.Token) is > 0 and var count)
            {
                await output.WriteAsync(buffer.AsMemory(0, count), pause.Token);
                pause.CancelAfter(LongestPause);
                received += count;
                if (length > 0) progress?.Invoke(Math.Clamp(received / (double)length, 0, 1));
            }
            return path;
        }
        catch (Exception e)
        {
            Remove(folder);
            throw e switch
            {
                OperationCanceledException when !cancel.IsCancellationRequested =>
                    new MediaException("The server stopped answering. Try again."),
                HttpRequestException =>
                    new MediaException("The link could not be reached. Check it and your internet connection."),
                IOException or UnauthorizedAccessException =>
                    new MediaException("The download didn't finish. Try again."),
                _ => e
            };
        }
    }

    /// <summary>The name of the file in a link, made safe to use on this computer.</summary>
    internal static string NameOf(string link)
    {
        var name = WebUtility.UrlDecode(new Uri(link).Segments[^1]).Trim('/', ' ', '.');
        // Windows is the strictest, and the same everywhere is simpler
        name = string.Concat(name.Select(c => c < ' ' || "\\/:*?\"<>|".Contains(c) ? '_' : c));
        if (name.Length > 100) name = name[..60] + name[^40..];
        return name.Length == 0 ? "download" : name;
    }

    private static string Folder => Path.Combine(Path.GetTempPath(), "TempoTuneStudio downloads");

    public static bool IsDownload(string path) => path.StartsWith(Folder, StringComparison.Ordinal);

    /// <summary>Deletes a downloaded file that is no longer open. Other files are left alone.</summary>
    public static void Forget(string path)
    {
        if (IsDownload(path)) Remove(Path.GetDirectoryName(path)!);
    }

    /// <summary>Deletes what was left behind if the app was stopped, but nothing another window may use.</summary>
    public static void RemoveOld()
    {
        if (!Directory.Exists(Folder)) return;
        foreach (var folder in Directory.GetDirectories(Folder))
        {
            if (Directory.GetCreationTimeUtc(folder) < DateTime.UtcNow.AddDays(-2)) Remove(folder);
        }
    }

    private static void Remove(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Still in use. RemoveOld gets it another time.
        }
    }
}
