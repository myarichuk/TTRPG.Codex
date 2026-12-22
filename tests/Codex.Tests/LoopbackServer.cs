using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Codex.Tests;

/// <summary>A tiny HTTP server on this computer that remembers what it was asked for, so a test can tell whether a request
/// ever reached an address, which a fake handler behind one client cannot.</summary>
internal sealed class LoopbackServer : IDisposable
{
    public sealed record Reply(int Status, byte[] Body, string? Location = null, string ContentType = "application/json")
    {
        public static Reply Json(string json, int status = 200) => new(status, Encoding.UTF8.GetBytes(json));
    }

    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly Func<string, Reply> _answer;

    public LoopbackServer(Func<string, Reply> answer)
    {
        _answer = answer;
        _listener.Start();
        Origin = $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}";
        _ = Task.Run(AcceptAsync);
    }

    public string Origin { get; }

    public ConcurrentQueue<string> Requests { get; } = new();

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
            {
                var client = await _listener.AcceptTcpClientAsync();
                _ = Task.Run(() => ServeAsync(client));
            }
        }
        catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
        {
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using var _ = client;
        try
        {
            var stream = client.GetStream();
            var head = new StringBuilder();
            var one = new byte[1];
            while (!head.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
            {
                if (await stream.ReadAsync(one) == 0) return;
                head.Append((char)one[0]);
            }

            var lines = head.ToString().Split("\r\n");
            var length = lines.Where(l => l.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                .Select(l => int.Parse(l.Split(':')[1].Trim())).FirstOrDefault();
            await stream.ReadExactlyAsync(new byte[length]);

            var path = lines[0].Split(' ')[1];
            Requests.Enqueue(path);
            var reply = _answer(path);
            var location = reply.Location == null ? string.Empty : $"Location: {reply.Location}\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(
                $"HTTP/1.1 {reply.Status} X\r\nContent-Type: {reply.ContentType}\r\nContent-Length: {reply.Body.Length}\r\n{location}Connection: close\r\n\r\n"));
            await stream.WriteAsync(reply.Body);
        }
        catch (Exception ex) when (ex is IOException or SocketException)
        {
        }
    }

    public void Dispose() => _listener.Stop();
}
