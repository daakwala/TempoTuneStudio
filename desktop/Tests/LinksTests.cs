namespace TempoTuneStudio.Desktop.Tests;

public sealed class LinksTests
{
    [Theory]
    [InlineData("", null, false)]
    [InlineData("https:", null, false)] // still typing
    [InlineData("https://example.com/a.mp4", null, true)]
    [InlineData("http://example.com/a.mp4", null, true)]
    [InlineData("example.com/a.mp4", "The link must start with http:// or https://", false)]
    [InlineData("https://nothing", "Enter a valid link", false)]
    public void OnlyWebLinksCanBeOpened(string link, string? problem, bool canOpen)
    {
        Assert.Equal(problem, Links.Problem(link));
        Assert.Equal(canOpen, Links.CanOpen(link));
    }

    [Theory]
    [InlineData("https://example.com/files/my%20song.mp3?key=1", "my song.mp3")]
    [InlineData("https://example.com", "download")]
    [InlineData("https://example.com/..%2F..%2Fa%3Ab.mp4", "a_b.mp4")]
    public void DownloadsGetASafeName(string link, string expected) => Assert.Equal(expected, Links.NameOf(link));

    [Fact]
    public async Task AFileIsDownloadedWhole()
    {
        var content = new byte[300_000];
        new Random(1).NextBytes(content);
        using var server = new TestServer(content);
        var progress = new List<double>();
        var file = await Links.Download(server.Address + "whole.bin", progress.Add, CancellationToken.None);
        Assert.Equal(content, File.ReadAllBytes(file));
        Assert.Equal(1, progress[^1]);
        Assert.Equal(progress.Order(), progress);
        Links.Forget(file);
        Assert.False(Directory.Exists(Path.GetDirectoryName(file)));
    }

    [Theory]
    [InlineData("missing", "The server answered with error 404")]
    [InlineData("page", "This link opens a web page, not a media file. Use a direct link to a video or audio file.")]
    [InlineData("cut", "The download didn't finish. Try again.")]
    public async Task ProblemsAreExplained(string path, string expected)
    {
        using var server = new TestServer(new byte[300_000]);
        var problem = await Assert.ThrowsAsync<MediaException>(
            () => Links.Download(server.Address + path, null, CancellationToken.None));
        Assert.Equal(expected, problem.Message);
        Assert.Empty(TestServer.Downloads(path));
    }

    [Fact]
    public async Task ADownloadCanBeCancelled()
    {
        using var server = new TestServer(new byte[300_000]);
        using var cancel = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Links.Download(server.Address + "slow", _ => cancel.Cancel(), cancel.Token));
        Assert.Empty(TestServer.Downloads("slow"));
    }

    [Fact]
    public void FilesOfTheUserAreNeverDeleted()
    {
        var file = Path.GetTempFileName();
        Links.Forget(file);
        Assert.True(File.Exists(file));
        File.Delete(file);
    }
}
