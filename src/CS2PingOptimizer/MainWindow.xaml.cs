using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Net;
using System.Windows;
using System.Windows.Media;

namespace CS2PingOptimizer;

public partial class MainWindow : Window
{
    private readonly System.Windows.Threading.DispatcherTimer _gameTimer = new() { Interval = TimeSpan.FromSeconds(2) };

    public MainWindow()
    {
        InitializeComponent();
        _gameTimer.Tick += (_, _) => RefreshGameStatus();
        _gameTimer.Start();
        RefreshGameStatus();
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
        }
        finally
        {
            foreach (var process in processes) process.Dispose();
        }
    }

    private async void TestButton_Click(object sender, RoutedEventArgs e)
    {
        if (!Uri.CheckHostName(TargetBox.Text.Trim()).Equals(UriHostNameType.Dns) &&
            !IPAddress.TryParse(TargetBox.Text.Trim(), out _))
        {
            TestStatus.Text = "Enter a valid hostname or IP address.";
            return;
        }

        TestButton.IsEnabled = false;
        TestStatus.Text = "Running 10 ICMP probes…";
        var samples = new List<long>();
        int lost = 0;
        try
        {
            using var ping = new Ping();
            for (int i = 0; i < 10; i++)
            {
                try
                {
                    var reply = await ping.SendPingAsync(TargetBox.Text.Trim(), 1800);
                    if (reply.Status == IPStatus.Success) samples.Add(reply.RoundtripTime);
                    else lost++;
                }
                catch (PingException) { lost++; }
                TestStatus.Text = $"Probe {i + 1}/10 · {samples.Count} replies · {lost} lost";
            }

            if (samples.Count == 0)
            {
                PingValue.Text = "—";
                MinValue.Text = AvgValue.Text = MaxValue.Text = "—";
                TestStatus.Text = "No ICMP replies. The target may block ping; this is not proof the game server is unreachable.";
                return;
            }

            long min = samples.Min(), max = samples.Max();
            double avg = samples.Average();
            PingValue.Text = Math.Round(avg).ToString("0");
            MinValue.Text = $"{min} ms";
            AvgValue.Text = $"{avg:0.0} ms";
            MaxValue.Text = $"{max} ms";
            double loss = lost * 10.0;
            TestStatus.Text = $"Completed · packet loss {loss:0.#}% · jitter (range) {max - min} ms · ICMP only";
        }
        finally
        {
            TestButton.IsEnabled = true;
        }
    }
}