# CS2 VPN / Ping Optimizer

A portable Windows x64 dashboard for CS2 network diagnostics and public VPN-config discovery.

## Current features

- Simplified VPN-style dashboard with CS2 process detection and connection state.
- Steam Datagram Relay (SDR) region discovery from Valve's official public configuration.
- Country flags for recognized relay POP codes.
- Before/after relay latency comparison using the first successful scan as the baseline.
- Min/average/max ping, packet-loss estimate and relay-region ranking.
- GitHub public-config discovery from ConfigCollector, V2RAYCONFIGSPOOL and free-nodes/fanqiang.
- Share-link parsing for VLESS, VMess, Trojan, Shadowsocks, Hysteria2 and TUIC; basic WireGuard Endpoint profile detection.
- Basic TCP endpoint reachability checks for discovered nodes.
- Advanced ICMP target test, traceroute and DNS-over-HTTPS benchmark.
- Self-contained Windows x64 publish; no separate .NET runtime install required.

## Redesigned interface

The WPF client now uses a dark, compact network-control layout with:
- A left navigation rail that jumps to Overview, Server locations, VPN nodes, Diagnostics and Activity.
- Server locations rendered as an interactive list rather than a read-only text dump. Select a relay to inspect its flag, measured latency and packet-loss estimate; filter by city, POP code or country; jump to the best responding relay.
- Offline vector-drawn country flags through a native WPF control. Flags do not depend on emoji fonts, remote image requests or a network connection.
- Consistent Segoe Fluent icon glyphs, clear latency colour states, hover/press transitions, a short startup fade and animated selected-region feedback.
- Separate node discovery and diagnostics panels with a clearer visual hierarchy.

The interaction and information architecture were informed by public projects such as [CS2 Matchmaking Server Picker](https://github.com/simonsagstetter/cs2-mm-server-picker) (focused relay selection and latency comparison), [Hiddify](https://github.com/hiddify/hiddify-app) (simple multi-protocol client workflow), and [Singboard](https://github.com/Yuu518/singboard) (separate overview, proxy, connection and log surfaces). This project keeps its own WPF implementation and does not copy their source or assets.

**Server-selection note:** selecting a Steam POP in this app is currently for inspection and comparison only. It does not alter Valve matchmaking or force CS2 to use that POP.

## One-click automatic connect

The primary **AUTO CONNECT** action now performs the setup workflow:
1. Shows a safety confirmation before routing system-wide traffic through an untrusted public community node.
2. Fetches fresh public configs from the configured GitHub feeds.
3. Filters supported share links and measures TCP connection-establishment time for reachable endpoints. This is a preliminary ranking signal, not a game-ping measurement.
4. Tries candidates in latency order. Each candidate must pass sing-box configuration validation, tunnel startup and a tunneled HTTPS egress check before it is considered connected. Failed candidates are skipped automatically.
5. If `cs2.exe` is not running, asks Steam to launch Counter-Strike 2 (AppID 730), then waits for the game process.
6. Measures Steam relay ICMP latency before and after the tunnel (best effort) and displays the average change.

The app is manifested to request administrator privileges because Windows TUN routing requires them. The connect button is available immediately; users no longer need to scan nodes manually first. The before/after comparison uses Steam relay ICMP averages; it is not a substitute for the live CS2 match ping.

## Real tunnel engine

The Windows client now integrates the official **sing-box 1.14.10** engine in TUN mode.

- On first connection, it downloads the official Windows x64 release archive directly from SagerNet and verifies its SHA-256 digest before extracting it under `%LOCALAPPDATA%\\CS2PingOptimizer\\engine`.
- Creates a Windows TUN interface named `CS2 Ping Optimizer`, configures automatic routes and strict DNS handling, and runs sing-box as a child process.
- Validates generated configuration with `sing-box check` before starting the tunnel.
- The automatic workflow ranks reachable TCP endpoints by connection-establishment time (UDP-only candidates may have unknown timing), tries candidates in order, and requires sing-box config validation plus a tunneled HTTPS egress check before showing a tunnel as active.
- Connect/disconnect stops and supervises the sing-box process. The app requests Windows administrator elevation because system TUN routing requires it.
- Import adapter currently supports VLESS (TLS/Reality, WebSocket and gRPC), VMess (TLS, WebSocket and gRPC), Trojan, Shadowsocks without plugins, Hysteria2 and TUIC.
- WireGuard profile endpoints may be discovered in feeds but are not yet selectable for connection. HTTP/SOCKS-only proxies are not treated as game VPNs.

**Important limitations:** this is a real system-wide TUN tunnel, not process-only CS2 routing. While connected, other Windows traffic may also pass through the selected node. There is no guaranteed kill switch if the core crashes, and this version does not yet prove that a specific CS2 match's UDP packets use the node. Confirm UDP gameplay in a real match before relying on it. Public free nodes are operated by unknown parties; they can inspect traffic metadata and may log traffic. Avoid accounts, payments and sensitive activity over them. A reachable TCP port is not proof that protocol authentication, UDP forwarding or good latency works.

The engine version and archive hash are pinned in source. The engine binary is downloaded from the official SagerNet GitHub release at runtime rather than committed to this repository. See [sing-box releases](https://github.com/SagerNet/sing-box/releases/tag/v1.14.10) and [sing-box TUN documentation](https://sing-box.sagernet.org/en/docs/configuration/inbound/tun/).

## Interpreting ping

The region scanner pings Valve Steam Datagram Relay POP addresses. These measurements are relay-path estimates, **not actual in-match CS2 server ping**. Some POPs block ICMP. Before/after comparison is meaningful only when the measurement app and CS2 are both routed through the same tunnel. However, ICMP is not carried by every proxy protocol, so Steam relay ping scans can time out even while HTTPS traffic is tunneled; validate UDP and latency in a real CS2 match.

## Public discovery sources

- [ConfigCollector](https://github.com/yangzhijun0325/ConfigCollector)
- [V2RAYCONFIGSPOOL](https://github.com/ARMANERGAN/V2RAYCONFIGSPOOL)
- [free-nodes/fanqiang](https://github.com/free-nodes/fanqiang)
- [sing-box](https://github.com/SagerNet/sing-box)

## Build

GitHub Actions publishes a self-contained Windows x64 artifact after a successful run.

- [Windows build workflow](.github/workflows/build-windows.yml)
- [Valve Steam SDR configuration endpoint](https://api.steampowered.com/ISteamApps/GetSDRConfig/v1/?appid=730)
- [Server Picker X](https://github.com/FN-FAL113/server-picker-x)
- [Latest workflow runs](https://github.com/theoxd25/app/actions)

## Run from source

Install the .NET 10 SDK, then:

```powershell
dotnet restore src/CS2PingOptimizer/CS2PingOptimizer.csproj
dotnet run --project src/CS2PingOptimizer/CS2PingOptimizer.csproj
```
