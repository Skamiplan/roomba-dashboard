// Mirrors RoombaControl.Api/Models/RobotState.cs (serialized camelCase).
export interface RobotState {
  name: string | null
  model: string | null
  firmware: string | null
  hasData: boolean
  connected: boolean
  batteryPct: number | null
  status: string
  phase: string | null
  phaseLabel: string | null
  cycle: string | null
  cycleLabel: string | null
  errorCode: number
  errorLabel: string | null
  binPresent: boolean
  tankPresent: boolean
  detectedPad: string | null
  dockKnown: boolean
  docked: boolean
  poseX: number | null
  poseY: number | null
  poseTheta: number | null
  hasPose: boolean
  path: number[][] | null
  hasMap: boolean
  mapCount: number
  runtimeMinutes: number | null
  areaSqFt: number | null
  suctionLevel: number | null
  volume: number | null
  childLock: boolean | null
  carpetBoost: boolean | null
  padWetness: number | null
  updatedAtUnix: number
}

export type CommandVerb =
  | 'pause' | 'stop' | 'resume' | 'dock' | 'find' | 'evac' | 'reset' | 'train'

export type CleanMode = 'vac' | 'vacmop' | 'mop'

export interface StartOptions {
  mode: CleanMode
  wetness: number // 1=eco, 2=normal, 3=max (only used when mode includes mop)
  pmapId?: string
  regions?: string[] // region/room ids; omit for whole-house
}

// --- routines (schedules) ---
export interface Routine {
  scheduleId: string
  name: string
  enabled: boolean
  frequency: string
  hour: number
  minute: number
  days: number[] // 0=Sun … 6=Sat
  mode: string
  roomCount: number
  roomIds: string[]
}

export interface Mission {
  missionId: string
  startTime: number
  durationMin: number | null
  runMin: number | null
  sqft: number | null
  mode: string
  command: string
  done: string
  initiator: string
}

export interface RoomScore {
  regionId: string
  cleanScore: number | null
  highTraffic: string | null
}

export interface RoutineInput {
  name: string
  enabled: boolean
  hour: number
  minute: number
  days: number[]
  mode: CleanMode
  roomIds: string[]
}

// --- map (GeoJSON) ---
export interface GeoFeature {
  type: 'Feature'
  id?: string | number
  geometry: { type: string; coordinates: unknown }
  properties: Record<string, unknown>
}
export interface GeoCollection {
  type: 'FeatureCollection'
  features: GeoFeature[]
}
export interface RoombaMap {
  available: boolean
  mapName?: string
  pmapId?: string
  source?: string
  areaM2?: number
  areaSqft?: number
  rooms?: GeoCollection
  floorPlan?: GeoCollection
  dock?: GeoCollection
  floorTypes?: GeoCollection
  zones?: GeoCollection
}

/** A keep-out (type 1) or no-mop (type 6) zone for set_virtual_wall. */
export interface ZoneInput {
  id?: string
  type: 1 | 6
  corners: number[] // [x1,y1,x2,y2,x3,y3,x4,y4] in map metres
}
