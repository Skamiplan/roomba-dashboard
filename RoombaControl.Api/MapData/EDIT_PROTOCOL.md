# iRobot Map-Edit Protocol (reverse-engineered 2026-06-27)

Captured from the official Roomba app (com.irobot.home.prime) via mitmproxy + frida
unpinning on an Android emulator. **All geometry edits are processed CLOUD-SIDE and
return 200 instantly — there is NO robot handshake and NO edit session.** Our earlier
"MQTT Edit request to robot timed out" errors were caused purely by sending the wrong
command name / params, which the cloud then tried to relay to the robot.

## Endpoint
```
POST {httpBaseAuth}/v1/p2maps/{pmap_id}/versions
Body: {"edit_cmd":{"command":"<cmd>","params":{...}},"response_type":"link"}
Auth: SigV4 (execute-api, us-east-1) with the /v2/login STS creds  ← same as our reads
Resp: 200 {"status":"success","p2mapv_id":"<new>","map_url":"<presigned .tgz>", ...}
```
All coordinates are in **map metres** (same frame as the GeoJSON, Y up).

## Commands (all verified 200)

### split_room — divide one room into two
```json
{"command":"split_room","params":{"room_id":"10","split_points":[x1,y1,x2,y2]}}
```
`split_points` = two points defining the cut LINE. Extend the line beyond the room
bounds so it fully bisects (the app sent points outside the map extent).

### merge_rooms — combine rooms (already implemented)
```json
{"command":"merge_rooms","params":{"room_ids":["10","11"]}}
```

### set_room_metadata — rename / set type (already implemented, cloud-side)
```json
{"command":"set_room_metadata","params":{"room_id":"10","room_metadata":{"name":"Kitchen","type":"kitchen"}}}
```

### set_virtual_wall — keep-out / no-mop zones (FULL REPLACE)
```json
{"command":"set_virtual_wall","params":{"virwall":[COUNT, zone1, zone2, ...]}}
```
- `virwall[0]` = number of zones following.
- Each zone = `["id", type, x1,y1, x2,y2, x3,y3, x4,y4]` (rectangle, 4 corners, no closing pt).
- `type`: **1 = KeepOutZone**, **6 = NoMopZone**.
- This is a FULL REPLACE — to add/remove a zone, send the COMPLETE current list.
  - Empty all zones: `{"virwall":[0]}`.

## Spot clean (point_clean) — NOT an edit; an MQTT command
Spot cleaning is a **point** clean, published over MQTT to `{irbtTopics}/things/{blid}/cmd`
(invisible to the HTTP proxy — captured by subscribing our own client to the cmd topic).
The app sends a single CENTER point, not a polygon:
```json
{"command":"point_clean",
 "geom":{"center":[x,y]},
 "initiator":"localApp",
 "p2map_id":"<pmap>","user_p2mapv_id":"<pmapv>",
 "params":{"heatedWater":0,"operatingMode":2,"routine_type":"SPOT_CLEAN"},
 "time":<unix>}
```
operatingMode 2=vac, 4=mop, 6=vac+mop. heatedWater 1 when mopping. Center in map metres.

## Reading current zones
Zones live in **policyZones.geojson** inside the version's geojson `.tgz` bundle:
```json
{"features":[
  {"id":"100","geometry":{"type":"Polygon","coordinates":[[[x,y]...]]},"properties":{"type":"KeepOutZone"}},
  {"id":"101",...,"properties":{"type":"NoMopZone"}}
]}
```
Map `properties.type` -> virwall type: KeepOutZone=1, NoMopZone=6.
Polygon ring is closed (first=last, 5 pts); virwall wants the 4 distinct corners.

## Bundle files (geojson .tgz)
manifest.json, metadata.json, rooms.geojson, borders.geojson, **policyZones.geojson**,
dockPose.geojson, floorPlan.geojson, furniture.geojson, floorTypes.geojson
