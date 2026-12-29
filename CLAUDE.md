# RDP Whitelist: notes for maintainers and AI assistants

Windows service + tray icon + management window in one C# 5 executable. It limits RDP to approved addresses with WFP filters.

- Read `docs/ARCHITECTURE.md` before changing behavior and "Rules to keep" in `docs/DEVELOPMENT.md` before changing anything.
- Build: `build.cmd`. Unit tests: `test.cmd`. Live tests: `test.cmd live` (elevated; safe, uses a temporary port).
- The code is compiled by the .NET Framework 4 compiler: C# 5 syntax only, warnings are errors.
- Existing filters or rules do not prove that traffic is blocked. Verify with real connections.
- This repository is public: no real IP addresses, user names or machine details in code, tests, docs or commits.
