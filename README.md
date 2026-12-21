# CS2 Ping Optimizer

A Windows desktop diagnostics utility for Counter-Strike 2. It measures network conditions and compares candidate approaches without silently changing system networking.

## Current desktop app

- Detects whether `cs2.exe` is running.
- Repeated ICMP ping test with min/average/max, packet loss and range-based jitter.
- In-memory baseline and before/after comparison for the selected ICMP target.
- Traceroute diagnostics (up to 12 hops).
- Cloudflare and Google DNS-over-HTTPS lookup timing benchmark. This measures DNS lookup time only; it does not alter Windows DNS settings.
- Public SOCKS5 feed discovery (Dahono and ProxyNests). Endpoints are untrusted and discovery-only; the app does not connect to them or route game traffic through them.
- Links to provider split-tunnel documentation.
- Local UDP listener count and activity log.

## Important limitations

ICMP latency is not the in-game CS2 server ping. Game servers may block ICMP, and DNS lookup speed does not normally reduce established game-session packet latency. Public proxy lists are untrusted; SOCKS5 alone does not guarantee UDP ASSOCIATE support. A true CS2-only alternate route requires a vetted process-scoped UDP tunnel and a relay that supports the game's traffic. This build does not include such a tunnel, does not install drivers, and does not change the default route, system DNS, firewall, or adapter configuration.

No ping improvement is guaranteed. Test the same actual game server under comparable conditions before deciding whether any external route helps.

## Build

The GitHub Actions workflow builds and publishes a self-contained Windows x64 executable using .NET 10:

- Restore and Release build
- Self-contained `win-x64` single-file publish
- Artifact: `CS2PingOptimizer-win-x64`

See [the Windows build workflow](.github/workflows/build-windows.yml).

## Run locally

Install the .NET 10 SDK, then:

```powershell
dotnet restore src/CS2PingOptimizer/CS2PingOptimizer.csproj
dotnet run --project src/CS2PingOptimizer/CS2PingOptimizer.csproj
```

## Roadmap

- Validate CS2 server endpoints from actual game sessions (with user consent).
- Add safe historical benchmark storage and export.
- Evaluate a signed, auditable process-scoped UDP tunnel only after a trusted relay design is available.
