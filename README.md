# Echo IPC transparency build

I do not support plugins like Echo. Echo collects information about other players and sends it to a service where it can become persistent and searchable. Systems like this can be used for unwanted monitoring and stalking.

This repository is an inspection build. It exposes Echo's existing IPC surface so users and researchers can inspect what the plugin observes, queues, signs, and transmits. Releasing an inspection interface is not an endorsement of the collection itself.

## Repository layout

- `compiled/` contains the loadable Dalamud plugin binaries and manifest.
- `decompiled/` contains the source tree used to build the plugin, including the Echo core, wire contracts, plugin UI, and transparency tests.

## Installing the compiled plugin for Dalamud

Dalamud loads the files inside a plugin folder, not the `compiled/` folder itself. Create a folder named `Echo` inside your Dalamud development-plugin directory, then copy every file from `compiled/` into it:

```text
<Dalamud development-plugin directory>/Echo/
├── Echo.json
├── Echo.dll
├── Echo.deps.json
├── Echo.Core.dll
├── Echo.Wire.dll
└── System.Security.Cryptography.ProtectedData.dll
```

The `.pdb` files are optional debugging symbols and may remain beside the DLLs. Keep `Echo.json` beside `Echo.dll`; it is the Dalamud manifest and declares API level 15. On the Mac Dalamud setup used for this build, the target is:

```text
/Users/june/Library/Application Support/XIV on Mac/devPlugins/Echo/
```

After copying the files, reload Dalamud or restart the game, then enable Echo from the plugin installer/development-plugin list. Do not point Dalamud at `decompiled/`; that directory is source code for VS Code and .NET builds.

## What the IPC bridge exposes

The bridge keeps Echo's five existing channels:

- `Echo.Transparency.v1.GetCapabilities`
- `Echo.Transparency.v1.GetSnapshot`
- `Echo.Transparency.v1.GetEvents`
- `Echo.Transparency.v1.Event`
- `Echo.Transparency.v1.OpenUi`

They provide read-only capabilities, current state, retained events, live events, and a way to open Echo's local Transparency tab. They do not upload sightings, change settings, enable expanded diagnostics, or reveal API keys, HMAC secrets, session tokens, authorization headers, claim codes, or verification codes.

## Restricted and expanded diagnostics

Restricted mode is the default. It hides exact character identity, positions, payload bodies, sightings, and signing traces while keeping operational status visible.

Expanded diagnostics is a local, session-only audit mode. After confirmation in Echo's UI, subscribed plugins may receive exact non-secret game and operational data, and those plugins may save what they receive. Expanded mode resets after reload. Permanently redacted credentials and short-lived codes remain redacted in both modes.

## Verification and provenance

Verification connects an uploader to a character identity. It does not prove that the client was unmodified, that every field came from a real in-game observation, or that every sighting is true. A signature identifies the submitting installation, not the factual truth of its payload.

## Building

Open `decompiled/Echo.slnx` in VS Code or another .NET-capable editor. Build from the `decompiled` directory with:

The plugin project references Dalamud assemblies through the `DALAMUD_HOOKS` MSBuild property. Copy `decompiled/Directory.Build.props.example` to an untracked `decompiled/Directory.Build.props` and set that property to your local Dalamud Hooks version before building.

```bash
dotnet test Echo.slnx -c Release
dotnet build Echo.slnx -c Release --warnaserror
```

The compiled artifacts in `compiled/` are the files intended for local Dalamud testing. Do not commit local configuration, logs, credentials, or generated `bin/` and `obj/` directories.

## Responsible use

Use this repository to audit and understand the plugin. Do not use it to track, harass, identify, or expose other players. Review the laws, platform rules, and game rules that apply to your use.

This repository does not include production credentials or authorize access to EchoVault data.
