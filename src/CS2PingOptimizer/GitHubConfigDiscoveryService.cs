using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace CS2PingOptimizer;

public sealed record PublicNodeCandidate(string Protocol, string Host, int Port, string Source, bool TcpReachable, string Label);

public static class GitHubConfigDiscoveryService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(12) };
    private static readonly (string Name, string Url)[] Sources =
    {
        ("ConfigCollector", "https://raw.githubusercontent.com/yangzhijun0325/ConfigCollector/main/api/allConfigs.json"),
        ("V2RAYCONFIGSPOOL", "https://raw.githubusercontent.com/ARMANERGAN/V2RAYCONFIGSPOOL/main/V2RAY_SUB.txt"),
        ("free-nodes/fanqiang", "https://raw.githubusercontent.com/free-nodes/fanqiang/main/README.md")
    };
    private static readonly Regex UriPattern = new(@"(?i)(?:vless|vmess|trojan|ss|shadowsocks|hysteria2|hy2|tuic|wireguard)://[^\s\"'<>]+", RegexOptions.Compiled);
    private static readonly Regex HostPortPattern = new(@"@(?<host>\[[^\]]+\]|[^:/?#]+):(?<port>\d{1,5})", RegexOptions.Compiled);

    public static async Task<IReadOnlyList<PublicNodeCandidate>> DiscoverAndProbeAsync(CancellationToken cancellationToken = default)
    {
        var candidates = new Dictionary<string, (string Protocol, string Host, int Port, string Source, string Label)>(StringComparer.OrdinalIgnoreCase);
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
                    if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri)) continue;
                    var protocol = uri.Scheme.ToLowerInvariant() switch
                    {
                        "shadowsocks" => "Shadowsocks",
                        "hy2" => "Hysteria2",
                        "wireguard" => "WireGuard",
                        _ => uri.Scheme.ToUpperInvariant()
                    };
                    var host = uri.Host;
                    var port = uri.Port;
                    if (string.IsNullOrWhiteSpace(host) || port is < 1 or > 65535) continue;
                    var label = Uri.UnescapeDataString(uri.Fragment.TrimStart('#'));
                    if (string.IsNullOrWhiteSpace(label)) label = host;
                    var key = $"{protocol}|{host}|{port}";
                    candidates.TryAdd(key, (protocol, host, port, source.Name, label));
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
                var connect = tcp.ConnectAsync(item.Host, item.Port, cancellationToken).AsTask();
                var completed = await Task.WhenAny(connect, Task.Delay(TimeSpan.FromSeconds(2), cancellationToken));
                var reachable = completed == connect && tcp.Connected;
                if (reachable) await connect;
                return new PublicNodeCandidate(item.Protocol, item.Host, item.Port, item.Source, reachable, item.Label);
            }
            catch { return new PublicNodeCandidate(item.Protocol, item.Host, item.Port, item.Source, false, item.Label); }
            finally { gate.Release(); }
        });
        return await Task.WhenAll(tasks);
    }
}
