# HordeTray

**Your Unreal [Horde](https://dev.epicgames.com/documentation/en-us/unreal-engine/horde-in-unreal-engine) builds, live, next to the Windows clock.**

One icon tells you if the builds are fine. One click shows what is running, step by step. When something breaks, Windows tells you.

![HordeTray following three builds: one fails, two succeed](docs/images/demo.gif)

*Rendered from the real UI with the built-in demo data.*

## What it does

- **Follows your jobs live**, with one segment per build step, so you see how far a job is and where it broke.
- **Notifies you** when a job succeeds, ends with warnings, or fails. A failure is announced as soon as a step breaks.
- **Follows only what you choose**: streams, job names, templates, people.
- **Opens the job in Horde** when you click it.
- **Stays light on the server**: checks every 5 seconds while a job is active, every 30 seconds otherwise, and slows down when the server is unreachable.
- **Adapts to Windows** light and dark mode.

| Light | Dark |
| --- | --- |
| ![Panel in light mode](docs/images/panel-light.png) | ![Panel in dark mode](docs/images/panel-dark.png) |

### The icon

| | Meaning |
| --- | --- |
| <img src="docs/images/icon-running.png" width="24" alt="Progress ring with a green center"> | Jobs are running. The ring is their progress, the center is the state of the latest results. |
| <img src="docs/images/icon-running-broken.png" width="24" alt="Progress ring with a red center"> | Jobs are running, and something is broken. |
| <img src="docs/images/icon-good.png" width="24" alt="Green disc with a check"> | The latest run of every job succeeded. |
| <img src="docs/images/icon-warnings.png" width="24" alt="Orange disc with an exclamation mark"> | The latest run of a job has warnings. |
| <img src="docs/images/icon-broken.png" width="24" alt="Red disc with a cross"> | The latest run of a job failed. |
| <img src="docs/images/icon-offline.png" width="24" alt="Crossed grey ring"> | Not connected. |

Windows 11 hides new icons at first: open the `^` menu next to the clock and drag HordeTray onto the taskbar.

## Get started

1. Download **[HordeTray-Setup.exe](https://github.com/Asemerald/HordeTray/releases/latest/download/HordeTray-Setup.exe)** and run it. It installs for your account only, so it needs no administrator rights and no .NET.
2. Choose **Open settings file** in the tray menu.
3. Fill in `serverUrl` and `streams`, and save. Your jobs appear right away.

For 64-bit Windows 10 and 11. To update, run the new installer. Uninstalling also removes your access token, and keeps `settings.json`.

**Prefer no installer?** Each [release](https://github.com/Asemerald/HordeTray/releases/latest) also has a portable `HordeTray.exe`.

**Just want a look?** Start the portable exe in demo mode. It needs no Horde server and no network:

```powershell
./HordeTray.exe --demo
```

The files are not code-signed, so Windows SmartScreen may show a warning the first time. Every release has a `SHA256SUMS.txt` to compare with `Get-FileHash`.

## Settings

HordeTray opens a commented `settings.json` from the tray menu (**Open settings file**). Changes apply as soon as you save.

```json
{
  "serverUrl": "https://horde.example.com",
  "streams": ["game-main", "game-release"],
  "jobs": ["Nightly*", "*Cook*"],
  "excludeJobs": ["*Test*"],
  "startedBy": [],
  "notifyOn": ["warnings", "failure"]
}
```

| Setting | Meaning | Default |
| --- | --- | --- |
| `serverUrl` | Address of your Horde server | |
| `streams` | Stream IDs to follow, as in the dashboard address: `/stream/<id>` | |
| `jobs` | Job names or template IDs to follow. `*` and `?` are wildcards | every job |
| `excludeJobs` | Jobs to ignore. Wins over `jobs` | none |
| `startedBy` | Only jobs started by these people (name, login or email) | everybody |
| `notifyOn` | `success`, `warnings`, `failure` | all three |
| `maxJobsPerStream` | Jobs listed per stream, 1 to 50 | `10` |
| `activePollSeconds` | Seconds between checks while a job is active | `5` |
| `idlePollSeconds` | Seconds between checks otherwise | `30` |

The file lives in `%APPDATA%\HordeTray`. Use `HordeTray.exe --config <path>` to keep it somewhere else.

If your server requires a sign-in, choose **Set access token…** in the tray menu. HordeTray sends it as a `Bearer` token. Browser sign-in (OIDC) is not supported.

## Security

- **Read-only.** HordeTray only sends `GET` requests. It cannot start, change or cancel a job.
- **The token is encrypted** for your Windows account (DPAPI), kept out of `settings.json`, and never logged.
- **The token is tied to one server.** Changing `serverUrl` never sends it to the new address, and redirects are not followed.
- **HTTPS certificates are always checked.** With a plain `http://` server, HordeTray warns you before you save a token.
- **Nothing else leaves your computer.** No telemetry, no update check, no third-party runtime package.

See [SECURITY.md](SECURITY.md) to report a problem.

## Compatibility

Written against the job format of Horde in Unreal Engine 5.7. It is used with a real Horde server, and its automated tests run against a simulated one. If it misbehaves with yours, please open an issue with the message shown in the panel.

## Development

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). Pushing a tag such as `v1.2.3` builds and publishes a release; changes are listed in [CHANGELOG.md](CHANGELOG.md).

```powershell
./installer/build-release.ps1            # build the installer and the portable exe (needs Inno Setup 6.6+)
dotnet test                              # unit tests and tests over real local HTTP
dotnet run --project tools/DocsRenderer  # regenerate the images of this page
```

[docs/DESIGN.md](docs/DESIGN.md) explains how the pieces fit together and why.

## License

[MIT](LICENSE). HordeTray is an independent project, not affiliated with or endorsed by Epic Games. Unreal Engine is a trademark of Epic Games, Inc. This repository contains no Epic Games code.
