# Changelog

## 2.0.0 - 2026-12-29

First public release.

- The interface, installer, log and documentation are in English.
- Status and list files are replaced atomically, so the tray icon never reads a partial file.
- The tray icon alerts only after three failed checks in a row.
- Reading the log in the management window no longer makes the service lose log lines.
- A country list that shrinks to less than half is rejected, so a truncated download cannot lock users out.
- An unavailable RDP event log no longer counts as a protection failure.
- A breach warning is no longer cleared by unrelated network changes.
- The default list contains only the local network.
- Added unit tests, live blocking tests and automated builds.

## 1.3.0

- **Fixed: nothing was blocked when a security suite had taken over Windows Firewall.** Blocking moved from firewall rules to WFP filters.
- Blocked addresses receive no answer instead of "connection refused".
- Added detection of blocked addresses that reach RDP anyway.

## 1.2.0

- Added country filtering.

## 1.1.0

- Added the tray icon.

## 1.0.0

- First version, based on Windows Firewall rules.
