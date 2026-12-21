# Third-party notices

## sing-box

- Project: https://github.com/SagerNet/sing-box
- Version used by the Windows client: 1.14.10
- License: GPL-3.0
- Official Windows x64 archive: https://github.com/SagerNet/sing-box/releases/download/v1.14.10/sing-box-1.14.10-windows-amd64.zip
- SHA-256: `d7511909646e200c4e37ca518755d9c111d890eb41db7314e88c92c5f8005a77`

The application downloads this archive directly from the official upstream GitHub release on first connection and verifies the pinned SHA-256 before extraction. The binary is not committed to this repository.

## Wintun

The official sing-box Windows build embeds the Wintun userspace driver implementation from WireGuard's Wintun project. Wintun is used by sing-box to create the Windows TUN adapter. See https://www.wintun.net/ and https://git.zx2c4.com/wintun/ for upstream project information and license terms.

## User responsibility

Public VPN nodes are not operated or audited by this project. Connecting to a node sends traffic to its operator. Use only endpoints you trust and comply with the relevant upstream licenses and service terms.
