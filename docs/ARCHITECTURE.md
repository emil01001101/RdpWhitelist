# How it works

One executable plays three roles:

| Mode | Runs as | Role |
|---|---|---|
| `--service` | LocalSystem | Keeps the filters in line with the list and verifies them |
| `--tray` | The signed-in user, not elevated | Shows the state next to the clock |
| `--manage` | Administrator | Edits the list, enables or disables protection |

Without arguments it starts the tray icon and opens the management window. The installer uses `--export`, `--check`, `--install`, `--stop` and `--uninstall`.

## Source files

| File | Contents |
|---|---|
| `src/Program.cs` | Entry point, installation, shared files, version number |
| `src/Rules.cs` | Parsing and matching of list entries |
| `src/CountryData.cs` | Country network lists: download, validation, cache |
| `src/WfpPortFilter.cs` | The WFP filters (native API) |
| `src/WhitelistService.cs` | The service loop, DNS, breach detection, cleanup of 1.x rules |
| `src/TrayContext.cs` | Tray icon |
| `src/MainForm.cs` | Management window |

## Why WFP and not Windows Firewall rules

Versions 1.0 to 1.2 created Windows Firewall block rules. A security suite can register itself as the owner of the firewall. Windows then keeps the rules and reports them as enabled, but **does not enforce them**. With Kaspersky installed, a connection from a blocked country went straight through while the application showed green.

WFP is the layer beneath both. Filters placed there are enforced whichever firewall is in charge.

## The filters

All filters live in our own sublayer with the maximum weight. For IPv4 and IPv6 separately:

1. **Block** (weight 1) at `INBOUND_TRANSPORT`: protocol TCP or UDP, local port = RDP port. It clears the action right, so a permit from another product cannot undo it.
2. **No answer** at `INBOUND_TRANSPORT_DISCARD`, using the built-in silent-drop callout. Without it, TCP/IP replies "connection refused", which reveals the port.
3. **Permit** (weight 15) at `INBOUND_TRANSPORT`: the same port, remote address in the list. Up to 1000 networks per filter. Loopback is always included.

A permit only means that *we* do not object; other products can still block the connection.

Filters have fixed keys derived from the sublayer key, so they can be found, counted and replaced by any later version. Replacement happens in one transaction: either all new filters apply or the old ones stay.

## The service loop

Every 5 seconds the service:

1. Reads `whitelist.txt`, resolves DNS names (every 60 s) and refreshes country lists (every 7 days).
2. Reapplies the filters if the result, the RDP port or the number of existing filters has changed.
3. Looks in the RDP event log (`RdpCoreTS/Operational`, event 131) for connections from addresses that are not allowed. This is the independent check that would have exposed the 1.x problem. The warning stays until the list changes or the service restarts.
4. Writes `status.txt`.

The tray icon cannot query WFP without elevation, so it reads `status.txt`. It treats a report older than 150 seconds as a failure and alerts only after three failed checks in a row.

## What happens on failure

| Failure | Result |
|---|---|
| Service stopped or crashed | Filters stay; Windows restarts a crashed service |
| List missing or unreadable | Previous filters stay; status shows the error |
| Invalid line in the list | Ignored; never widens access |
| Country download fails | Last good list stays; without one, the country is blocked |
| Country list implausible (empty, huge, or less than half its previous size) | Rejected |
| DNS name cannot be resolved | Last known address stays; without one, it is blocked |
| RDP event log unavailable | Blocking continues; status mentions that monitoring is off |

## Files

Everything is in `C:\Program Files\RdpWhitelist`, which only administrators can change.

| File | Contents |
|---|---|
| `whitelist.txt` | One entry per line, with an optional `# note` |
| `country-XX.txt` | Cached country networks |
| `status.txt` | Time (UTC ticks), `OK` or `ERROR`, description |
| `service.log`, `service.log.old` | Log, rotated at 1 MB |
