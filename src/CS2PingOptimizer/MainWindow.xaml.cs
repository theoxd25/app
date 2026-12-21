using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;

namespace CS2PingOptimizer;

public partial class MainWindow : Window
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };
    private readonly System.Windows.Threading.DispatcherTimer _gameTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private long? _baselineAverage;
    private readonly Dictionary<string, double> _relayBaseline = new(StringComparer.OrdinalIgnoreCase);

    public MainWindow()
    {
        InitializeComponent();
        _gameTimer.Tick += (_, _) => RefreshGameStatus();
        _gameTimer.Start();
        RefreshGameStatus();
        Log("Ready. No system-wide network settings have been changed.");
    }

    private void RefreshGameStatus()
    {
        var processes = Process.GetProcessesByName("cs2");
        try
        {
            bool running = processes.Length > 0;
            GameStatus.Text = running ? "Running" : "Not detected";
            GameStatus.Foreground = running ? new SolidColorBrush(Color.FromRgb(66, 214, 164)) : Brushes.White;
            ProcessInfo.Text = running ? $"{processes.Length} cs2.exe process(es) detected" : "Waiting for cs2.exe";
            var peers = IPGlobalProperties.GetIPGlobalProperties().GetActiveUdpListeners();
            UdpInfo.Text = $"Local UDP sockets: {peers.Length}";
        }
        catch { UdpInfo.Text = "UDP diagnostics unavailable"; }
        finally { foreach (var p in processes) p.Dispose(); }
    }

    private void Log(string message)
    {
        Dispatcher.Invoke(() =>
        {
            ActivityBox.Text = $"[{DateTime.Now:HH:mm:ss}] {message}\n" + ActivityBox.Text;
        });
    }

    private static bool ValidTarget(string value) =>
        !string.IsNullOrWhiteSpace(value) &&
        (Uri.CheckHostName(value) == UriHostNameType.Dns || IPAddress.TryParse(value, out _));

    private async Task<List<long>> ProbeAsync(string host, int count = 10)
    {
        var values = new List<long>();
        using var ping = new Ping();
        for (int i = 0; i < count; i++)
        {
            try
            {
                var reply = await ping.SendPingAsync(host, 1600);
                if (reply.Status == IPStatus.Success) values.Add(reply.RoundtripTime);
            }
            catch { }
        }
        return values;
    }

    private async void TestButton_Click(object sender, RoutedEventArgs e)
    {
        var host = TargetBox.Text.Trim();
        if (!ValidTarget(host)) { TestStatus.Text = "Enter a valid hostname or IP address."; return; }
        TestButton.IsEnabled = false;
        try
        {
            TestStatus.Text = "Running 10 ICMP probes…";
            var values = await ProbeAsync(host);
            if (values.Count == 0) { TestStatus.Text = "No ICMP replies. Target may block ICMP."; return; }
            long min = values.Min(), max = values.Max();
            double avg = values.Average();
            PingValue.Text = Math.Round(avg).ToString("0");
            MinValue.Text = $"{min} ms"; AvgValue.Text = $"{avg:0.0} ms"; MaxValue.Text = $"{max} ms";
            TestStatus.Text = $"{values.Count}/10 replies · loss {(10-values.Count)*10}% · jitter range {max-min} ms · ICMP only";
            if (_baselineAverage is null) { _baselineAverage = (long)Math.Round(avg); CompareValue.Text = "Baseline saved"; }
            else CompareValue.Text = $"{avg-_baselineAverage:+0.0;-0.0;0.0} ms vs baseline";
            Log($"Ping {host}: avg {avg:0.0} ms, min {min}, max {max}, replies {values.Count}/10.");
        }
        finally { TestButton.IsEnabled = true; }
    }

    private async void SaveBaseline_Click(object sender, RoutedEventArgs e)
    {
        var host = TargetBox.Text.Trim();
        if (!ValidTarget(host)) { Log("Enter a valid target before saving baseline."); return; }
        var values = await ProbeAsync(host);
        if (values.Count == 0) { Log("Baseline failed: no ICMP replies."); return; }
        _baselineAverage = (long)Math.Round(values.Average());
        CompareValue.Text = $"Baseline: {_baselineAverage} ms";
        Log($"Baseline saved: {_baselineAverage} ms to {host}.");
    }

    private async void DnsTest_Click(object sender, RoutedEventArgs e)
    {
        DnsButton.IsEnabled = false;
        try
        {
            DnsStatus.Text = "Comparing encrypted DNS resolvers…";
            var domain = "steamserver.net";
            var results = await Task.WhenAll(
                MeasureDohAsync("Cloudflare", "https://cloudflare-dns.com/dns-query", domain),
                MeasureDohAsync("Google", "https://dns.google/resolve", domain));
            DnsStatus.Text = string.Join("   |   ", results.Select(x => x.Error ?? $"{x.Name}: {x.Ms:0} ms"));
            Log("DNS resolver timing completed. This tests lookup latency only; it does not change Windows DNS or game packet routing.");
        }
        finally { DnsButton.IsEnabled = true; }
    }

    private static async Task<(string Name, double Ms, string? Error)> MeasureDohAsync(string name, string endpoint, string domain)
    {
        try
        {
            var url = endpoint.Contains("cloudflare")
                ? $"{endpoint}?name={Uri.EscapeDataString(domain)}&type=A"
                : $"{endpoint}?name={Uri.EscapeDataString(domain)}&type=A";
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Accept.ParseAdd("application/dns-json");
            var sw = Stopwatch.StartNew();
            using var response = await Http.SendAsync(request);
            response.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            sw.Stop();
            return (name, sw.Elapsed.TotalMilliseconds, null);
        }
        catch (Exception ex) { return (name, 0, $"{name}: unavailable ({ex.GetType().Name})"); }
    }

    private async void TraceButton_Click(object sender, RoutedEventArgs e)
    {
        var host = TargetBox.Text.Trim();
        if (!ValidTarget(host)) { Log("Invalid trace target."); return; }
        TraceButton.IsEnabled = false;
        try
        {
            var address = (await Dns.GetHostAddressesAsync(host)).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
            if (address is null) { Log("Could not resolve an IPv4 address for traceroute."); return; }
            Log($"Traceroute to {address}; up to 12 hops.");
            using var ping = new Ping();
            for (int ttl = 1; ttl <= 12; ttl++)
            {
                var options = new PingOptions(ttl, true);
                var sw = Stopwatch.StartNew();
                try
                {
                    var reply = await ping.SendPingAsync(address, 1300, new byte[32], options);
                    sw.Stop();
                    var hop = reply.Address?.ToString() ?? "*";
                    Log($"Hop {ttl}: {hop} {(reply.Status == IPStatus.Success || reply.Status == IPStatus.TtlExpired ? $"{sw.ElapsedMilliseconds} ms" : reply.Status)}");
                    if (reply.Status == IPStatus.Success) break;
                }
                catch { Log($"Hop {ttl}: timeout"); }
            }
        }
        catch (Exception ex) { Log($"Traceroute error: {ex.Message}"); }
        finally { TraceButton.IsEnabled = true; }
    }

    private async void ProxyScan_Click(object sender, RoutedEventArgs e)
    {
        ProxyButton.IsEnabled = false;
        try
        {
            ProxyStatus.Text = "Fetching public proxy feeds and probing protocols…";
            ProxyResults.Text = "";
            var sources = new[]
            {
                ("Dahono", "https://router.dahono.com/api/proxy/free?country=TR&protocol=socks5&format=txt&limit=100"),
                ("ProxyNests", "https://api.proxynests.net/public/proxies?protocol=socks5&limit=50")
            };
            var endpoints = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var source in sources)
            {
                try
                {
                    using var response = await Http.GetAsync(source.Item2);
                    response.EnsureSuccessStatusCode();
                    var body = await response.Content.ReadAsStringAsync();
                    foreach (Match match in Regex.Matches(body, @"(?<![\d.])(?:\d{1,3}\.){3}\d{1,3}:\d{1,5}(?!\d)"))
                        endpoints.Add(match.Value);
                    Log($"{source.Item1}: feed returned {endpoints.Count} cumulative endpoint candidates.");
                }
                catch (Exception ex) { Log($"{source.Item1}: feed unavailable ({ex.GetType().Name})."); }
            }

            var candidates = endpoints.Take(12).ToArray();
            if (candidates.Length == 0)
            {
                ProxyStatus.Text = "No IPv4:port endpoints found in the feeds.";
                return;
            }

            var results = new List<ProxyProbeResult>();
            foreach (var endpoint in candidates)
            {
                var result = await ProxyProtocolTester.TestAsync(endpoint);
                results.Add(result);
                Log($"{endpoint}: {result.Detail}");
                ProxyResults.Text = string.Join(Environment.NewLine, results.Select(x =>
                    $"{x.Endpoint,-22} TCP:{(x.TcpReachable ? "OK" : "--")}  SOCKS5:{(x.Socks5NoAuth ? "OK" : "--")}  UDP ASSOC:{(x.UdpAssociate ? "OK" : "--")}  HTTP CONNECT:{(x.HttpConnect ? "OK" : "--")}"));
            }

            var udpCount = results.Count(x => x.UdpAssociate);
            var socksCount = results.Count(x => x.Socks5NoAuth);
            var httpCount = results.Count(x => x.HttpConnect);
            ProxyStatus.Text = $"Checked {results.Count} endpoints · SOCKS5 {socksCount} · UDP ASSOCIATE {udpCount} · HTTP CONNECT {httpCount}";
            Log("Probes test protocol handshakes only. UDP relay data transfer and CS2 compatibility are not established; no game traffic was routed.");
        }
        finally { ProxyButton.IsEnabled = true; }
    }


    private async void ServerPingButton_Click(object sender, RoutedEventArgs e)
    {
        ServerPingButton.IsEnabled = false;
        try
        {
            ServerPingStatus.Text = "Fetching official Steam SDR relay list and measuring POP latency…";
            ServerResults.Text = "";
            var results = await ServerRelayService.FetchAndMeasureAsync();
            if (results.Count == 0)
            {
                ServerPingStatus.Text = "Steam returned no IPv4 relay endpoints.";
                return;
            }

            if (_relayBaseline.Count == 0)
            {
                foreach (var item in results.Where(x => x.AverageMs.HasValue))
                    _relayBaseline[item.PopId] = item.AverageMs!.Value;
            }

            ServerResults.Text = string.Join(Environment.NewLine, results.Select(item =>
            {
                var avg = item.AverageMs.HasValue ? $"{item.AverageMs.Value,6:0.0} ms" : " timeout";
                var loss = $"{item.PacketLossPercent,5:0}% loss";
                var delta = item.AverageMs.HasValue && _relayBaseline.TryGetValue(item.PopId, out var baseline)
                    ? $"  Δ {item.AverageMs.Value - baseline:+0.0;-0.0;0.0} ms"
                    : "";
                return $"{item.PopId,-7} {item.Description,-34} {avg}  {loss}{delta}";
            }));

            var reachable = results.Count(x => x.AverageMs.HasValue);
            var best = results.FirstOrDefault(x => x.AverageMs.HasValue);
            ServerPingStatus.Text = $"Steam SDR POPs: {results.Count} · responding: {reachable} · " +
                (best is null ? "No ICMP replies (relays may block ping)." :
                $"lowest relay estimate: {best.Description} {best.AverageMs:0.0} ms");
            Log($"Measured {results.Count} Steam SDR POPs; {reachable} returned ICMP replies. Values are relay estimates, not actual match-server ping.");
            if (_relayBaseline.Count > 0)
                Log("Comparison uses the first successful measurement as baseline. For VPN comparison, include this app in the VPN split-tunnel list as well as CS2.");
        }
        catch (Exception ex)
        {
            ServerPingStatus.Text = $"Could not load Steam SDR data: {ex.Message}";
            Log($"Steam SDR measurement failed: {ex.GetType().Name}: {ex.Message}");
        }
        finally { ServerPingButton.IsEnabled = true; }
    }

    private void OpenWindscribe_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo("https://windscribe.com/features/windows") { UseShellExecute = true });

    private void OpenWarp_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo("https://developers.cloudflare.com/warp-client/warp-modes/") { UseShellExecute = true });
}