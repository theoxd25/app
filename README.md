# CS2 Ping Optimizer

Portable Windows desktop diagnostics for Counter-Strike 2. The release is published as a self-contained Windows x64 executable (no separately installed .NET runtime required).

## Included in the current build

- Detects whether `cs2.exe` is running.
- Repeated ICMP latency test with min/average/max, packet loss and range-based variation.
- In-memory baseline and before/after comparison.
- ICMP traceroute (up to 12 hops).
- Cloudflare and Google DNS-over-HTTPS lookup benchmark. It does not change Windows DNS settings.
- Public proxy feed discovery from Dahono and ProxyNests.
- Lightweight protocol handshake probes for public IPv4 proxy candidates:
  - SOCKS5 no-auth greeting
  - SOCKS5 UDP ASSOCIATE command acceptance
  - HTTP CONNECT acceptance
- Results are displayed in the app and activity log.
- No third-party runtime or client installation is needed for these diagnostics.

## Important limits and safety

This app is not currently a VPN and does not route CS2 traffic through discovered proxies. A successful SOCKS5 UDP ASSOCIATE reply only means the proxy accepted the command; it does not prove that its UDP relay works end-to-end or that it is suitable for CS2. The app closes test connections immediately and does not send game traffic, credentials, or user data through public proxies. Only public IPv4 endpoints are probed; private, loopback, link-local and reserved address ranges are rejected.

The current protocol probes cover SOCKS5 no-auth, SOCKS5 UDP ASSOCIATE negotiation, and HTTP CONNECT. They do not claim support for every proxy protocol, authenticated proxy mode, arbitrary VPN protocol, or production UDP tunneling.

ICMP latency is not the in-game CS2 server ping. Game servers may block ICMP. DNS lookup latency normally does not reduce latency for an already-established game session. A true CS2-only alternate route requires process-scoped packet interception and a trusted UDP-capable relay; on Windows that generally requires a signed driver or an OS networking component. This build does not install drivers, change the default route, alter system DNS/firewall/adapter settings, or promise ping reduction.

## Build

GitHub Actions builds a self-contained Windows x64 single-file publish using .NET 10. The executable is available as the `CS2PingOptimizer-win-x64` artifact after the workflow succeeds.

- [Windows build workflow](.github/workflows/build-windows.yml)
- [Latest workflow runs](https://github.com/theoxd25/app/actions)

## Run from source

Install the .NET 10 SDK, then:

```powershell
dotnet restore src/CS2PingOptimizer/CS2PingOptimizer.csproj
dotnet run --project src/CS2PingOptimizer/CS2PingOptimizer.csproj
```
