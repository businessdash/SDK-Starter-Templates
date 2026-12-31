using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace BusinessDash.SignIn;

/// <summary>
/// An address on this computer that the browser can come back to:
/// <c>http://127.0.0.1:{port}/{random}</c>. It listens on this computer only, on a
/// port Windows picks, and answers only its own random path, so another page can't
/// guess it. Nothing to register, no administrator rights and no firewall prompt.
/// </summary>
/// <remarks>
/// BusinessDash accepts a loopback address as a provider sign-in's
/// <c>redirectUri</c> on any port, and as a checkout's return address.
/// </remarks>
public sealed class BdLoopback : IDisposable
{
    private readonly TcpListener _listener;
    private readonly string _path;
    private readonly string _message;

    /// <param name="message">What the browser shows once it's back.</param>
    public BdLoopback(string message)
    {
        _message = message;
        _path = "/" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Url = $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}{_path}";
    }

    /// <summary>The address to give out. A path or a query can be added to it.</summary>
    public string Url { get; }

    /// <summary>Waits for the browser to come back, and answers the address it came to.</summary>
    public async Task<BdLoopbackReturn> WaitAsync(CancellationToken cancel = default)
    {
        while (true)
        {
            using var connection = await _listener.AcceptTcpClientAsync(cancel).ConfigureAwait(false);
            // One browser at a time, and never one that connects and says nothing.
            using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            patience.CancelAfter(TimeSpan.FromSeconds(5));
            try
            {
                var stream = connection.GetStream();
                var target = await ReadTargetAsync(stream, patience.Token).ConfigureAwait(false);
                var found = target is not null && Mine(target);
                await stream.WriteAsync(Answer(found), patience.Token).ConfigureAwait(false);
                if (found) return new BdLoopbackReturn(target![_path.Length..]);
            }
            catch (Exception error) when (error is IOException or OperationCanceledException)
            {
                cancel.ThrowIfCancellationRequested();
            }
        }
    }

    private bool Mine(string target) =>
        target.StartsWith(_path, StringComparison.Ordinal)
        && (target.Length == _path.Length || target[_path.Length] is '/' or '?');

    /// <summary>The address in <c>GET /path?query HTTP/1.1</c>, once the headers have all arrived.</summary>
    private static async Task<string?> ReadTargetAsync(NetworkStream stream, CancellationToken cancel)
    {
        var request = new StringBuilder();
        var buffer = new byte[4096];
        while (!request.ToString().Contains("\r\n\r\n", StringComparison.Ordinal))
        {
            var count = await stream.ReadAsync(buffer, cancel).ConfigureAwait(false);
            if (count == 0 || request.Length > 64 * 1024) return null;
            request.Append(Encoding.ASCII.GetString(buffer, 0, count));
        }

        var line = request.ToString().Split("\r\n", 2)[0].Split(' ');
        return line.Length == 3 && line[0] == "GET" ? line[1] : null;
    }

    private byte[] Answer(bool found)
    {
        var body = found
            ? "<!doctype html><html><head><meta charset=\"utf-8\"><meta name=\"color-scheme\" content=\"light dark\">"
              + "<title>Done</title></head><body style=\"font:18px 'Segoe UI',sans-serif;display:grid;"
              + $"place-items:center;min-height:90vh;margin:0 16px\"><p>{WebUtility.HtmlEncode(_message)}</p></body></html>"
            : "";
        var bytes = Encoding.UTF8.GetBytes(body);
        var head = $"HTTP/1.1 {(found ? "200 OK" : "404 Not Found")}\r\n"
            + "Content-Type: text/html; charset=utf-8\r\n"
            + "Cache-Control: no-store\r\nReferrer-Policy: no-referrer\r\n"
            + $"Content-Length: {bytes.Length}\r\nConnection: close\r\n\r\n";
        return [.. Encoding.ASCII.GetBytes(head), .. bytes];
    }

    public void Dispose() => _listener.Dispose();
}

/// <summary>What came after the address: a path, a query, or both.</summary>
public sealed class BdLoopbackReturn
{
    private readonly Dictionary<string, string> _query = [];

    internal BdLoopbackReturn(string rest)
    {
        var mark = rest.IndexOf('?');
        Path = mark < 0 ? rest : rest[..mark];
        if (mark < 0) return;
        foreach (var pair in rest[(mark + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', 2);
            _query[WebUtility.UrlDecode(parts[0])] = parts.Length > 1 ? WebUtility.UrlDecode(parts[1]) : "";
        }
    }

    /// <summary>"" or "/success", without the random part.</summary>
    public string Path { get; }

    public string? this[string name] => _query.GetValueOrDefault(name);
}
