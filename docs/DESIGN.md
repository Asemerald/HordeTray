# HordeTray design notes

## Goal

Know whether the builds are fine without keeping the Horde dashboard open: one icon next to the
clock, one click for details, one notification when something finishes or breaks.

**Not a goal:** starting, cancelling or editing jobs. HordeTray only ever sends `GET` requests.

## Approaches considered

| Approach | Why / why not |
| --- | --- |
| WinForms only | Smallest, but a polished, themed, animated panel is painful to build. |
| WinUI 3 | Native Windows 11 look, but no tray icon API and heavier to ship as one portable exe. |
| **WPF + WinForms `NotifyIcon`** | Good UI toolkit, built-in tray icon, zero third-party runtime dependency. **Chosen.** |

Epic's own `EpicGames.Horde` client library is covered by the Unreal Engine EULA, so it cannot be
redistributed here. HordeTray has its own small client that reads only the fields it needs.

## How it fits together

```
settings.json ─┐
token.dat ─────┤
               ▼
HordeClient ─► JobMonitor ─► MonitorSnapshot ─┬─► tray icon
 (GET JSON)    (poll, filter)                 ├─► panel
                                              └─► JobNotifier ─► Windows notification
```

- **HordeClient** is the only class that knows Horde URLs, headers and JSON.
- **JobSummary** turns a Horde job (batches, steps, retries) into one status and a list of step states.
- **JobMonitor** polls every few seconds while a job is active, slows down when idle, and backs off
  when the server is unreachable.
- **JobNotifier** compares two polls and decides what deserves a notification.
- **DemoHordeHandler** replaces the network layer in `--demo` mode, so the demo goes through the same
  parsing, monitoring and UI code as a real server.

## Decisions worth knowing

- **Polling, not push.** Epic's Horde client exposes no push channel for job updates.
- **Retries.** When a step is retried, only its latest attempt counts.
- **Long jobs.** A running job stays tracked by ID even after newer jobs push it out of the list.
- **The token is bound to one server.** Changing `serverUrl` never sends the old token to the new host.
- **Settings are strict.** A typo in `settings.json` is reported in the panel, and the last valid
  settings stay active.
