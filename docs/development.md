# Development

[English](../README.md) · [简体中文](../README.zh-CN.md)

## Build

Use Windows PowerShell with Windows 11 and .NET Framework 4.8 or 4.8.1. Run these commands from the repository root. The script invokes the Windows .NET Framework compiler and uses no third-party runtime packages.

```powershell
.\build.ps1
.\build.ps1 -UiSmoke
```

The first command compiles the app and runs the unit tests. The optional second command also exercises first launch, saving, reopening, pausing and exiting on an interactive desktop. It uses a temporary file and a mock discovery function. The Windows shortcut test is restricted to a temporary directory.

The [Windows workflow](../.github/workflows/windows.yml) runs for pushes, pull requests and manual dispatch. It uses read-only repository permissions, runs the build and tests, then uploads the portable package as an artifact. Release publication remains manual. Keep the workflow in the repository root under `.github/workflows`.

For an optional end-to-end check, install Python 3.10+, aiohttp and OpenSSL on the test machine. Add the OpenSSL executable to PATH. No SteelSeries hardware or running GG instance is required.

```powershell
python tests/integration.py out/Test.exe --slow
```

The harness creates a short-lived self-signed certificate, a loopback HTTPS discovery service and mock HTTP and WebSocket endpoints. It tests burst handling, idle traffic, grouped readback, delayed routes, rediscovery on port changes and pause/resume. The slow flag also exercises a real 30-second fallback interval.

## Protocol

| Module | Responsibility |
| --- | --- |
| [Protocol.cs](../src/Protocol.cs) | Local discovery, HTTP, WebSocket and JSON types |
| [Rules.cs](../src/Rules.cs) | Matching, per-channel decisions, readback, settings persistence |
| [Follower.cs](../src/Follower.cs) | Serial worker, event merging, reconnects and optional timed checks |
| [Startup.cs](../src/Startup.cs) | Current-user shortcut creation and ownership checks |
| [App.cs](../src/App.cs) | Tray, settings, explicit inspection and system resume |
| [Language.cs](../src/Language.cs) | Display language |

1. Read `ggEncryptedAddress` from `%ProgramData%\SteelSeries\GG\coreProps.json`. Fetch `/subApps` and use `subApps.sonar.metadata.webServerAddress`. Only loopback endpoints are accepted. HTTP redirects and proxies are disabled. GG's self-signed certificate exception is scoped to local HTTPS requests.
2. Subscribe to `/sock`. Coalesce device, fallback and redirection events, checking roughly 400 ms after an initial notification and 1.7 seconds after the last one. In stable default operation there is no periodic device check. Loss of the connection triggers rediscovery with 1 to 30 seconds of backoff.
3. In Classic mode match `/classicRedirections` to render devices in `/audioDevices`. The Game key is `game`. Chat is often `chat` in routes and `chatRender` in presets. Ignore virtual and capture endpoints.
4. Load the catalog from `/configs` at initial sync and on a forced refresh. Match exact case-insensitive preset names per channel. Never assume a preset ID is shared between Game and Chat.
5. Read `/configs/selected`. Immediately before changing a preset, check that the mode and outputs are still current. The only GG write is `PUT /configs/{id}/select`.
6. After writing, wait 180 ms before reading both selections together. If the affected IDs do not match or the read fails, wait another 520 ms and read once more. No repeated writes on a mismatch. The current route stays latched to preserve manual edits. Use **Sync now** to retry explicitly.

An initial WebSocket handshake failure can leave HTTP working. In that case the UI offers manual sync or compatibility mode. A setting change, a forced sync, system resume or successful reconnection starts a new session.

## Release checks

- Check the assembly version, UI label, quick starts and changelog together.
- Test an upgrade with a copy of existing settings. Verify each combination of Game and Chat outputs.
- Check that disconnection, manual EQ changes and an unknown output do not cause repeated writes.
- Verify the hash of the executable against the checksum file in its own package. Rebuilds may produce different hashes.
- Keep local GG files, personal settings, logs and compiled test binaries out of the repository. For bug reports, provide OS and GG versions and redact personal device names and IDs.

This implementation targets an unofficial protocol. See the [event behavior notes](https://github.com/DataNext27/SteelSeries-NET-API/blob/b123fa837fd892b4c2846c02f43d292f2e6f7ed4/docs/ARCHITECTURE.md) and [route definitions](https://github.com/DataNext27/SteelSeries-NET-API/blob/b123fa837fd892b4c2846c02f43d292f2e6f7ed4/SteelSeriesAPI/Sonar/SonarRoutes.cs).
