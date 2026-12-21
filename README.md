# CS2 Ping Optimizer

A Windows desktop utility focused on measuring and safely improving Counter-Strike 2 network conditions.

## Safety-first scope
- Detects the CS2 process and its active remote UDP peers.
- Measures baseline latency, jitter and packet loss for discovered peers.
- Keeps system-wide network configuration untouched.
- Makes reversible, process-scoped changes only when explicitly enabled.
- Clearly distinguishes measured improvements from estimates.

## Important limitations
A desktop client cannot guarantee lower Internet latency. A true alternate route requires a reachable relay network and a per-application tunnel implementation. This starter deliberately does not modify global DNS, routes, adapter settings, or TCP registry values, and does not claim that process priority changes network ping.

## Build
Requires Windows 10/11 and the .NET 8 SDK.

```powershell
dotnet build .\src\CS2PingOptimizer\CS2PingOptimizer.csproj
dotnet run --project .\src\CS2PingOptimizer\CS2PingOptimizer.csproj
```

Run elevated only if you later enable features that explicitly require administrator rights. Ping measurement itself does not require elevation.

## Roadmap
- [x] Windows desktop shell
- [ ] CS2 process and UDP peer discovery
- [ ] Repeated latency / jitter / loss measurement
- [ ] Before/after benchmark sessions
- [ ] Reversible process-only tuning
- [ ] Relay routing (requires separately deployed relay infrastructure)
