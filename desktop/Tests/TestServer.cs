using System.Net;
using System.Net.Sockets;
using System.Text;

namespace TempoTuneStudio.Desktop.Tests;

/// <summary>
/// Serves one file on this computer. Other answers are found under "missing", "page", "cut" (stops
/// halfway) and "slow" (never finishes).
/// </summary>
public sealed class TestServer : IDisposable
{
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource stop = new();

    public TestServer(byte[] file)
    {
        listener.Start();
        _ = Serve(file);
    }

    public string Address => $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/";

    /// <summary>Downloads by this name that are still on the disk.</summary>
    public static string[] Downloads(string name)
    {
        var folder = Path.Combine(Path.GetTempPath(), "TempoTuneStudio downloads");
        return Directory.Exists(folder) ? Directory.GetFiles(folder, name, SearchOption.AllDirectories) : [];
    }

    private async Task Serve(byte[] file)
    {
        try
        {
            while (true)
            {
                using var client = await listener.AcceptTcpClientAsync(stop.Token);
                await using var stream = client.GetStream();
                using var reader = new StreamReader(stream);
                var path = (await reader.ReadLineAsync(stop.Token))!.Split(' ')[1];
                while (await reader.ReadLineAsync(stop.Token) is { Length: > 0 }) { }
                var status = path == "/missing" ? "404 Not Found" : "200 OK";
                var type = path == "/page" ? "text/html" : "application/octet-stream";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(
                    $"HTTP/1.1 {status}\r\nContent-Type: {type}\r\nContent-Length: {file.Length}\r\nConnection: close\r\n\r\n"),
                    stop.Token);
                var isWhole = path is not ("/cut" or "/slow");
                await stream.WriteAsync(file.AsMemory(0, isWhole ? file.Length : file.Length / 2), stop.Token);
                if (path == "/slow") await reader.ReadLineAsync(stop.Token); // until the other side leaves
            }
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or ObjectDisposedException)
        {
            // The test is over
        }
    }

    public void Dispose()
    {
        stop.Cancel();
        listener.Dispose();
    }
}
