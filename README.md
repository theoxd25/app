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

## Important: connection engine is not active yet

This build is **not a functioning VPN tunnel**. The Connect button is intentionally disabled. The GitHub scanner only reads public share links, extracts protocol/host/port metadata and checks whether a TCP connection can be opened. It does not authenticate to a node, validate end-to-end UDP forwarding, establish a tunnel, or route CS2 traffic.

Public free configs are untrusted and may be malicious, expired, overloaded or operated by unknown parties. Do not send personal, account or payment traffic through them. No config credentials are printed in the results or automatically connected.

A future real tunnel implementation requires a maintained engine (for example sing-box), a verified Windows TUN/Wintun setup, explicit user consent, safe config validation, and process-scoped routing for both CS2 and the app's own measurement traffic. Windows may require administrator permission to create a TUN adapter. This project does not silently change the default route, DNS, firewall or adapters.

## Interpreting ping

The region scanner pings Valve Steam Datagram Relay POP addresses. These measurements are relay-path estimates, **not actual in-match CS2 server ping**. Some POPs block ICMP. Before/after comparison is meaningful only when the measurement app and CS2 are both routed through the same tunnel.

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
