import { HubConnectionBuilder, HubConnection, LogLevel } from '@microsoft/signalr'
import type { CleanMode, CommandVerb, Mission, RobotState, RoombaMap, RoomScore, Routine, RoutineInput, StartOptions, ZoneInput } from '../types'

async function postJson(url: string, body: unknown): Promise<void> {
  const res = await fetch(url, {
    method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body),
  })
  if (!res.ok) {
    let msg = `HTTP ${res.status}`
    try { const b = await res.json(); msg = b.detail ?? b.error ?? msg } catch { /* ignore */ }
    throw new Error(msg)
  }
}

/** Split a room into two along a cut line [x1,y1,x2,y2] in map metres. */
export const splitRoom = (roomId: string, splitPoints: number[]) =>
  postJson('/api/map/split', { roomId, splitPoints })

/** Spot clean around a point (x,y in map metres). */
export const spotClean = (x: number, y: number, mode: CleanMode) =>
  postJson('/api/spot', { x, y, mode })

/** Merge two or more rooms into one. */
export const mergeRooms = (roomIds: string[]) => postJson('/api/map/merge', { roomIds })

/** Replace the full set of keep-out / no-mop zones. Empty array clears them. */
export const saveZones = (zones: ZoneInput[]) => postJson('/api/map/zones', { zones })

/** Fetch per-room clean scores. */
export async function fetchScores(): Promise<RoomScore[]> {
  const res = await fetch('/api/scores')
  if (!res.ok) return []
  return res.json()
}

/** Fetch recent cleaning missions. */
export async function fetchHistory(): Promise<Mission[]> {
  const res = await fetch('/api/history')
  if (!res.ok) return []
  return res.json()
}

/** Fetch the persistent map (rooms + floor plan + dock) as GeoJSON. */
export async function fetchMap(): Promise<RoombaMap> {
  const res = await fetch('/api/map')
  if (!res.ok) return { available: false }
  return res.json()
}

/** Fetch cleaning routines. */
export async function fetchRoutines(): Promise<Routine[]> {
  const res = await fetch('/api/schedule')
  if (!res.ok) return []
  const body = await res.json()
  return body.available ? body.routines : []
}

async function writeRoutine(method: string, url: string, input?: RoutineInput): Promise<void> {
  const res = await fetch(url, {
    method,
    headers: input ? { 'Content-Type': 'application/json' } : {},
    body: input ? JSON.stringify(input) : undefined,
  })
  if (!res.ok) {
    let msg = `HTTP ${res.status}`
    try { const b = await res.json(); msg = b.detail ?? b.error ?? msg } catch { /* ignore */ }
    throw new Error(msg)
  }
}

/** Rename a room / set its type. */
export async function renameRoom(roomId: string, name: string, type: string): Promise<void> {
  const res = await fetch('/api/map/rename', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ roomId, name, type }),
  })
  if (!res.ok) {
    let msg = `HTTP ${res.status}`
    try { const b = await res.json(); msg = b.detail ?? b.error ?? msg } catch { /* ignore */ }
    throw new Error(msg)
  }
}

export const createRoutine = (i: RoutineInput) => writeRoutine('POST', '/api/schedule', i)
export const updateRoutine = (id: string, i: RoutineInput) => writeRoutine('PUT', `/api/schedule/${encodeURIComponent(id)}`, i)
export const deleteRoutine = (id: string) => writeRoutine('DELETE', `/api/schedule/${encodeURIComponent(id)}`)

/** Fetch the current aggregated robot state. */
export async function fetchState(): Promise<RobotState> {
  const res = await fetch('/api/state')
  if (!res.ok) throw new Error(`GET /api/state -> ${res.status}`)
  return res.json()
}

/** Send a fire-and-forget command verb. Throws with the server message on failure. */
export async function sendCommand(verb: CommandVerb): Promise<void> {
  const res = await fetch(`/api/commands/${verb}`, { method: 'POST' })
  if (!res.ok) {
    let msg = `HTTP ${res.status}`
    try {
      const body = await res.json()
      msg = body.detail ?? body.error ?? msg
    } catch { /* ignore */ }
    throw new Error(msg)
  }
}

/** Start a cleaning mission with an explicit mode (vac / vac+mop / mop). */
export async function startClean(opts: StartOptions): Promise<void> {
  const res = await fetch('/api/start', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(opts),
  })
  if (!res.ok) {
    let msg = `HTTP ${res.status}`
    try {
      const body = await res.json()
      msg = body.detail ?? body.error ?? msg
    } catch { /* ignore */ }
    throw new Error(msg)
  }
}

/** Ask the backend to pull a fresh shadow snapshot. */
export async function refresh(): Promise<void> {
  await fetch('/api/refresh', { method: 'POST' })
}

/** Change persistent robot preferences (suctionLevel 1/2/3, carpetBoost, childLock). */
export async function setSettings(body: { suctionLevel?: number; carpetBoost?: boolean; childLock?: boolean }): Promise<void> {
  const res = await fetch('/api/settings', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(body),
  })
  if (!res.ok) {
    let msg = `HTTP ${res.status}`
    try { const b = await res.json(); msg = b.detail ?? b.error ?? msg } catch { /* ignore */ }
    throw new Error(msg)
  }
}

/**
 * Open the SignalR connection and invoke `onState` on every pushed update.
 * `onLink` reports the live-link state (true=connected) so the UI doesn't show a stale
 * "Connected" after a drop. Retries forever with capped backoff. Returns the connection.
 */
export function connectLiveState(onState: (s: RobotState) => void, onLink?: (up: boolean) => void): HubConnection {
  const conn = new HubConnectionBuilder()
    .withUrl('/hub/roomba')
    .withAutomaticReconnect({
      // Never give up (default policy stops after ~30s, freezing the dashboard) and cap the
      // backoff at 10s so it reconnects promptly once the backend is back.
      nextRetryDelayInMilliseconds: ctx => Math.min(10_000, 1000 * 2 ** Math.min(ctx.previousRetryCount, 4)),
    })
    .configureLogging(LogLevel.Warning)
    .build()

  // Notice a dead/hung backend in ~15s (default 30s). A killed backend is caught even faster
  // by the socket close; this covers the silent/hung case. The server pings every 5s
  // (Program.cs), well within this window. Leave the client keepalive at its default so the
  // server (default 30s ClientTimeoutInterval) never drops a healthy client.
  conn.serverTimeoutInMilliseconds = 15_000

  conn.on('state', onState)
  conn.onreconnecting(() => onLink?.(false))
  conn.onreconnected(() => onLink?.(true))
  conn.onclose(() => onLink?.(false))
  conn.start().then(() => onLink?.(true)).catch((e) => { console.error('SignalR connect failed', e); onLink?.(false) })
  return conn
}
