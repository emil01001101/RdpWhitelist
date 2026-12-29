# Development

## Build

You need 64-bit Windows and [Inno Setup](https://jrsoftware.org/isinfo.php) 6.3 or later. The C# compiler is part of Windows (.NET Framework 4), so the code must stay within **C# 5**: no `$""` strings, `?.`, `nameof` or `out var`.

```powershell
.\build.cmd
```

This creates `dist\RdpWhitelist.exe` and `dist\RdpWhitelist-Setup.exe`. `.\build.cmd noinstaller` skips the installer.

## Test

```powershell
.\test.cmd
```

Runs the unit tests. They need internet access and change nothing on the system.

```powershell
.\test.cmd live
```

Runs the live tests from an **elevated** prompt. They apply real filters to a temporary port, check that connections are allowed, dropped or left unanswered, and remove the filters. They never touch the RDP port.

GitHub Actions runs both on every push.

Automated tests cannot cover everything. Before a release, also check by hand:

- [ ] Upgrade over the previous version; the list is kept.
- [ ] Connect from an allowed address.
- [ ] Fail to connect from a blocked address, preferably on a computer with a third-party security suite.
- [ ] After a reboot, before signing in, a blocked address still gets no answer.
- [ ] After signing in, the shield is green.
- [ ] After uninstalling, no service and no filters remain.

## Release

1. Change the version in `src/Program.cs`. The installer reads it from the executable.
2. Update `CHANGELOG.md`.
3. Commit, then create and push a tag with the same version:

   ```powershell
   git tag v2.0.0
   ```

   ```powershell
   git push origin main v2.0.0
   ```

GitHub Actions builds, tests and publishes the release with the installer and its SHA-256 checksum. It stops if the tag and the version differ.

## Rules to keep

- **Fail closed.** An error must never widen access. Keep the previous filters instead.
- **Never claim protection that was not verified.** Show green only for a state the service has checked.
- **Do not change** `AppId` in `installer.iss`, the service name or the sublayer key in `WfpPortFilter.cs`. Upgrades depend on them.
- Do not return to Windows Firewall rules; see [Architecture](ARCHITECTURE.md#why-wfp-and-not-windows-firewall-rules).
- Keep the configuration in Program Files. A service running as LocalSystem must not trust files that ordinary users can change.
- Use documentation addresses (`203.0.113.0/24`, `2001:db8::/32`) in examples and tests, never real ones.

## Adding a country checkbox

Any country works as `Country:XX` without code changes. For a checkbox, add it to `countries` in `src/MainForm.cs` and to the list page in `installer.iss`.

## Ideas

- Sign the executable and the installer, to avoid the SmartScreen warning.
- Show blocked attempts (WFP net events).
- ARM64 build.
