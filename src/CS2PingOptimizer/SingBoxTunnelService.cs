using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CS2PingOptimizer;

public sealed class SingBoxTunnelService : IDisposable
{
    private const string Version = "1.14.10";
    private const string ArchiveUrl = "https://github.com/SagerNet/sing-box/releases/download/v1.14.10/sing-box-1.14.10-windows-amd64.zip";
    private const string ArchiveSha256 = "d7511909646e200c4e37ca518755d9c111d890eb41db7314e88c92c5f8005a77";
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(3) };
    private readonly string _engineDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CS2PingOptimizer", "engine", Version);
    private Process? _process;
    private string? _configPath;
    private readonly StringBuilder _runtimeOutput = new();
    private readonly object _outputLock = new();

    public bool IsRunning => _process is { HasExited: false };
    public event Action<string>? Output;

    public async Task StartAsync(string shareUri, CancellationToken cancellationToken = default)
    {
        if (IsRunning) throw new InvalidOperationException("The tunnel is already running.");
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitOperatingSystem)
            throw new PlatformNotSupportedException("The bundled tunnel engine currently supports Windows x64 only.");
        if (!IsAdministrator())
            throw new InvalidOperationException("Administrator permission is required for Windows TUN routing. Restart the app as administrator.");

        var outbound = BuildOutbound(shareUri);
        var exe = await EnsureEngineAsync(cancellationToken);
        var config = BuildTunConfig(outbound);
        Directory.CreateDirectory(_engineDirectory);
        _configPath = Path.Combine(_engineDirectory, "cs2-tunnel.json");
        await File.WriteAllTextAsync(_configPath, config.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false), cancellationToken);

        var check = await RunCheckAsync(exe, _configPath, cancellationToken);
        if (check.ExitCode != 0)
        {
            File.Delete(_configPath);
            _configPath = null;
            throw new InvalidOperationException("sing-box rejected this node configuration: " + Trim(check.Output));
        }

        var start = new ProcessStartInfo(exe)
        {
            WorkingDirectory = _engineDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add("run");
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add(_configPath);
        _runtimeOutput.Clear();
        _process = new Process { StartInfo = start, EnableRaisingEvents = true };
        _process.OutputDataReceived += (_, e) => CaptureRuntimeLine(e.Data);
        _process.ErrorDataReceived += (_, e) => CaptureRuntimeLine(e.Data);
        _process.Exited += (_, _) =>
        {
            Output?.Invoke($"sing-box exited with code {_process?.ExitCode}.");
            DeleteRuntimeConfig();
        };
        try
        {
            if (!_process.Start()) throw new InvalidOperationException("Could not start sing-box.");
            _process.BeginOutputReadLine();
            _process.BeginErrorReadLine();
        }
        catch
        {
            _process.Dispose();
            _process = null;
            DeleteRuntimeConfig();
            throw;
        }

        // sing-box reads the config by path during startup. Keep it on disk for the
        // entire process lifetime; deleting it immediately after Process.Start races
        // the child process and causes "The system cannot find the file specified".
        await Task.Delay(1800, cancellationToken);
        if (_process.HasExited)
        {
            var exitCode = _process.ExitCode;
            await Task.Delay(250, cancellationToken);
            string details;
            lock (_outputLock) details = _runtimeOutput.ToString();
            _process.Dispose();
            _process = null;
            DeleteRuntimeConfig();
            throw new InvalidOperationException($"The tunnel stopped during startup (exit code {exitCode}). sing-box output: {Trim(details)}");
        }
        try
        {
            using var probe = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
            var publicIp = (await probe.GetStringAsync("https://api.ipify.org", cancellationToken)).Trim();
            if (string.IsNullOrWhiteSpace(publicIp)) throw new InvalidOperationException("The external IP check returned an empty response.");
            Output?.Invoke($"TUN HTTPS connectivity verified. Observed egress IP: {publicIp}");
        }
        catch (Exception ex)
        {
            await StopAsync();
            throw new InvalidOperationException("sing-box started, but the tunneled HTTPS connectivity check failed. The node may be offline, blocked or misconfigured. " + ex.Message, ex);
        }
    }

    public async Task StopAsync()
    {
        var process = _process;
        _process = null;
        if (process is null) return;
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));
            }
        }
        catch (Exception ex) { Output?.Invoke("Stop warning: " + ex.Message); }
        finally
        {
            process.Dispose();
            DeleteRuntimeConfig();
        }
        Output?.Invoke("Tunnel process stopped. sing-box should have removed its TUN routes.");
    }

    private void DeleteRuntimeConfig()
    {
        var path = _configPath;
        _configPath = null;
        if (string.IsNullOrWhiteSpace(path)) return;
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) { Output?.Invoke("Could not remove temporary tunnel config: " + ex.Message); }
    }

    private async Task<string> EnsureEngineAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_engineDirectory);
        var exe = Path.Combine(_engineDirectory, "sing-box.exe");
        var stamp = Path.Combine(_engineDirectory, "engine.sha256");
        if (File.Exists(exe) && File.Exists(stamp) &&
            (await File.ReadAllTextAsync(stamp, cancellationToken)).Trim().Equals(ArchiveSha256, StringComparison.OrdinalIgnoreCase))
            return exe;

        Output?.Invoke($"Downloading official sing-box {Version} engine (~30 MB)...");
        var archive = Path.Combine(_engineDirectory, "sing-box.zip");
        await using (var input = await Http.GetStreamAsync(ArchiveUrl, cancellationToken))
        await using (var output = new FileStream(archive, FileMode.Create, FileAccess.Write, FileShare.None))
            await input.CopyToAsync(output, cancellationToken);

        await using (var file = File.OpenRead(archive))
        {
            var hash = Convert.ToHexString(await SHA256.HashDataAsync(file, cancellationToken)).ToLowerInvariant();
            if (!hash.Equals(ArchiveSha256, StringComparison.Ordinal))
            {
                File.Delete(archive);
                throw new CryptographicException("The downloaded sing-box archive failed SHA-256 verification.");
            }
        }

        using (var zip = ZipFile.OpenRead(archive))
        {
            foreach (var entry in zip.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name)) continue;
                var destination = Path.GetFullPath(Path.Combine(_engineDirectory, entry.Name));
                if (!destination.StartsWith(Path.GetFullPath(_engineDirectory) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Unsafe path in sing-box archive.");
                entry.ExtractToFile(destination, overwrite: true);
            }
        }
        File.Delete(archive);
        if (!File.Exists(exe)) throw new FileNotFoundException("sing-box.exe was not present in the verified archive.");
        await File.WriteAllTextAsync(stamp, ArchiveSha256, cancellationToken);
        Output?.Invoke("Official sing-box engine downloaded and SHA-256 verified.");
        return exe;
    }

    private static JsonObject BuildTunConfig(JsonObject outbound)
    {
        var config = new JsonObject
        {
            ["log"] = new JsonObject { ["level"] = "info", ["timestamp"] = true },
            ["dns"] = new JsonObject
            {
                ["servers"] = new JsonArray(new JsonObject { ["type"] = "tls", ["tag"] = "dns-remote", ["server"] = "1.1.1.1", ["server_port"] = 853 }),
                ["final"] = "dns-remote",
                ["strategy"] = "prefer_ipv4"
            },
            ["inbounds"] = new JsonArray(new JsonObject
            {
                ["type"] = "tun",
                ["tag"] = "tun-in",
                ["interface_name"] = "CS2 Ping Optimizer",
                ["address"] = new JsonArray("172.19.0.1/30", "fdfe:dcba:9876::1/126"),
                ["mtu"] = 1400,
                ["auto_route"] = true,
                ["strict_route"] = false,
                ["stack"] = "system",
                ["dns_mode"] = "native"
            }),
            ["outbounds"] = new JsonArray(outbound, new JsonObject { ["type"] = "direct", ["tag"] = "direct" }),
            ["route"] = new JsonObject
            {
                ["auto_detect_interface"] = true,
                ["final"] = "proxy",
                ["rules"] = new JsonArray(new JsonObject { ["protocol"] = "dns", ["action"] = "hijack-dns" })
            }
        };
        outbound["tag"] = "proxy";
        return config;
    }

    private static JsonObject BuildOutbound(string raw)
    {
        if (!Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var uri))
            throw new FormatException("Invalid share link.");
        var scheme = uri.Scheme.ToLowerInvariant();
        var host = uri.Host;
        var port = uri.Port;
        if (string.IsNullOrWhiteSpace(host) || port is < 1 or > 65535)
            throw new FormatException("The node link has no valid server address and port.");

        var query = ParseQuery(uri.Query);
        var fragment = Uri.UnescapeDataString(uri.Fragment.TrimStart('#'));
        JsonObject tls = new() { ["enabled"] = true };
        var sni = Get(query, "sni", "peer", "servername");
        if (!string.IsNullOrWhiteSpace(sni)) tls["server_name"] = sni;
        if (Get(query, "allowInsecure", "insecure") is "1" or "true") tls["insecure"] = true;
        var fp = Get(query, "fp", "fingerprint");
        if (!string.IsNullOrWhiteSpace(fp)) tls["utls"] = new JsonObject { ["enabled"] = true, ["fingerprint"] = fp };
        var alpn = Get(query, "alpn");
        if (!string.IsNullOrWhiteSpace(alpn)) tls["alpn"] = new JsonArray(alpn.Split(',').Select(x => (JsonNode?)JsonValue.Create(x)).ToArray());

        switch (scheme)
        {
            case "vless":
            {
                var id = Uri.UnescapeDataString(uri.UserInfo);
                if (string.IsNullOrWhiteSpace(id)) throw new FormatException("VLESS link is missing its UUID.");
                var node = new JsonObject { ["type"] = "vless", ["server"] = host, ["server_port"] = port, ["uuid"] = id };
                var flow = Get(query, "flow");
                if (!string.IsNullOrWhiteSpace(flow)) node["flow"] = flow;
                var security = Get(query, "security");
                if (security is "tls" or "reality") node["tls"] = MakeTls(tls, security == "reality" ? query : null);
                AddTransport(node, query);
                return node;
            }
            case "vmess":
            {
                var payload = DecodeBase64(raw[8..].Split('#')[0].Split('?')[0]);
                using var doc = JsonDocument.Parse(payload);
                var root = doc.RootElement;
                host = root.GetProperty("add").GetString() ?? host;
                port = int.Parse(root.GetProperty("port").ToString());
                var node = new JsonObject
                {
                    ["type"] = "vmess", ["server"] = host, ["server_port"] = port,
                    ["uuid"] = root.GetProperty("id").GetString(),
                    ["security"] = ReadString(root, "scy") ?? "auto",
                    ["alter_id"] = ReadInt(root, "aid"),
                    ["packet_encoding"] = "xudp"
                };
                var vmessTls = ReadString(root, "tls");
                if (vmessTls is "tls" or "true")
                {
                    var vmessTlsObj = new JsonObject { ["enabled"] = true };
                    var serverName = ReadString(root, "sni") ?? ReadString(root, "host");
                    if (!string.IsNullOrWhiteSpace(serverName)) vmessTlsObj["server_name"] = serverName;
                    node["tls"] = vmessTlsObj;
                }
                var transport = ReadString(root, "net");
                if (transport == "ws")
                    node["transport"] = new JsonObject { ["type"] = "ws", ["path"] = ReadString(root, "path") ?? "/", ["headers"] = new JsonObject { ["Host"] = ReadString(root, "host") ?? host } };
                else if (transport == "grpc")
                    node["transport"] = new JsonObject { ["type"] = "grpc", ["service_name"] = ReadString(root, "path") ?? "" };
                return node;
            }
            case "trojan":
            {
                var password = Uri.UnescapeDataString(uri.UserInfo);
                if (string.IsNullOrEmpty(password)) throw new FormatException("Trojan link is missing its password.");
                var node = new JsonObject { ["type"] = "trojan", ["server"] = host, ["server_port"] = port, ["password"] = password, ["tls"] = MakeTls(tls, null) };
                AddTransport(node, query);
                return node;
            }
            case "ss":
            case "shadowsocks":
            {
                var payload = raw[(raw.IndexOf("://", StringComparison.Ordinal) + 3)..].Split('#')[0].Split('?')[0];
                string method, password;
                var at = payload.LastIndexOf('@');
                if (at < 0)
                {
                    var decoded = Encoding.UTF8.GetString(DecodeBase64(payload));
                    var split = decoded.LastIndexOf('@');
                    if (split < 0) throw new FormatException("Invalid Shadowsocks credentials.");
                    (method, password) = SplitMethodPassword(decoded[..split]);
                    var server = new Uri("ss://" + decoded.Replace("@", "@"));
                    host = server.Host; port = server.Port;
                }
                else
                {
                    var credentials = payload[..at];
                    if (!credentials.Contains(':')) credentials = Encoding.UTF8.GetString(DecodeBase64(credentials));
                    (method, password) = SplitMethodPassword(credentials);
                    var serverPart = payload[(at + 1)..];
                    var serverUri = new Uri("ss://" + serverPart);
                    host = serverUri.Host; port = serverUri.Port;
                }
                var node = new JsonObject { ["type"] = "shadowsocks", ["server"] = host, ["server_port"] = port, ["method"] = method, ["password"] = password };
                if (!string.IsNullOrWhiteSpace(Get(query, "plugin"))) throw new NotSupportedException("Shadowsocks plugins are not supported by the current import adapter.");
                return node;
            }
            case "hysteria2":
            case "hy2":
            {
                var password = Uri.UnescapeDataString(uri.UserInfo);
                if (string.IsNullOrWhiteSpace(password)) throw new FormatException("Hysteria2 link is missing its password.");
                var node = new JsonObject { ["type"] = "hysteria2", ["server"] = host, ["server_port"] = port, ["password"] = password, ["tls"] = MakeTls(tls, null) };
                var obfs = Get(query, "obfs");
                var obfsPassword = Get(query, "obfs-password", "obfs_password");
                if (!string.IsNullOrWhiteSpace(obfs))
                    node["obfs"] = new JsonObject { ["type"] = obfs, ["password"] = obfsPassword ?? "" };
                return node;
            }
            case "tuic":
            {
                var credentials = Uri.UnescapeDataString(uri.UserInfo).Split(':', 2);
                if (credentials.Length != 2) throw new FormatException("TUIC link must contain UUID:password.");
                return new JsonObject
                {
                    ["type"] = "tuic", ["server"] = host, ["server_port"] = port,
                    ["uuid"] = credentials[0], ["password"] = credentials[1],
                    ["congestion_control"] = Get(query, "congestion_control") ?? "bbr",
                    ["udp_relay_mode"] = Get(query, "udp_relay_mode") ?? "native",
                    ["tls"] = MakeTls(tls, null)
                };
            }
            default:
                throw new NotSupportedException($"Protocol '{scheme}' is not supported by this importer. Supported: VLESS, VMess, Trojan, Shadowsocks, Hysteria2 and TUIC.");
        }
    }

    private static JsonObject MakeTls(JsonObject source, Dictionary<string, string>? reality)
    {
        var tls = (JsonObject)source.DeepClone();
        if (reality is not null)
        {
            var key = Get(reality, "pbk", "publickey", "public_key");
            if (string.IsNullOrWhiteSpace(key)) throw new FormatException("Reality link is missing its public key (pbk).");
            tls["reality"] = new JsonObject { ["enabled"] = true, ["public_key"] = key, ["short_id"] = Get(reality, "sid", "shortid") ?? "" };
        }
        return tls;
    }

    private static void AddTransport(JsonObject node, Dictionary<string, string> query)
    {
        var type = Get(query, "type", "network");
        if (type == "ws")
        {
            var headers = new JsonObject();
            var host = Get(query, "host");
            if (!string.IsNullOrWhiteSpace(host)) headers["Host"] = host;
            node["transport"] = new JsonObject { ["type"] = "ws", ["path"] = Get(query, "path") ?? "/", ["headers"] = headers };
        }
        else if (type == "grpc")
            node["transport"] = new JsonObject { ["type"] = "grpc", ["service_name"] = Get(query, "serviceName", "service_name") ?? "" };
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = part.Split('=', 2);
            result[Uri.UnescapeDataString(pair[0].Replace('+', ' '))] =
                pair.Length > 1 ? Uri.UnescapeDataString(pair[1].Replace('+', ' ')) : "";
        }
        return result;
    }

    private static string? Get(Dictionary<string, string> values, params string[] keys)
    {
        foreach (var key in keys) if (values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)) return value;
        return null;
    }

    private static (string Method, string Password) SplitMethodPassword(string value)
    {
        var colon = value.IndexOf(':');
        if (colon <= 0) throw new FormatException("Invalid Shadowsocks method/password.");
        return (value[..colon], value[(colon + 1)..]);
    }

    private static byte[] DecodeBase64(string value)
    {
        value = Uri.UnescapeDataString(value).Replace('-', '+').Replace('_', '/');
        value = value.PadRight(value.Length + (4 - value.Length % 4) % 4, '=');
        return Convert.FromBase64String(value);
    }

    private static string? ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) ? value.ToString() : null;
    private static int ReadInt(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && int.TryParse(value.ToString(), out var result) ? result : 0;
    private void CaptureRuntimeLine(string? line)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        lock (_outputLock)
        {
            _runtimeOutput.AppendLine(line);
            if (_runtimeOutput.Length > 12000)
                _runtimeOutput.Remove(0, _runtimeOutput.Length - 12000);
        }
        Output?.Invoke(line);
    }

    private static string Trim(string value) => value.Length > 1800 ? value[..1800] : value;

    private static async Task<(int ExitCode, string Output)> RunCheckAsync(string exe, string config, CancellationToken cancellationToken)
    {
        var info = new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe)!, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        info.ArgumentList.Add("check"); info.ArgumentList.Add("-c"); info.ArgumentList.Add(config);
        using var process = Process.Start(info) ?? throw new InvalidOperationException("Could not validate sing-box configuration.");
        var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderr = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        return (process.ExitCode, (await stdout) + Environment.NewLine + (await stderr));
    }

    private static bool IsAdministrator()
    {
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        return new System.Security.Principal.WindowsPrincipal(identity).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
    }

    public void Dispose()
    {
        try { StopAsync().GetAwaiter().GetResult(); } catch { }
    }
}
