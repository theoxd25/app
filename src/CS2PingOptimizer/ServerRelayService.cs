using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Text.Json;

namespace CS2PingOptimizer;

public sealed record RelayPingResult(string PopId, string Description, double? AverageMs, long? MinMs, long? MaxMs, int Replies, int Sent, string RelayIp)
{
    public double PacketLossPercent => Sent == 0 ? 100 : (Sent - Replies) * 100d / Sent;
}

public static class ServerRelayService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private const string SdrConfigUrl = "https://api.steampowered.com/ISteamApps/GetSDRConfig/v1/?appid=730";

    public static async Task<IReadOnlyList<RelayPingResult>> FetchAndMeasureAsync(CancellationToken cancellationToken = default)
    {
        using var response = await Http.GetAsync(SdrConfigUrl, cancellationToken);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);

        if (!document.RootElement.TryGetProperty("pops", out var pops) || pops.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Steam SDR response did not contain a POP list.");

        var candidates = new List<(string Id, string Description, string Ip)>();
        foreach (var pop in pops.EnumerateObject())
        {
            if (!pop.Value.TryGetProperty("relays", out var relays) || relays.ValueKind != JsonValueKind.Array)
                continue;

            var description = pop.Value.TryGetProperty("desc", out var desc) ? desc.GetString() ?? pop.Name : pop.Name;
            foreach (var relay in relays.EnumerateArray().Take(2))
            {
                if (!relay.TryGetProperty("ipv4", out var ipElement)) continue;
                var ipText = ipElement.GetString();
                if (!IPAddress.TryParse(ipText, out var address) || address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
                    continue;
                candidates.Add((pop.Name, description, address.ToString()));
            }
        }

        using var gate = new SemaphoreSlim(8);
        var tasks = candidates.GroupBy(x => x.Id).Select(async group =>
        {
            var samples = new List<long>();
            var ips = group.Select(x => x.Ip).Distinct().ToArray();
            foreach (var ip in ips)
            {
                await gate.WaitAsync(cancellationToken);
                try
                {
                    using var ping = new Ping();
                    for (var i = 0; i < 3; i++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        try
                        {
                            var reply = await ping.SendPingAsync(IPAddress.Parse(ip), 1200);
                            if (reply.Status == IPStatus.Success) samples.Add(reply.RoundtripTime);
                        }
                        catch (PingException) { }
                        catch (InvalidOperationException) { }
                    }
                }
                finally { gate.Release(); }
            }

            var first = group.First();
            var sent = ips.Length * 3;
            return new RelayPingResult(
                first.Id, first.Description,
                samples.Count == 0 ? null : samples.Average(),
                samples.Count == 0 ? null : samples.Min(),
                samples.Count == 0 ? null : samples.Max(),
                samples.Count, sent, string.Join(", ", ips));
        });

        var results = await Task.WhenAll(tasks);
        return results.OrderBy(x => x.AverageMs ?? double.MaxValue).ThenBy(x => x.Description).ToArray();
    }
}
