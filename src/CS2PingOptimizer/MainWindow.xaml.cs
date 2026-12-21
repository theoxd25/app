using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace CS2PingOptimizer;

public partial class MainWindow : Window
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };
    private readonly System.Windows.Threading.DispatcherTimer _gameTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private long? _baselineAverage;
    private double? _relayBaselineAverage;
    private readonly Dictionary<string, double> _relayBaseline = new(StringComparer.OrdinalIgnoreCase);
    private readonly SingBoxTunnelService _tunnelService = new();

    private sealed record NodeChoice(PublicNodeCandidate Candidate)
    {
        public override string ToString() => $"{Candidate.Protocol} · {Candidate.Label} · {Candidate.Host}:{Candidate.Port}";
    }

    private sealed class RelayDisplayItem
    {
        public required RelayPingResult Source { get; init; }
        public string PopId => Source.PopId.ToUpperInvariant();
        public string Description => Source.Description;
        public string CountryCode { get; init; } = "UN";
        public string PingText => Source.AverageMs.HasValue ? $"{Source.AverageMs.Value:0.0} ms" : "TIMEOUT";
        public string LossText => $"{Source.PacketLossPercent:0}% loss";
        public Brush PingBrush => !Source.AverageMs.HasValue ? Brushes.Gray :
            Source.AverageMs.Value < 60 ? new SolidColorBrush(Color.FromRgb(75, 218, 168)) :
            Source.AverageMs.Value < 110 ? new SolidColorBrush(Color.FromRgb(241, 190, 93)) :
            new SolidColorBrush(Color.FromRgb(245, 126, 126));
    }

    private List<RelayDisplayItem> _relayItems = new();

    public MainWindow()
    {
        InitializeComponent();
        _gameTimer.Tick += (_, _) => RefreshGameStatus();
        _tunnelService.Output += message => Log(message);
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
            if (!_tunnelService.IsRunning && ConnectButton.Content?.ToString() == "DISCONNECT")
            {
                ConnectionStatus.Text = "Tunnel stopped";
                ConnectButton.Content = "CONNECT";
                ConnectButton.IsEnabled = NodeSelector.Items.Count > 0;
            }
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
            ProxyStatus.Text = "Reading public GitHub feeds and checking endpoints…";
            ProxyResults.Text = "Scanning ConfigCollector, V2RAYCONFIGSPOOL and free-nodes/fanqiang…";
            var results = await GitHubConfigDiscoveryService.DiscoverAndProbeAsync();
            var importable = results.Where(x => !string.IsNullOrWhiteSpace(x.ShareUri) && x.Protocol != "WireGuard" && (x.TcpReachable || x.Protocol is "Hysteria2" or "TUIC")).ToArray();
            NodeSelector.ItemsSource = importable.Select(x => new NodeChoice(x)).ToArray();
            NodeSelector.IsEnabled = importable.Length > 0;
            NodeSelector.SelectedIndex = importable.Length > 0 ? 0 : -1;
            ConnectButton.IsEnabled = importable.Length > 0 || _tunnelService.IsRunning;
            if (results.Count == 0)
            {
                ProxyStatus.Text = "No supported share links found. Feeds may be unavailable or changed.";
                ProxyResults.Text = "";
                return;
            }

            var groups = results.GroupBy(x => x.Protocol).OrderBy(g => g.Key)
                .Select(g => $"{g.Key}: {g.Count()}");
            ProxyStatus.Text = $"{results.Count} configs found · TCP reachable: {results.Count(x => x.TcpReachable)} · importable: {importable.Length} · " + string.Join("  |  ", groups);
            ProxyResults.Text = string.Join(Environment.NewLine, results
                .OrderByDescending(x => x.TcpReachable).ThenBy(x => x.Protocol).Take(35)
                .Select(x => $"{(x.TcpReachable ? "●" : "○")} {x.Protocol,-12} {x.Host}:{x.Port,-7} {x.Source}"));
            Log($"GitHub discovery found {results.Count} endpoints; {importable.Length} are selectable for tunnel import. TCP reachability is not protocol validation.");
        }
        catch (Exception ex)
        {
            ProxyStatus.Text = $"Discovery failed: {ex.GetType().Name}";
            Log($"GitHub config scan failed: {ex.Message}");
        }
        finally { ProxyButton.IsEnabled = true; }
    }

    private async void ConnectButton_Click(object sender, RoutedEventArgs e)
    {
        ConnectButton.IsEnabled = false;
        try
        {
            if (_tunnelService.IsRunning)
            {
                await _tunnelService.StopAsync();
                ConnectionStatus.Text = "Not connected";
                ConnectButton.Content = "CONNECT";
                Log("VPN tunnel disconnected.");
                return;
            }
            if (NodeSelector.SelectedItem is not NodeChoice selected)
            {
                Log("Scan public configs and select a supported node first.");
                return;
            }
            ConnectionStatus.Text = "Starting secure TUN…";
            ConnectButton.Content = "STARTING…";
            Log($"Starting {selected.Candidate.Protocol} node {selected.Candidate.Host}:{selected.Candidate.Port}. The node operator can observe traffic metadata.");
            await _tunnelService.StartAsync(selected.Candidate.ShareUri);
            ConnectionStatus.Text = $"Connected · {selected.Candidate.Protocol}";
            ConnectButton.Content = "DISCONNECT";
            Log("TUN process started and external HTTPS connectivity check passed. CS2 UDP gameplay still needs an in-match test.");
        }
        catch (Exception ex)
        {
            ConnectionStatus.Text = "Connection failed";
            ConnectButton.Content = "CONNECT";
            Log($"Tunnel connection failed: {ex.Message}");
            MessageBox.Show(ex.Message, "CS2 VPN connection", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            ConnectButton.IsEnabled = _tunnelService.IsRunning || NodeSelector.Items.Count > 0;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _gameTimer.Stop();
        _tunnelService.Dispose();
        base.OnClosed(e);
    }
    private async void ServerPingButton_Click(object sender, RoutedEventArgs e)
    {
        ServerPingButton.IsEnabled = false;
        ServerPingStatus.Text = "Loading Steam relay locations and measuring latency…";
        try
        {
            var results = await ServerRelayService.FetchAndMeasureAsync();
            if (results.Count == 0) { ServerPingStatus.Text = "Steam returned no relay endpoints."; return; }
            var responding = results.Where(x => x.AverageMs.HasValue).ToArray();
            var currentAverage = responding.Length == 0 ? (double?)null : responding.Average(x => x.AverageMs!.Value);
            if (_relayBaselineAverage is null && currentAverage.HasValue)
            {
                _relayBaselineAverage = currentAverage.Value;
                BeforePingValue.Text = $"{currentAverage.Value:0.0} ms";
                AfterPingValue.Text = "—";
                PingDeltaValue.Text = "Baseline";
                foreach (var item in responding) _relayBaseline[item.PopId] = item.AverageMs!.Value;
            }
            else if (currentAverage.HasValue)
            {
                AfterPingValue.Text = $"{currentAverage.Value:0.0} ms";
                var delta = currentAverage.Value - _relayBaselineAverage!.Value;
                PingDeltaValue.Text = $"{delta:+0.0;-0.0;0.0} ms";
                PingDeltaValue.Foreground = delta <= 0
                    ? new SolidColorBrush(Color.FromRgb(66, 214, 164))
                    : new SolidColorBrush(Color.FromRgb(255, 155, 120));
            }

            _relayItems = results.Select(item => new RelayDisplayItem { Source = item, CountryCode = CountryCodeForPop(item.PopId) }).ToList();
            ApplyServerFilter();
            if (ServerList.Items.Count > 0) ServerList.SelectedIndex = 0;
            ServerPingStatus.Text = $"Steam POPs: {results.Count}  ·  responding: {responding.Length}  ·  " +
                (currentAverage.HasValue ? $"average {currentAverage.Value:0.0} ms" : "No ICMP responses — relays may block ping.");
            Log($"Loaded {results.Count} Steam relay locations; {responding.Length} returned ICMP replies. Estimates only, not match ping.");
        }
        catch (Exception ex)
        {
            ServerPingStatus.Text = $"Could not load Steam relay data: {ex.Message}";
            Log($"Steam SDR scan failed: {ex.GetType().Name}: {ex.Message}");
        }
        finally { ServerPingButton.IsEnabled = true; }
    }

    private void ApplyServerFilter()
    {
        if (ServerList is null) return;
        var query = ServerSearchBox?.Text?.Trim() ?? "";
        var filtered = string.IsNullOrWhiteSpace(query) ? _relayItems :
            _relayItems.Where(x => x.Description.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                                   x.PopId.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                                   x.CountryCode.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
        ServerList.ItemsSource = filtered;
    }

    private void ServerSearchBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) => ApplyServerFilter();

    private void ServerList_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (ServerList.SelectedItem is not RelayDisplayItem item) return;
        SelectedFlag.CountryCode = item.CountryCode;
        SelectedRegionName.Text = item.Description;
        SelectedRegionPing.Text = item.Source.AverageMs.HasValue ? $"{item.Source.AverageMs.Value:0.0} ms" : "No reply";
        SelectedRegionMeta.Text = $"Steam POP {item.PopId}  ·  {item.Source.Replies}/{item.Source.Sent} probes replied  ·  {item.CountryCode}";
        SelectedRegionPing.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0.35, 1.0, TimeSpan.FromMilliseconds(260)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
    }

    private void SelectBestRegion_Click(object sender, RoutedEventArgs e)
    {
        var best = _relayItems.FirstOrDefault(x => x.Source.AverageMs.HasValue);
        if (best is null) { Log("No responding relay is available to select."); return; }
        var visibleIndex = ServerList.Items.IndexOf(best);
        if (visibleIndex >= 0) ServerList.SelectedIndex = visibleIndex;
        Log($"Best measured relay estimate: {best.Description} ({best.PingText}). This does not force Steam matchmaking to use it.");
    }

    private static string CountryCodeForPop(string popId) => popId.ToLowerInvariant() switch
    {
        "ams" => "NL", "fra" => "DE", "lon" => "GB", "par" => "FR",
        "sto" => "SE", "hel" => "FI", "waw" => "PL", "mad" => "ES",
        "vie" => "AT", "mil" => "IT", "dub" => "IE", "gru" => "BR",
        "jnb" => "ZA", "sin" => "SG", "tok" => "JP", "hkg" => "HK",
        "syd" => "AU", "bom" or "maa" => "IN", "icn" => "KR",
        "tpe" => "TW", "dxb" => "AE", "ist" => "TR",
        "iad" or "ord" or "atl" or "dfw" or "lax" or "sea" or "sjc" or "nyc" => "US",
        _ => "UN"
    };

    private void NavHome_Click(object sender, RoutedEventArgs e) => MainScroll.ScrollToTop();
    private void NavServers_Click(object sender, RoutedEventArgs e) => ServerSection.BringIntoView();
    private void NavNodes_Click(object sender, RoutedEventArgs e) => NodesSection.BringIntoView();
    private void NavDiagnostics_Click(object sender, RoutedEventArgs e)
    {
        DiagnosticsSection.IsExpanded = true;
        DiagnosticsSection.BringIntoView();
    }
    private void NavActivity_Click(object sender, RoutedEventArgs e) => ActivitySection.BringIntoView();

}
