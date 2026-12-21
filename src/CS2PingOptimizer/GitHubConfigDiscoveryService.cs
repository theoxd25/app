using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CS2PingOptimizer;

public sealed record PublicNodeCandidate(string Protocol, string Host, int Port, string Source, bool TcpReachable, string Label, string ShareUri);

public static class GitHubConfigDiscoveryService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(12) };
    private static readonly (string Name, string Url)[] Sources =
    {
        ("ConfigCollector", "https://raw.githubusercontent.com/yangzhijun0325/ConfigCollector/main/api/allConfigs.json"),
        ("V2RAYCONFIGSPOOL", "https://raw.githubusercontent.com/ARMANERGAN/V2RAYCONFIGSPOOL/main/V2RAY_SUB.txt"),
        ("free-nodes/fanqiang", "https://raw.githubusercontent.com/free-nodes/fanqiang/main/README.md")
    };
    private static readonly Regex UriPattern = new(@"(?i)(?:vless|vmess|trojan|ss|shadowsocks|hysteria2|hy2|tuic|wireguard)://[^\s<>]+", RegexOptions.Compiled);
    private static readonly Regex WireGuardEndpoint = new(@"(?im)^\s*Endpoint\s*=\s*(?<host>[^:\s]+):(?<port>\d{1,5})\s*$", RegexOptions.Compiled);

    public static async Task<IReadOnlyList<PublicNodeCandidate>> DiscoverAndProbeAsync(CancellationToken cancellationToken = default)
    {
        var candidates = new Dictionary<string, (string Protocol, string Host, int Port, string Source, string Label, string ShareUri)>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in Sources)
        {
            try
            {
                using var response = await Http.GetAsync(source.Url, cancellationToken);
                response.EnsureSuccessStatusCode();
                var body = await response.Content.ReadAsStringAsync(cancellationToken);
                if (body.Length > 2_500_000) continue;

                foreach (Match match in UriPattern.Matches(body))
                {
                    var raw = match.Value.TrimEnd(',', ';', ')', ']', '}');
                    if (!TryParseShareUri(raw, out var protocol, out var host, out var port, out var label)) continue;
                    candidates.TryAdd($"{protocol}|{host}|{port}", (protocol, host, port, source.Name, label, raw));
                }

                if (body.Contains("[Interface]", StringComparison.OrdinalIgnoreCase) &&
                    body.Contains("PrivateKey", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (Match match in WireGuardEndpoint.Matches(body))
                    {
                        if (!int.TryParse(match.Groups["port"].Value, out var port) || port is < 1 or > 65535) continue;
                        var host = match.Groups["host"].Value;
                        candidates.TryAdd($"WireGuard|{host}|{port}", ("WireGuard", host, port, source.Name, "WireGuard profile", ""));
                    }
                }
            }
            catch (Exception) { /* Public feeds are best-effort and may be unavailable. */ }
        }

        var selected = candidates.Values.Take(35).ToArray();
        using var gate = new SemaphoreSlim(8);
        var tasks = selected.Select(async item =>
        {
            await gate.WaitAsync(cancellationToken);
            try
            {
                using var tcp = new TcpClient();
                await tcp.ConnectAsync(item.Host, item.Port, cancellationToken).AsTask()
                    .WaitAsync(TimeSpan.FromSeconds(2), cancellationToken);
                return new PublicNodeCandidate(item.Protocol, item.Host, item.Port, item.Source, true, item.Label, item.ShareUri);
            }
            catch { return new PublicNodeCandidate(item.Protocol, item.Host, item.Port, item.Source, false, item.Label, item.ShareUri); }
            finally { gate.Release(); }
        });
        return await Task.WhenAll(tasks);
    }

    private static bool TryParseShareUri(string raw, out string protocol, out string host, out int port, out string label)
    {
        protocol = ""; host = ""; port = 0; label = "";
        if (raw.StartsWith("vmess://", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var json = Encoding.UTF8.GetString(DecodeBase64(raw[8..]));
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                host = root.GetProperty("add").GetString() ?? "";
                port = int.Parse(root.GetProperty("port").ToString());
                label = root.TryGetProperty("ps", out var ps) ? ps.GetString() ?? host : host;
                protocol = "VMess";
                return ValidHostPort(host, port);
            }
            catch { return false; }
        }

        if (raw.StartsWith("ss://", StringComparison.OrdinalIgnoreCase) ||
            raw.StartsWith("shadowsocks://", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var payload = raw[(raw.IndexOf("://", StringComparison.Ordinal) + 3)..].Split('#')[0].Split('?')[0];
                var at = payload.LastIndexOf('@');
                if (at < 0) payload = Encoding.UTF8.GetString(DecodeBase64(payload));
                else
                {
                    var userInfo = payload[..at];
                    if (!userInfo.Contains(':')) payload = Encoding.UTF8.GetString(DecodeBase64(userInfo)) + payload[at..];
                }
                var addressPart = payload[(payload.LastIndexOf('@') + 1)..];
                var colon = addressPart.LastIndexOf(':');
                if (colon <= 0) return false;
                host = addressPart[..colon].Trim('[', ']');
                port = int.Parse(addressPart[(colon + 1)..]);
                label = "Shadowsocks node";
                protocol = "Shadowsocks";
                return ValidHostPort(host, port);
            }
            catch { return false; }
        }

        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri)) return false;
        host = uri.Host;
        port = uri.Port;
        protocol = uri.Scheme.ToLowerInvariant() switch
        {
            "hy2" => "Hysteria2",
            "shadowsocks" => "Shadowsocks",
            _ => uri.Scheme.ToUpperInvariant()
        };
        try { label = Uri.UnescapeDataString(uri.Fragment.TrimStart('#')); }
        catch { label = ""; }
        if (string.IsNullOrWhiteSpace(label)) label = host;
        return ValidHostPort(host, port);
    }

    private static byte[] DecodeBase64(string value)
    {
        value = value.Replace('-', '+').Replace('_', '/');
        value = value.PadRight(value.Length + (4 - value.Length % 4) % 4, '=');
        return Convert.FromBase64String(value);
    }

    private static bool ValidHostPort(string host, int port) =>
        !string.IsNullOrWhiteSpace(host) && port is >= 1 and <= 65535 &&
        !host.Contains('/') && !host.Contains('\\');
}
