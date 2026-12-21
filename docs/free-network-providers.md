# Free provider research and integration policy

Updated: 2026-12-21

## Recommended first integration: Windscribe Free (manual account/app setup)

Official Windows feature page: https://windscribe.com/features/windows

The vendor currently advertises a free tier (10 GB/month with confirmed email; 2 GB without), WireGuard and OpenVPN UDP, and split tunneling on Windows. It is the strongest candidate found for a user-controlled, per-application experiment. The app must not collect Windscribe credentials or automate login. The user installs and signs in to the official client, then explicitly configures CS2 in its split-tunneling include list. Verify the exact behavior against the installed client version before claiming isolation.

## Other providers

- Cloudflare WARP: https://developers.cloudflare.com/warp-client/warp-modes/
  Free consumer WARP tunnels device traffic in its traffic-and-DNS mode; DNS-only mode does not tunnel game packets. Do not offer it as a CS2-only route unless a separately verified process-scoped isolation mechanism exists.
- Proton VPN Free: https://protonvpn.com/support/proton-vpn-plans
  Free plan has unlimited data but limited server selection. Proton's Windows split tunneling is documented as a paid feature: https://protonvpn.com/support/protonvpn-split-tunneling. Not eligible for the app's strict per-game-only mode on the free tier.

## Public proxy feeds (discovery only; never auto-route CS2)

- Dahono public proxy feed: https://router.dahono.com/api/proxy/free?country=TR&protocol=socks5&format=txt&limit=100
- ProxyNests public feed: https://api.proxynests.net/public/proxies?protocol=socks5&limit=50
- FreeProxyDB API docs: https://freeproxydb.com/documentation/apiDocs

These feeds contain untrusted public endpoints. A SOCKS5 label alone does not prove UDP ASSOCIATE support, low latency, privacy, or availability. HTTP/HTTPS proxy endpoints are not game-route candidates. Public proxies must never receive game traffic automatically, and must not be described as VPNs. If a future diagnostic scanner is added, it must be opt-in, test connectivity only, show provenance and last-checked time, and never transmit game credentials or application payloads.

## Non-negotiable technical rule

CS2 uses UDP for gameplay. A useful route requires a UDP-capable tunnel and a process-scoped routing mechanism. Do not change the system default route, DNS, adapter configuration, global proxy, or TCP registry. Do not claim a lower in-game ping based on ICMP to a proxy or a generic website. Measure the actual game-server endpoint where possible and compare repeated before/after samples with jitter and loss.

## API integration status

There is no verified public consumer API from Windscribe, Cloudflare WARP, or Proton that grants this app permission to silently provision a free VPN session. Integrate with official installed clients through documented user-controlled setup, not credential scraping or reverse-engineered private APIs.
