# RDP Whitelist

A small Windows service that lets Remote Desktop answer **only** the addresses you approve. Everyone else gets no reply at all, as if the port did not exist.

- **Whitelist** of IP addresses, networks, DNS names and the local network.
- **Countries**: optionally allow every address registered in Spain, Romania or any other country.
- **Works alongside security suites.** It filters in the Windows Filtering Platform (WFP), so it keeps working when a product such as Kaspersky takes over Windows Firewall.
- **Stays on** when the service is stopped. The filters are persistent and are designed to survive reboots.
- **Checks itself**: if an address that should be blocked reaches RDP anyway, the tray icon turns red and names it.
- **Tray icon**: green shield when protected, red when something needs attention.

## Requirements

64-bit (x64) Windows 10 or 11 with Remote Desktop enabled. No other software is needed.

## Install

1. Download `RdpWhitelist-Setup.exe` from [Releases](https://github.com/emil01001101/RdpWhitelist/releases).
2. Run it **at the computer itself**, not through RDP, and approve the administrator prompt. The file is not digitally signed, so Windows may show a warning.
3. On the **Allowed addresses** page, enter who may connect. Protection starts when the installer finishes.
4. **Test it**: connect from an allowed address, then from one that should be blocked (for example through a VPN in another country).

To upgrade, run a newer installer. Your list is kept.

> **Do not lock yourself out.** The default list contains only the local network. Add your remote address or country before you rely on remote access.

## Use

Double-click the shield next to the clock, or open **RDP Whitelist** from the Start menu. Windows 11 may hide the icon behind the **^** arrow; drag it to the taskbar to keep it visible.

| Entry | Allows |
|---|---|
| `203.0.113.7` | One address (IPv4 or IPv6) |
| `203.0.113.0/24` | A network; the widest accepted prefix is `/8` |
| `home.example.org` | The current address of a DNS name, checked every minute |
| `LocalSubnet` | Every network this computer is directly connected to |
| `Country:ES` | Every address registered in a country (two-letter code) |

Spain and Romania have their own checkboxes. An address is allowed if **any** entry matches it. An empty list blocks RDP from everywhere except the computer itself.

**Disable protection** and uninstalling both remove the filters, which makes RDP reachable from any address again.

## Limits

- This reduces who can reach the sign-in screen. It does not replace a strong password, Windows updates or, better still, a VPN.
- Country filtering is broad: anyone with an address in that country, including through a VPN, can reach the sign-in screen. The country is where the network is registered, which is not always where the user is.
- `LocalSubnet` also covers public Wi-Fi and VPN networks the computer joins. Remove it on a laptop that travels.
- Only the RDP port is filtered, for TCP and UDP. TeamViewer, AnyDesk and similar tools are not affected.
- Connections relayed through another machine (RD Gateway, a tunnel) appear to come from that machine.

## Privacy

There is no telemetry. If you use country entries, the service downloads the country's network list weekly from [RIPEstat](https://stat.ripe.net), or from [ipdeny.com](https://www.ipdeny.com) if that fails. It sends only the country code, never the addresses of clients.

## Documentation

- [Troubleshooting](docs/TROUBLESHOOTING.md)
- [How it works](docs/ARCHITECTURE.md)
- [Building, testing and releasing](docs/DEVELOPMENT.md)
- [Changelog](CHANGELOG.md)

## License

[MIT](LICENSE)
