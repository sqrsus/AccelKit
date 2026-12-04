# AccelKit

A desktop proxy tool that keeps **only** the network acceleration capability, derived from
[Watt Toolkit](https://github.com/BeyondDimension/SteamTools) by aggressive pruning and refactoring.

> This is not an official Watt Toolkit release and is not affiliated with the upstream team.
> See [NOTICE.md](./NOTICE.md) for the full list of changes.

## What it does

A local SNI-passthrough accelerator:

- Listens on port 443, parses the SNI from the TLS ClientHello, picks an upstream endpoint from the
  built-in ruleset, and forwards the byte stream **without terminating TLS** — no certificates involved
- Unmatched SNI falls through to a direct connection; matched SNI goes to the rule's IP or domain
- Optional **ClientHello fragmentation** per rule, to mitigate path blocking based on plaintext SNI matching
- Four proxy modes: Hosts / DNS interception / PAC / System proxy

## Differences from upstream

| Aspect | Watt Toolkit | AccelKit |
|---|---|---|
| HTTPS handling | Dynamic per-domain certificates, TLS interception | Passthrough, TLS untouched |
| Certificates | Root CA must be generated and installed | **Not required at all** |
| Ruleset | Fetched from a server API + local cache | Compiled into the assembly, read-only |
| Scope | Toolbox (accounts, games, scripts, plugin store…) | Network acceleration only |
| Telemetry | Visual Studio App Center | None |

## Layout

```
src/
├─ BD.WTTS.Client/                            Framework (settings, logging, platform services)
├─ BD.WTTS.Client.Avalonia/                   UI framework (controls, styles, converters)
├─ BD.WTTS.Client.Avalonia.App/               Entry point (outputs AccelKit)
├─ BD.WTTS.Client.Plugins.Accelerator/        Plugin: UI + ruleset + ProxyService
├─ BD.WTTS.Client.Plugins.Accelerator.ReverseProxy/
│                                             Privileged child process: Kestrel + SNI passthrough
│                                             (outputs AccelKit.Accelerator)
└─ BD.WTTS.UnitTest/                          Unit tests
docs/
└─ 网络加速改造开发文档.md                     Full refactor plan (Chinese): modules, build, ruleset
```

## Build

Requires .NET SDK 11.0.100 (see `global.json`) and Windows (only the Windows target is supported today).

```bash
# Submodules (once)
git submodule update --init --recursive ref/Common ref/WTTS.MicroServices.ClientSDK ref/dotnetCampus.Ipc ref/appcenter-sdk-dotnet

# Main app
dotnet build src/BD.WTTS.Client.Avalonia.App/BD.WTTS.Client.Avalonia.App.csproj -c Release

# Privileged child process
dotnet build src/BD.WTTS.Client.Plugins.Accelerator.ReverseProxy/BD.WTTS.Client.Plugins.Accelerator.ReverseProxy.csproj -c Release
```

Outputs: `AccelKit.exe` and `modules/Accelerator/AccelKit.Accelerator.exe`.

## Ruleset

Located at `src/BD.WTTS.Client.Plugins.Accelerator/Rulesets/accelerate-projects.json`, embedded as an
`EmbeddedResource`. Read-only at runtime; no network updates.

Each rule carries an availability flag:

| `passthroughStatus` | Meaning |
|---|---|
| `usable` | Works in passthrough mode; checked by default |
| `needs-mitm` | Requires TLS interception (removed); greyed out |
| `needs-server` | Requires a server-side relay; greyed out |
| `unreachable` | Upstream unreachable; greyed out |

`sniBlockMitigation: "client-hello-fragmentation"` enables ClientHello fragmentation for that rule.

See chapter 5 of [`docs/网络加速改造开发文档.md`](./docs/网络加速改造开发文档.md) for the maintenance workflow.

## License

[GPL-3.0](./LICENSE). Distributing binaries requires offering the corresponding source code and
retaining upstream copyright notices — see [NOTICE.md](./NOTICE.md).

## Disclaimer

For learning and network debugging only. Comply with the laws of your jurisdiction and the terms of
service of any network you use it on.
