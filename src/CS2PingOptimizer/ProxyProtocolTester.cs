using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace CS2PingOptimizer;

public sealed record ProxyProbeResult(string Endpoint, bool TcpReachable, bool Socks5NoAuth, bool UdpAssociate, bool HttpConnect, string Detail);

public static class ProxyProtocolTester
{
    public static async Task<ProxyProbeResult> TestAsync(string endpoint, CancellationToken cancellationToken = default)
    {
        if (!TryParsePublicEndpoint(endpoint, out var ip, out var port))
            return new(endpoint, false, false, false, false, "Rejected: invalid or non-public IPv4 endpoint.");

        using var client = new TcpClient(AddressFamily.InterNetwork);
        try
        {
            await client.ConnectAsync(ip, port, cancellationToken).AsTask().WaitAsync(TimeSpan.FromSeconds(2), cancellationToken);
            using var stream = client.GetStream();
            stream.ReadTimeout = 1800;
            stream.WriteTimeout = 1800;

            var socks = await TestSocks5Async(stream, cancellationToken);
            if (socks.Accepted)
            {
                var udp = await TestUdpAssociateAsync(stream, cancellationToken);
                return new(endpoint, true, true, udp, false,
                    udp ? "SOCKS5 no-auth + UDP ASSOCIATE accepted (relay not yet validated)." : "SOCKS5 no-auth accepted; UDP ASSOCIATE rejected or unsupported.");
            }
        }
        catch (Exception ex) when (ex is SocketException or IOException or OperationCanceledException or TimeoutException) { }

        try
        {
            client.Close();
            using var httpClient = new TcpClient(AddressFamily.InterNetwork);
            await httpClient.ConnectAsync(ip, port, cancellationToken).AsTask().WaitAsync(TimeSpan.FromSeconds(2), cancellationToken);
            using var stream = httpClient.GetStream();
            var request = Encoding.ASCII.GetBytes("CONNECT 1.1.1.1:443 HTTP/1.1\r\nHost: 1.1.1.1:443\r\nProxy-Connection: Keep-Alive\r\n\r\n");
            await stream.WriteAsync(request, cancellationToken);
            var buffer = new byte[512];
            var read = await stream.ReadAsync(buffer, cancellationToken).AsTask().WaitAsync(TimeSpan.FromSeconds(2), cancellationToken);
            var header = Encoding.ASCII.GetString(buffer, 0, read);
            var accepted = header.StartsWith("HTTP/1.1 200", StringComparison.OrdinalIgnoreCase) ||
                           header.StartsWith("HTTP/1.0 200", StringComparison.OrdinalIgnoreCase);
            return new(endpoint, true, false, false, accepted, accepted ? "HTTP CONNECT accepted; tunnel closed immediately." : "TCP reachable; HTTP CONNECT not accepted.");
        }
        catch (Exception ex) when (ex is SocketException or IOException or OperationCanceledException or TimeoutException)
        {
            return new(endpoint, false, false, false, false, "TCP/protocol probe failed: " + ex.GetType().Name);
        }
    }

    private static async Task<(bool Accepted, byte Method)> TestSocks5Async(NetworkStream stream, CancellationToken ct)
    {
        await stream.WriteAsync(new byte[] { 5, 1, 0 }, ct);
        var response = await ReadExactAsync(stream, 2, ct);
        return (response[0] == 5 && response[1] == 0, response[1]);
    }

    private static async Task<bool> TestUdpAssociateAsync(NetworkStream stream, CancellationToken ct)
    {
        await stream.WriteAsync(new byte[] { 5, 3, 0, 1, 0, 0, 0, 0, 0, 0 }, ct);
        var head = await ReadExactAsync(stream, 4, ct);
        if (head[0] != 5 || head[1] != 0) return false;
        int addressLength = head[3] switch
        {
            1 => 4,
            4 => 16,
            3 => (await ReadExactAsync(stream, 1, ct))[0],
            _ => 0
        };
        if (addressLength == 0) return false;
        await ReadExactAsync(stream, addressLength + 2, ct);
        return true;
    }

    private static async Task<byte[]> ReadExactAsync(NetworkStream stream, int count, CancellationToken ct)
    {
        var buffer = new byte[count];
        var offset = 0;
        while (offset < count)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(offset, count - offset), ct).AsTask().WaitAsync(TimeSpan.FromSeconds(2), ct);
            if (read == 0) throw new IOException("Proxy closed connection.");
            offset += read;
        }
        return buffer;
    }

    private static bool TryParsePublicEndpoint(string value, out IPAddress ip, out int port)
    {
        ip = IPAddress.None;
        port = 0;
        var parts = value.Trim().Split(':');
        if (parts.Length != 2 || !IPAddress.TryParse(parts[0], out ip) || ip.AddressFamily != AddressFamily.InterNetwork ||
            !int.TryParse(parts[1], out port) || port is < 1 or > 65535) return false;
        var b = ip.GetAddressBytes();
        if (b[0] == 10 || b[0] == 127 || b[0] == 0 || b[0] == 169 && b[1] == 254 ||
            b[0] == 172 && b[1] >= 16 && b[1] <= 31 || b[0] == 192 && b[1] == 168 ||
            b[0] >= 224 || b[0] == 100 && b[1] >= 64 && b[1] <= 127) return false;
        return true;
    }
}