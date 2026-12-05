# LoupixDeck.Plugin.LPlugBridge

Runs plugins made for the Loupedeck software (`.lplug4` files) on LoupixDeck, on Windows, Linux
and macOS. Their actions show up in the LoupixDeck command menu like any other command.

> [!WARNING]
> **Highly experimental.** LPlugBridge runs third-party Loupedeck plugins in a compatibility layer.
> Many plugins will not work, or will only work in part. Expect crashes, missing features and
> changes between releases. Do not rely on it for anything important.

## Use

1. Install LPlugBridge from the LoupixDeck Plugin Store.
2. Open its settings page, press **Install**, and choose a `.lplug4` file.
3. Pick the plugin's actions from the command menu, under the plugin's name.

The settings page shows each installed Loupedeck plugin in its own card, with its state. From there
you can restart or remove it, and log in to an account the plugin needs. LoupixDeck before SDK 1.39
shows a path field instead of the file dialog, and all buttons in one card.

Supported features: press actions, dial actions with reset, live button text and images, folders,
and account logins. An action the plugin draws no image for shows the icon its package ships
(`actionicons`, `actionsymbols`) above its text; SVG icons need LoupixDeck with SDK 1.39. Keyboard shortcuts, text and scrolling that a plugin sends go through
LoupixDeck's own input (SDK 1.39).

## What runs where

Each Loupedeck plugin runs in a process of its own, the *plugin host*. The bridge starts the host,
talks to it over a local WebSocket, and restarts it when it crashes. When LoupixDeck exits, every
host stops too.

| Plugin built for | Windows | Linux | macOS |
|---|---|---|---|
| .NET 8 or later | bundled host | bundled host | bundled host |
| .NET Framework | bundled host (.NET Framework 4.8, part of Windows) | Mono (`mono-complete`) | Mono (`brew install mono`) |
| Node.js | `node` | `node` | `node` |

The settings page tells you when Mono or Node.js is missing.

Loupedeck plugins are written for Windows and macOS. On Linux and macOS the bridge adjusts them
when it installs them:

- Calls that open a web page or a file the Windows way (`cmd /c start`, `explorer`) use
  `xdg-open` on Linux and `open` on macOS.
- `WindowsInput` and `AudioSwitcher` are replaced with stand-ins that work there.

A plugin that relies on other Windows-only parts, such as WinForms, the registry or COM, still
runs only on Windows.

Installed plugins live in `<LoupixDeck config>/lplugbridge/packages/`. A plugin update keeps
them.

## Build

```bash
dotnet build -c Release                 # plugin plus the host for this machine
dotnet build -c Release -r linux-arm64  # plugin plus the host for another runtime
dotnet test tests/LoupixDeck.Plugin.LPlugBridge.Tests
```

A Release build puts the hosts into `host/` of the output:

- `host/net`: the .NET 10 host. It is self-contained, so LoupixDeck users need no .NET runtime.
- `host/net48`: the .NET Framework 4.8 host. Windows builds only.
- `host/mono`: the same .NET Framework build, run with Mono. Linux and macOS builds only.

Pass `-p:BundleHost=false` to leave the hosts out.

Building needs the LoupixDeck Plugin SDK 1.39, which is restored from nuget.org.

## Try it locally

```bash
loupix install          # packs the plugin and copies it into the LoupixDeck plugins folder
```

Restart LoupixDeck afterwards. `loupix install --debug` targets the plugins folder of a Debug build.

## Release

For a store release, bump `version` in `plugin.json`. Then publish a GitHub release tagged
`v<version>`. The workflow in `.github/workflows/release.yml` builds one package per runtime
(Windows, Linux and macOS, each on x64 and arm64) and attaches the files.

## License

`host/` is a separate program under GPL-3.0, written by ascendedent
(<https://github.com/ascendedent/loupedeckapp>). See `host/LICENSE` and `host/NOTICE`. The bridge
only starts the host as its own process and talks to it over a WebSocket.
