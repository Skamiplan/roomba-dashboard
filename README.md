# 🤖 roomba-dashboard

[![NuGet](https://img.shields.io/nuget/v/RoombaSharp.svg?label=RoombaSharp&color=004880&logo=nuget)](https://www.nuget.org/packages/RoombaSharp)
[![Docker image](https://img.shields.io/badge/ghcr.io-roomba--dashboard-2496ED?logo=docker&logoColor=white)](https://github.com/Skamiplan/roomba-dashboard/pkgs/container/roomba-dashboard)
[![Publish](https://github.com/Skamiplan/roomba-dashboard/actions/workflows/publish.yml/badge.svg)](https://github.com/Skamiplan/roomba-dashboard/actions/workflows/publish.yml)
[![.NET](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![Vue 3](https://img.shields.io/badge/Vue-3-42b883?logo=vuedotjs&logoColor=white)](https://vuejs.org/)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

A self-hosted web dashboard that **fully replaces the official iRobot app** for
newest-generation (2024+, "V4" / Matter-first) Roombas — with a live map, room & spot
cleaning, an interactive map editor, routines, and more. Built on **[RoombaSharp](RoombaSharp/)**,
a reusable .NET client for the V4 iRobot cloud protocol that the older libraries
(`dorita980`, `roombapy`) don't support.

> ⚠️ **Unofficial.** Not affiliated with or endorsed by iRobot. It drives *your own* robot
> with *your own* account via a reverse-engineered API, and could break on a firmware update.

## ✅ Tested devices

This has only been developed and verified against **one** robot:

| Model | SKU | Firmware | Cloud protocol |
|---|---|---|---|
| Roomba Combo Max 705 | `X185240` | `p25-705+9.3.6+I5.3.149` | V4 (`v011`, `p2maps`) |

It *should* work with other **2024+ "V4" / Matter-first** Roombas that speak the same cloud
protocol (the auth chain reports `svcDeplId: v011` and the robot exposes `p2maps`), but that
is **unverified** — behaviour, shadow fields, and map/zone formats may differ per model.
**Older (pre-2024, non-V4) Roombas are not supported** — use [`dorita980`](https://github.com/koalazak/dorita980)
or [`roombapy`](https://github.com/pschmitt/roombapy) for those.

If you run it against a different model, please [open an issue](https://github.com/Skamiplan/roomba-dashboard/issues)
reporting what worked (or didn't) so this list can grow.

---

## ✨ Features

- **🎮 Full control** — start, pause, resume, stop, dock, locate, empty bin
- **🧽 Cleaning modes** — vacuum / vac+mop / mop, with mop wetness (eco/normal/max)
- **🌀 Suction strength** — Eco / Standard / Max (persisted to the robot)
- **🗺️ Live map** — floor plan, rooms, walls, doors, dock, **live robot position + path trail**
- **📐 Room areas** — per-room & whole-home square footage, **ft² / m² toggle**
- **🚪 Per-room cleaning** — tap a room, pick a mode, go
- **📍 Spot clean** — tap any point; the robot drives there and cleans around it
- **✏️ Interactive map editor** — **split** & **merge** rooms, draw **keep-out** & **no-mop**
  zones, rename rooms / set types — all cloud-side, applied instantly
- **⏰ Routines** — full create / edit / delete of cleaning schedules
- **📊 Insights** — per-room clean scores + mission history (duration, area, outcome)
- **🔴 Live updates** — state pushed to the browser over SignalR
- **🐳 Self-hostable** — one Docker container, credentials stay on your machine

## 🧩 Two pieces

| | |
|---|---|
| **[`RoombaSharp/`](RoombaSharp/)** | Reusable .NET library for the V4 iRobot cloud protocol — auth, MQTT, commands, maps, zones, routines. **Published on NuGet.** Build your own thing on it. |
| **`RoombaControl.Api/` + `RoombaControl.Web/`** | The reference dashboard — ASP.NET Core 10 backend + Vue 3 / TypeScript frontend — that consumes the library. |

## 📦 Using the library

```bash
dotnet add package RoombaSharp
```

```csharp
using RoombaSharp.Auth;
using RoombaSharp.Config;
using RoombaSharp.Mqtt;

var settings = new RoombaSettings { Email = "you@example.com", Password = "…", CountryCode = "US" };
var auth = new IRobotCloudClient(new HttpClient(), settings, logger);

await using var client = new RoombaMqttClient(auth, logger);
client.StateChanged += s => { Console.WriteLine($"{s.Status} · {s.BatteryPct}%"); return Task.CompletedTask; };
await client.StartAsync(CancellationToken.None);   // connects, authenticates, subscribes to telemetry
await client.SendCommandAsync("start");
```

## 🚀 Run the dashboard

### Docker (recommended)

Pull the prebuilt multi-arch image (amd64 + arm64 — works on a PC, Raspberry Pi, or NAS):

```bash
docker run -d -p 5180:5180 \
  -e Roomba__Email="you@example.com" \
  -e Roomba__Password="your-irobot-password" \
  -e Roomba__CountryCode="US" \
  ghcr.io/skamiplan/roomba-dashboard:latest
```

…or build from source with compose:

```bash
cp .env.example .env          # add your iRobot email / password
docker compose up -d --build
```
Open **http://localhost:5180**. Credentials live in `.env` (gitignored) and never leave your
machine — there is **no hosted version** (iRobot has no third-party OAuth, so the only way to
authenticate is with your own account, which stays on your own box).

### Local dev (hot reload)

```bash
# backend
cd RoombaControl.Api && dotnet run --urls http://localhost:5180
# frontend (proxies /api + /hub to :5180)
cd RoombaControl.Web && npm install && npm run dev      # http://localhost:5173
```

Put credentials in user-secrets instead of `.env`:
```bash
cd RoombaControl.Api
dotnet user-secrets set "Roomba:Email"    "you@example.com"
dotnet user-secrets set "Roomba:Password" "your-irobot-password"
dotnet user-secrets set "Roomba:CountryCode" "US"
```
The household id (for routines) is **auto-detected** at login — no config needed.

> ⚠️ The dashboard has **no built-in authentication** — keep it on a trusted LAN. Front it with
> a reverse proxy + auth before exposing it to the internet.

## 🔌 How it works

The newest Roombas refuse local LAN connections, so this talks to them through iRobot's
**AWS IoT** cloud broker (which is also what makes live telemetry possible) — everything still
runs from your own machine:

```
Vue dashboard ──REST + SignalR──► ASP.NET Core API ──MQTT/TLS:443──► iRobot AWS IoT ──► Roomba
```

1. **Auth** — endpoint discovery → Gigya login → iRobot `/v2/login`, yielding the AWS IoT token,
   client id, AWS STS credentials, and your robot's BLID.
2. **MQTT** — connects to AWS IoT via the *custom authorizer* (token in the MQTT username, ALPN
   `mqtt`). Tokens last ~5 min, so it re-auths and reconnects every 4 minutes automatically.
3. **Telemetry** — subscribes to the **named device shadows** (`ro-currentstate`, `rw-settings`,
   …) for battery, mission phase, dock, bin, and settings; the `livemap` topic streams position.
4. **REST/maps** — the map, room geometry, clean scores, history, and routines come from iRobot's
   `/v1/*` API, SigV4-signed with the STS credentials from `/v2/login`.

## 🔍 Reverse-engineering notes

This protocol is undocumented; the details below were recovered by analysis + dynamic capture.

- **Auth chain:** discovery → Gigya `accounts.login` → `/v2/login` → AWS IoT custom-authorizer
  MQTT on port 443. The `/v2/login` response also returns AWS **STS credentials** that authorize
  the `/v1/*` REST API (the earlier "403 wall" was only the *legacy* `/v2/robot/*` endpoints).
- **Maps / rooms:** `GET /v1/p2maps/{id}/versions/{pv}/geojson` → presigned S3 `.tgz` with
  `rooms` / `floorPlan` / `policyZones` GeoJSON. Rooms ship two outlines — render the
  `simplifiedGeometry`, not the raw scan.
- **Map edits are cloud-side & instant** (no robot round-trip) — `POST /v1/p2maps/{id}/versions`
  with `{"edit_cmd":{"command":…}}`: `split_room`, `merge_rooms`, `set_room_metadata`,
  `set_virtual_wall` (zones; type `1`=keep-out, `6`=no-mop, full-replace).
- **Spot clean** is the MQTT command `point_clean` with `{geom:{center:[x,y]}}` — captured by
  subscribing to the robot's own `cmd` topic.
- **Per-room clean** is an MQTT `start` with `regions:[{region_id,type:"rid"}]` + `user_p2mapv_id`.
- See [`RoombaControl.Api/MapData/EDIT_PROTOCOL.md`](RoombaControl.Api/MapData/EDIT_PROTOCOL.md)
  for the full map-edit command reference.

## 🧱 Project layout

```
RoombaSharp/          .NET library — the V4 iRobot cloud client (NuGet: RoombaSharp)
RoombaControl.Api/    ASP.NET Core 10 — controllers, SignalR, hosted MQTT service; serves the SPA
RoombaControl.Web/    Vue 3 + Vite + TypeScript + Pinia dashboard
```

## 🙏 Prior art

Built on the shoulders of the community that mapped earlier Roomba protocols —
[`dorita980`](https://github.com/koalazak/dorita980), [`roombapy`](https://github.com/pschmitt/roombapy),
and the V4 cloud reverse-engineering references. RoombaSharp brings the V4 cloud path to .NET.

## 📄 License

[MIT](LICENSE) © Skamiplan
