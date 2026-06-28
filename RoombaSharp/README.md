# RoombaSharp

Unofficial .NET client for **newest-generation (2024+, "V4") iRobot Roomba** robots,
driving the iRobot cloud protocol (Gigya → `/v2/login` → AWS IoT MQTT custom authorizer)
that the mature libraries (`dorita980`, `roombapy`) don't support.

> ⚠️ Unofficial and not affiliated with iRobot. Uses a reverse-engineered API against
> your own account/robot. May break on a firmware update.

## What you get

- **Auth** — the full discovery → Gigya → `/v2/login` chain → a ready-to-use `RobotSession`
  (IoT token, AWS STS creds, MQTT endpoint, auto-discovered household id).
- **`RoombaMqttClient`** — connect to AWS IoT, live state (battery, phase, dock, bin, pose),
  and commands: start, pause, resume, stop, dock, find, **per-room** clean, **spot** clean,
  cleaning mode (vac/mop/vac+mop), suction strength.
- **`MapService`** — live map (rooms/floor-plan/zones GeoJSON), room areas, clean scores,
  mission history, and cloud-side map edits (split/merge rooms, keep-out & no-mop zones, rename).
- **`ScheduleService`** — read + full CRUD of cleaning routines.

## Quick start

```csharp
var settings = new RoombaSettings { Email = "you@example.com", Password = "…", CountryCode = "US" };
var auth = new IRobotCloudClient(new HttpClient(), settings, logger);
var session = await auth.LoginAsync();

await using var client = new RoombaMqttClient(auth, logger);
client.StateChanged += s => { Console.WriteLine($"{s.Status} {s.BatteryPct}%"); return Task.CompletedTask; };
await client.StartAsync(CancellationToken.None);
await client.SendCommandAsync("start");
```

The [roomba-dashboard](https://github.com/Skamiplan/roomba-dashboard) app (ASP.NET + Vue)
is the reference consumer of this library.
