<script setup lang="ts">
import { computed, ref } from 'vue'
import type { CleanMode, CommandVerb, GeoCollection, GeoFeature, RobotState, RoombaMap, StartOptions, ZoneInput } from '../types'
import { formatArea } from '../composables/useUnits'

const props = defineProps<{
  map: RoombaMap
  state: RobotState | null
  online: boolean
  pending: CommandVerb | 'start' | null
}>()

// Live pose (from the livemap stream) is already in the map's metre frame.
const POSE_SCALE = 1
const emit = defineEmits<{
  (e: 'clean', opts: StartOptions): void
  (e: 'rename', payload: { roomId: string; name: string; type: string }): void
  (e: 'split', payload: { roomId: string; splitPoints: number[] }): void
  (e: 'saveZones', zones: ZoneInput[]): void
  (e: 'spot', payload: { x: number; y: number; mode: CleanMode }): void
  (e: 'merge', roomIds: string[]): void
}>()

const svgRef = ref<SVGSVGElement | null>(null)

const ROOM_TYPES: { v: string; label: string }[] = [
  { v: 'unknown', label: 'Unspecified' }, { v: 'living_room', label: 'Living Room' },
  { v: 'bedroom', label: 'Bedroom' }, { v: 'kitchen', label: 'Kitchen' },
  { v: 'bathroom', label: 'Bathroom' }, { v: 'dining_room', label: 'Dining Room' },
  { v: 'office', label: 'Office' }, { v: 'hallway', label: 'Hallway' },
  { v: 'closet', label: 'Closet' }, { v: 'den', label: 'Den' },
  { v: 'family_room', label: 'Family Room' }, { v: 'laundry_room', label: 'Laundry Room' },
]

const PAD = 0.5 // metres of padding around the plan
const ROOM_COLORS: Record<string, string> = {
  bedroom: '#3b82f6', kitchen: '#10b981', bathroom: '#a855f7',
  living_room: '#f59e0b', dining_room: '#ec4899', hallway: '#64748b',
  office: '#14b8a6', closet: '#a3a3a3', den: '#8b5cf6',
  family_room: '#eab308', laundry_room: '#06b6d4',
}
// Distinct fallback palette for rooms with no/unknown type, assigned by order so
// neighbours never share a colour (e.g. a freshly-split room vs its parent).
const PALETTE = ['#f97316', '#22c55e', '#3b82f6', '#e11d48', '#a855f7', '#0ea5e9', '#84cc16', '#f59e0b']

// Robot reports camelCase ("livingRoom"); our keys are snake_case.
function normType(t: string): string {
  return t.replace(/([a-z])([A-Z])/g, '$1_$2').toLowerCase()
}

interface Room { id: string; name: string; type: string; color: string; d: string; cx: number; cy: number; sqft: number | null; m2: number | null }

function ringsToPath(coords: number[][][]): string {
  // Polygon: array of rings; flip Y so "up" is up in SVG.
  return coords.map(ring =>
    'M' + ring.map(p => `${p[0]},${-p[1]}`).join(' L') + 'Z').join(' ')
}
function linesToPath(coords: number[][][]): string {
  return coords.map(line =>
    'M' + line.map(p => `${p[0]},${-p[1]}`).join(' L')).join(' ')
}
function centroid(ring: number[][]): [number, number] {
  const xs = ring.map(p => p[0]); const ys = ring.map(p => p[1])
  return [xs.reduce((a, b) => a + b, 0) / xs.length, ys.reduce((a, b) => a + b, 0) / ys.length]
}

// The app renders the cleaned-up "simplifiedGeometry"; the raw geometry is a noisy
// hundreds-of-points scan outline. Prefer simplified so our map matches the app.
function renderRings(f: GeoFeature): number[][][] {
  const sg = (f.properties as Record<string, unknown>).simplifiedGeometry as { coordinates?: number[][][] } | undefined
  return (sg?.coordinates as number[][][] | undefined) ?? (f.geometry.coordinates as number[][][])
}

const rooms = computed<Room[]>(() => {
  const fc = props.map.rooms as GeoCollection | undefined
  if (!fc) return []
  return fc.features.map((f: GeoFeature, i: number) => {
    const coords = renderRings(f)
    const [cx, cy] = centroid(coords[0])
    const p = f.properties as Record<string, unknown>
    const type = ((p.type as { value?: string })?.value) ?? 'unknown'
    const known = ROOM_COLORS[normType(type)]
    const color = known ?? PALETTE[i % PALETTE.length]
    return {
      id: String(p.id ?? i),
      name: String(p.name ?? `Room ${i + 1}`),
      type,
      color,
      d: ringsToPath(coords), // all rings (holes carve out neighbouring rooms)

      cx, cy: -cy,
      sqft: typeof p.areaSqft === 'number' ? p.areaSqft : null,
      m2: typeof p.areaM2 === 'number' ? p.areaM2 : null,
    }
  })
})

const walls = computed(() => {
  const fc = props.map.floorPlan as GeoCollection | undefined
  if (!fc) return [] as { kind: string; d: string }[]
  return fc.features.map((f: GeoFeature) => ({
    kind: String((f.properties as Record<string, unknown>).type ?? 'interior'),
    d: linesToPath(f.geometry.coordinates as number[][][]),
  }))
})

const dock = computed(() => {
  const fc = props.map.dock as GeoCollection | undefined
  const pt = fc?.features?.[0]?.geometry?.coordinates as number[] | undefined
  return pt ? { x: pt[0], y: -pt[1] } : null
})

const viewBox = computed(() => {
  const pts: number[][] = []
  const fc = props.map.rooms as GeoCollection | undefined
  fc?.features.forEach(f => renderRings(f).forEach(r => pts.push(...r)))
  if (!pts.length) return '0 0 10 10'
  const xs = pts.map(p => p[0]); const ys = pts.map(p => -p[1])
  const minX = Math.min(...xs) - PAD, maxX = Math.max(...xs) + PAD
  const minY = Math.min(...ys) - PAD, maxY = Math.max(...ys) + PAD
  return `${minX} ${minY} ${maxX - minX} ${maxY - minY}`
})

// Breadcrumb trail of where the robot has cleaned this run (map metres, Y flipped).
const trail = computed(() => {
  const p = props.state?.path
  if (!p || p.length < 2) return ''
  return 'M' + p.map((pt) => `${pt[0]},${-pt[1]}`).join(' L')
})

// Robot marker: live pose while moving, otherwise parked on the dock when docked.
const robot = computed(() => {
  const s = props.state
  if (s?.hasPose && s.poseX != null && s.poseY != null) {
    return { x: s.poseX * POSE_SCALE, y: -(s.poseY * POSE_SCALE), live: true }
  }
  if (s?.docked && dock.value) return { x: dock.value.x, y: dock.value.y, live: false }
  return null
})

function wallColor(k: string) { return k === 'exterior' ? '#cbd5e1' : k === 'door' ? '#f59e0b' : '#3a4452' }
function wallWidth(k: string) { return k === 'exterior' ? 2.5 : k === 'door' ? 3 : 1 }

// --- selection + clean controls ---
const selected = ref<string | null>(null)
const mode = ref<CleanMode>('vac')
const wetness = ref(2)
const includesMop = computed(() => mode.value === 'mop' || mode.value === 'vacmop')
const selectedRoom = computed(() => rooms.value.find(r => r.id === selected.value) ?? null)

function pick(id: string) { selected.value = selected.value === id ? null : id; renaming.value = false }

// --- rename / room type ---
const renaming = ref(false)
const editName = ref('')
const editType = ref('unknown')
function startRename() {
  if (!selectedRoom.value) return
  editName.value = selectedRoom.value.name
  editType.value = normType(selectedRoom.value.type) || 'unknown' // robot reports camelCase; options are snake_case
  renaming.value = true
}
function saveRename() {
  if (!selectedRoom.value || !editName.value.trim()) return
  emit('rename', { roomId: selectedRoom.value.id, name: editName.value.trim(), type: editType.value })
  renaming.value = false
}

function cleanSelected() {
  if (!selectedRoom.value || !props.map.pmapId) return
  emit('clean', { mode: mode.value, wetness: wetness.value, pmapId: props.map.pmapId, regions: [selectedRoom.value.id] })
}

// --- spot clean (point_clean): tap a point, robot cleans around it ---
const spotMode = ref(false)
const spotPoint = ref<[number, number] | null>(null)
function toggleSpot() {
  spotMode.value = !spotMode.value
  spotPoint.value = null
  selected.value = null
  renaming.value = false
}
const spotMarker = computed(() => spotPoint.value ? { x: spotPoint.value[0], y: -spotPoint.value[1] } : null)
function confirmSpot() {
  if (!spotPoint.value) return
  emit('spot', { x: spotPoint.value[0], y: spotPoint.value[1], mode: mode.value })
  spotMode.value = false
  spotPoint.value = null
}

// ===================== MAP EDITOR =====================
interface Zone { id: string; kind: 'keepout' | 'nomop'; d: string; corners: number[] }

const zones = computed<Zone[]>(() => {
  const fc = props.map.zones as GeoCollection | undefined
  if (!fc) return []
  return fc.features.map((f: GeoFeature, i: number) => {
    const ring = (f.geometry.coordinates as number[][][])[0]
    const p = f.properties as Record<string, unknown>
    const kind = String(p.type) === 'NoMopZone' ? 'nomop' : 'keepout'
    // 4 distinct corners (drop the closing point if present)
    const pts = ring.length >= 5 ? ring.slice(0, 4) : ring
    return {
      id: String(f.id ?? p.id ?? i),
      kind,
      d: 'M' + ring.map(pt => `${pt[0]},${-pt[1]}`).join(' L') + 'Z',
      corners: pts.flatMap(pt => [pt[0], pt[1]]),
    }
  })
})

// Convert the current zones to the API shape (full-replace baseline).
function zonesToInput(list: Zone[]): ZoneInput[] {
  return list.map(z => ({ id: z.id, type: z.kind === 'nomop' ? 6 : 1, corners: z.corners }))
}

// --- editor mode & tools ---
type Tool = 'split' | 'keepout' | 'nomop' | 'merge' | null
const editMode = ref(false)
const tool = ref<Tool>(null)
const points = ref<[number, number][]>([]) // clicked points (map metres) for split/zone draw
const mergeSel = ref<string[]>([]) // room ids selected for merge
const selectedZone = ref<string | null>(null)
const busy = ref(false)

// Point-based tools capture map taps; merge selects whole rooms instead.
const pointTool = computed(() => tool.value === 'split' || tool.value === 'keepout' || tool.value === 'nomop')

function toggleEdit() {
  editMode.value = !editMode.value
  resetTool()
  selected.value = null
  renaming.value = false
}
function pickTool(t: Tool) {
  tool.value = tool.value === t ? null : t
  points.value = []
  mergeSel.value = []
  selectedZone.value = null
}
function resetTool() { tool.value = null; points.value = []; mergeSel.value = [] }

function onRoomClick(id: string) {
  if (editMode.value && tool.value === 'merge') {
    mergeSel.value = mergeSel.value.includes(id)
      ? mergeSel.value.filter(x => x !== id)
      : [...mergeSel.value, id]
    return
  }
  if (!capturing.value) pick(id)
}
function confirmMerge() {
  if (mergeSel.value.length < 2 || busy.value) return
  emit('merge', [...mergeSel.value])
  resetTool()
}

// Pointer (client) coords -> map metres (undo the Y flip used for rendering).
function evtToMap(e: PointerEvent | MouseEvent): [number, number] | null {
  const svg = svgRef.value
  if (!svg) return null
  const pt = svg.createSVGPoint()
  pt.x = e.clientX; pt.y = e.clientY
  const ctm = svg.getScreenCTM()
  if (!ctm) return null
  const u = pt.matrixTransform(ctm.inverse())
  return [u.x, -u.y]
}

function pointInRing(x: number, y: number, ring: number[][]): boolean {
  let inside = false
  for (let i = 0, j = ring.length - 1; i < ring.length; j = i++) {
    const xi = ring[i][0], yi = ring[i][1], xj = ring[j][0], yj = ring[j][1]
    if (((yi > y) !== (yj > y)) && (x < ((xj - xi) * (y - yi)) / (yj - yi) + xi)) inside = !inside
  }
  return inside
}

function roomAt(x: number, y: number): string | null {
  const fc = props.map.rooms as GeoCollection | undefined
  if (!fc) return null
  const feats = fc.features
  for (let i = 0; i < feats.length; i++) {
    const ring = renderRings(feats[i])[0]   // hit-test the same (simplified) outline we render
    // Fall back to the index exactly like the `rooms` computed, so ids always agree.
    if (pointInRing(x, y, ring)) return String((feats[i].properties as Record<string, unknown>).id ?? i)
  }
  return null
}

const capturing = computed(() => (editMode.value && pointTool.value) || spotMode.value)

function onStageClick(e: MouseEvent) {
  if (spotMode.value) {
    const sp = evtToMap(e)
    if (sp) spotPoint.value = sp
    return
  }
  if (!editMode.value || !pointTool.value) return
  const p = evtToMap(e)
  if (!p) return
  points.value = [...points.value, p]
  if (points.value.length > 2) points.value = [points.value[points.value.length - 1]]
}

// Live preview geometry (in SVG coords, Y flipped)
const previewLine = computed(() => {
  if (tool.value !== 'split' || points.value.length < 2) return ''
  const [a, b] = points.value
  return `M${a[0]},${-a[1]} L${b[0]},${-b[1]}`
})
const previewRect = computed(() => {
  if ((tool.value !== 'keepout' && tool.value !== 'nomop') || points.value.length < 2) return null
  const [a, b] = points.value
  const x = Math.min(a[0], b[0])
  return { x, y: -(Math.max(a[1], b[1])), w: Math.abs(b[0] - a[0]), h: Math.abs(b[1] - a[1]) }
})
const previewPts = computed(() => points.value.map(p => ({ x: p[0], y: -p[1] })))

const canConfirm = computed(() => {
  if (points.value.length !== 2 || busy.value) return false
  const [a, b] = points.value
  // Reject a degenerate gesture: a real cut line for split, a box with area for zones.
  return tool.value === 'split'
    ? Math.hypot(b[0] - a[0], b[1] - a[1]) >= 0.3
    : Math.abs(b[0] - a[0]) >= 0.3 && Math.abs(b[1] - a[1]) >= 0.3
})
const toolHint = computed(() => {
  if (!tool.value) return 'Pick a tool, then tap two points on the map.'
  if (tool.value === 'split') return 'Tap two points across the room to draw the dividing line.'
  return 'Tap two opposite corners to draw the zone box.'
})

async function confirmEdit() {
  if (points.value.length !== 2) return
  const [a, b] = points.value
  busy.value = true
  try {
    if (tool.value === 'split') {
      const mid: [number, number] = [(a[0] + b[0]) / 2, (a[1] + b[1]) / 2]
      const roomId = roomAt(mid[0], mid[1])
      if (!roomId) { alert('Draw the line across a room.'); resetTool(); return }
      // Extend the line well past the room so it fully bisects.
      const dx = b[0] - a[0], dy = b[1] - a[1]
      const len = Math.hypot(dx, dy) || 1
      const ext = 20 / len
      const p1 = [a[0] - dx * ext, a[1] - dy * ext]
      const p2 = [b[0] + dx * ext, b[1] + dy * ext]
      emit('split', { roomId, splitPoints: [p1[0], p1[1], p2[0], p2[1]] })
    } else {
      const x1 = Math.min(a[0], b[0]), x2 = Math.max(a[0], b[0])
      const y1 = Math.min(a[1], b[1]), y2 = Math.max(a[1], b[1])
      const corners = [x1, y1, x2, y1, x2, y2, x1, y2]
      const type = tool.value === 'nomop' ? 6 : 1
      const next: ZoneInput[] = [...zonesToInput(zones.value), { type, corners }]
      emit('saveZones', next)
    }
    resetTool()
  } finally {
    busy.value = false
  }
}

function deleteZone(id: string) {
  if (busy.value) return
  const next = zonesToInput(zones.value.filter(z => z.id !== id))
  selectedZone.value = null
  emit('saveZones', next)
}
function zoneFill(kind: string) { return kind === 'nomop' ? '#38bdf8' : '#ef4444' }
</script>

<template>
  <section class="map-card" v-if="map.available">
    <div class="head">
      <h2>{{ map.mapName ?? 'Map' }}</h2>
      <span class="tag" :class="{ live: map.source === 'live' }">{{ map.source === 'live' ? '● live' : 'snapshot' }}</span>
      <span v-if="map.areaSqft" class="area-total">{{ formatArea(map.areaSqft, map.areaM2) }}</span>
      <button class="edit-toggle" :class="{ on: editMode }" :disabled="!online" @click="toggleEdit">
        {{ editMode ? '✕ Done' : '✎ Edit map' }}
      </button>
    </div>

    <div class="stage">
      <svg ref="svgRef" :viewBox="viewBox" preserveAspectRatio="xMidYMid meet"
        class="plan" :class="{ editing: capturing }" @click="onStageClick">
        <!-- rooms -->
        <path
          v-for="r in rooms" :key="r.id" :d="r.d" fill-rule="evenodd"
          :fill="r.color"
          :fill-opacity="selected === r.id || mergeSel.includes(r.id) ? 0.6 : 0.32"
          :stroke="mergeSel.includes(r.id) ? '#fbbf24' : r.color"
          :stroke-width="selected === r.id || mergeSel.includes(r.id) ? 3 : 2"
          vector-effect="non-scaling-stroke" class="room"
          :style="{ pointerEvents: capturing ? 'none' : 'auto' }"
          @click="!capturing && onRoomClick(r.id)"
        />
        <!-- walls / doors -->
        <path
          v-for="(w, i) in walls" :key="'w' + i" :d="w.d" fill="none"
          :stroke="wallColor(w.kind)" :stroke-width="wallWidth(w.kind)"
          vector-effect="non-scaling-stroke" stroke-linecap="round"
        />
        <!-- room labels -->
        <g v-for="r in rooms" :key="'t' + r.id">
          <text :x="r.cx" :y="r.cy" class="label" text-anchor="middle">{{ r.name }}</text>
          <text v-if="r.sqft" :x="r.cx" :y="r.cy + 0.55" class="sublabel" text-anchor="middle">{{ formatArea(r.sqft, r.m2) }}</text>
        </g>
        <!-- keep-out / no-mop zones -->
        <path
          v-for="z in zones" :key="z.id" :d="z.d" fill-rule="evenodd"
          :fill="zoneFill(z.kind)" :fill-opacity="selectedZone === z.id ? 0.45 : 0.22"
          :stroke="zoneFill(z.kind)" :stroke-width="selectedZone === z.id ? 2 : 1.2"
          stroke-dasharray="0.3 0.2" vector-effect="non-scaling-stroke" class="zone"
          :style="{ pointerEvents: editMode && !tool ? 'auto' : 'none' }"
          @click.stop="editMode && (selectedZone = selectedZone === z.id ? null : z.id)"
        />
        <!-- cleaned path trail -->
        <path v-if="trail" :d="trail" fill="none" stroke="#2dd4bf" stroke-width="1.5"
          stroke-opacity="0.5" stroke-linecap="round" stroke-linejoin="round"
          vector-effect="non-scaling-stroke" />

        <!-- edit previews -->
        <path v-if="previewLine" :d="previewLine" fill="none" stroke="#fbbf24"
          stroke-width="2" stroke-dasharray="0.4 0.25" vector-effect="non-scaling-stroke" stroke-linecap="round" />
        <rect v-if="previewRect" :x="previewRect.x" :y="previewRect.y" :width="previewRect.w" :height="previewRect.h"
          :fill="tool === 'nomop' ? '#38bdf8' : '#ef4444'" fill-opacity="0.25"
          :stroke="tool === 'nomop' ? '#38bdf8' : '#ef4444'" stroke-width="1.5" vector-effect="non-scaling-stroke" />
        <circle v-for="(p, i) in previewPts" :key="'pp' + i" :cx="p.x" :cy="p.y" r="0.18"
          fill="#fbbf24" stroke="#0e1116" stroke-width="0.04" />
        <!-- spot-clean target -->
        <g v-if="spotMarker">
          <circle :cx="spotMarker.x" :cy="spotMarker.y" r="0.6" fill="#2dd4bf" fill-opacity="0.18" class="bot-halo" />
          <circle :cx="spotMarker.x" :cy="spotMarker.y" r="0.22" fill="none" stroke="#2dd4bf" stroke-width="0.08" />
          <circle :cx="spotMarker.x" :cy="spotMarker.y" r="0.06" fill="#2dd4bf" />
        </g>
        <!-- dock -->
        <circle v-if="dock" :cx="dock.x" :cy="dock.y" r="0.16"
          fill="none" stroke="#2dd4bf" stroke-width="0.05" />
        <!-- robot (live pose, or parked on dock) -->
        <g v-if="robot">
          <circle :cx="robot.x" :cy="robot.y" r="0.55" fill="#2dd4bf" fill-opacity="0.18" class="bot-halo" />
          <circle :cx="robot.x" :cy="robot.y" r="0.26" fill="#2dd4bf" stroke="#0e1116" stroke-width="0.05" />
        </g>
      </svg>
      <div class="legend">
        <span class="dot bot"></span>{{ robot?.live ? 'Roomba (live)' : robot ? 'Roomba (docked)' : '' }}
      </div>
    </div>

    <!-- ===== EDIT MODE: toolbar ===== -->
    <div v-if="editMode" class="editor">
      <div class="legend-zones">
        <span class="zchip keepout">Keep-out</span>
        <span class="zchip nomop">No-mop</span>
      </div>
      <div class="tools">
        <button class="tool-btn" :class="{ active: tool === 'split' }" @click="pickTool('split')">✂ Split room</button>
        <button class="tool-btn" :class="{ active: tool === 'keepout' }" @click="pickTool('keepout')">⛔ Keep-out zone</button>
        <button class="tool-btn" :class="{ active: tool === 'nomop' }" @click="pickTool('nomop')">💧 No-mop zone</button>
        <button class="tool-btn" :class="{ active: tool === 'merge' }" @click="pickTool('merge')">⛶ Merge rooms</button>
      </div>

      <div v-if="tool === 'merge'" class="tool-active">
        <div class="hint">Tap two or more rooms to combine them. <span class="cnt">({{ mergeSel.length }} selected)</span></div>
        <div class="rename-actions">
          <button class="rn-cancel" @click="resetTool">Cancel</button>
          <button class="rn-save" :disabled="mergeSel.length < 2 || busy" @click="confirmMerge">Merge {{ mergeSel.length }} rooms</button>
        </div>
      </div>

      <div v-if="pointTool" class="tool-active">
        <div class="hint">{{ toolHint }} <span class="cnt">({{ points.length }}/2)</span></div>
        <div class="rename-actions">
          <button class="rn-cancel" @click="resetTool">Cancel</button>
          <button class="rn-save" :disabled="!canConfirm" @click="confirmEdit">
            {{ tool === 'split' ? 'Split' : 'Add zone' }}
          </button>
        </div>
      </div>

      <div v-else-if="selectedZone" class="tool-active">
        <div class="hint">Selected a {{ zones.find(z => z.id === selectedZone)?.kind === 'nomop' ? 'no-mop' : 'keep-out' }} zone.</div>
        <div class="rename-actions">
          <button class="rn-cancel" @click="selectedZone = null">Deselect</button>
          <button class="rn-del" :disabled="busy" @click="deleteZone(selectedZone)">Delete zone</button>
        </div>
      </div>

      <div v-else-if="!tool" class="hint">Pick a tool above, or tap an existing zone to remove it. Edits apply instantly (no robot needed).</div>
    </div>

    <!-- clean-a-room controls -->
    <div v-else class="room-actions">
      <!-- spot clean -->
      <template v-if="spotMode">
        <div class="hint">{{ spotPoint ? 'Tap again to move the spot, or clean it.' : 'Tap a spot on the map — Escobar cleans around that point.' }}</div>
        <div class="seg">
          <button v-for="m in (['vac','vacmop','mop'] as CleanMode[])" :key="m"
            class="seg-btn" :class="{ active: mode === m }" @click="mode = m">
            {{ m === 'vac' ? 'Vac' : m === 'vacmop' ? 'Vac+Mop' : 'Mop' }}
          </button>
        </div>
        <div class="rename-actions">
          <button class="rn-cancel" @click="toggleSpot">Cancel</button>
          <button class="rn-save" :disabled="!online || !spotPoint || pending !== null" @click="confirmSpot">📍 Clean this spot</button>
        </div>
      </template>

      <template v-else>
      <div v-if="!selectedRoom" class="spot-row">
        <span class="hint">Tap a room to clean it, or</span>
        <button class="spot-btn" :disabled="!online" @click="toggleSpot">📍 Spot clean</button>
      </div>
      <template v-else>
        <div class="sel-row">
          <div class="sel">Clean <b :style="{ color: selectedRoom.color }">{{ selectedRoom.name }}</b><span v-if="selectedRoom.sqft" class="sel-area">{{ formatArea(selectedRoom.sqft, selectedRoom.m2) }}</span></div>
          <button v-if="!renaming" class="rename-btn" @click="startRename">✎ Rename</button>
        </div>

        <div v-if="renaming" class="rename-form">
          <input v-model="editName" type="text" maxlength="40" placeholder="Room name" />
          <select v-model="editType">
            <option v-for="t in ROOM_TYPES" :key="t.v" :value="t.v">{{ t.label }}</option>
          </select>
          <div class="rename-actions">
            <button class="rn-cancel" @click="renaming = false">Cancel</button>
            <button class="rn-save" :disabled="!online || !editName.trim()" @click="saveRename">Save</button>
          </div>
        </div>
        <div class="seg">
          <button v-for="m in (['vac','vacmop','mop'] as CleanMode[])" :key="m"
            class="seg-btn" :class="{ active: mode === m }" @click="mode = m">
            {{ m === 'vac' ? 'Vac' : m === 'vacmop' ? 'Vac+Mop' : 'Mop' }}
          </button>
        </div>
        <div v-if="includesMop" class="seg wet">
          <button v-for="w in [1,2,3]" :key="w" class="seg-btn" :class="{ active: wetness === w }" @click="wetness = w">
            {{ ['Eco','Normal','Max'][w-1] }}
          </button>
        </div>
        <button class="go" :disabled="!online || !map.pmapId || pending !== null" @click="cleanSelected">
          ▶ Clean {{ selectedRoom.name }}
        </button>
      </template>
      </template>
    </div>
  </section>
</template>

<style scoped>
.map-card { background: var(--bg-elev); border: 1px solid var(--border); border-radius: 18px; padding: 18px; margin-top: 16px; }
.head { display: flex; align-items: center; gap: 10px; margin-bottom: 12px; }
h2 { font-size: 16px; margin: 0; font-weight: 650; }
.tag { font-size: 11px; color: var(--text-dim); border: 1px solid var(--border); border-radius: 999px; padding: 2px 8px; }
.tag.live { color: var(--ok); border-color: var(--ok); }
.area-total { margin-left: auto; font-size: 12.5px; color: var(--text-dim); font-weight: 600; }
.sel-area { margin-left: 8px; font-size: 12.5px; color: var(--text-dim); font-weight: 600; }
.edit-toggle { margin-left: 8px; background: var(--bg-elev2); border: 1px solid var(--border); color: var(--text); border-radius: 999px; padding: 6px 12px; font-size: 12.5px; font-weight: 600; cursor: pointer; }
.edit-toggle.on { background: var(--accent-dim); border-color: var(--accent); color: #eafffb; }
.edit-toggle:disabled { opacity: .5; cursor: not-allowed; }
.area-total + .edit-toggle { margin-left: 8px; }
.head .area-total { margin-left: auto; }
.stage { background: var(--bg); border: 1px solid var(--border); border-radius: 12px; padding: 8px; }
.plan { width: 100%; height: auto; max-height: 60vh; display: block; }
.bot-halo { animation: pulse 2s ease-in-out infinite; transform-box: fill-box; transform-origin: center; }
@keyframes pulse { 0%,100% { opacity: .15; } 50% { opacity: .4; } }
.legend { display: flex; align-items: center; gap: 6px; margin-top: 8px; font-size: 12px; color: var(--text-dim); }
.legend .dot { width: 9px; height: 9px; border-radius: 50%; }
.legend .dot.bot { background: var(--accent); }
.room { cursor: pointer; transition: fill-opacity .15s; }
.room:hover { fill-opacity: 0.45; }
.zone { cursor: pointer; }
.plan.editing { cursor: crosshair; }

/* editor toolbar */
.editor { margin-top: 14px; display: flex; flex-direction: column; gap: 10px; }
.legend-zones { display: flex; gap: 8px; }
.zchip { font-size: 11.5px; font-weight: 600; padding: 3px 9px; border-radius: 999px; border: 1px solid; }
.zchip.keepout { color: #ef4444; border-color: #ef4444; }
.zchip.nomop { color: #38bdf8; border-color: #38bdf8; }
.tools { display: flex; flex-wrap: wrap; gap: 8px; }
.tool-btn { flex: 1; min-width: 120px; background: var(--bg-elev2); border: 1px solid var(--border); color: var(--text); border-radius: 12px; padding: 11px 10px; font-size: 13px; font-weight: 600; cursor: pointer; }
.tool-btn.active { background: var(--accent-dim); border-color: var(--accent); color: #eafffb; }
.tool-active { display: flex; flex-direction: column; gap: 10px; background: var(--bg); border: 1px solid var(--border); border-radius: 12px; padding: 12px; }
.cnt { color: var(--accent); font-weight: 700; }
.rn-del { background: rgba(239,68,68,.15); border: 1px solid var(--danger); color: #fecaca; border-radius: 9px; padding: 9px 16px; font-weight: 700; cursor: pointer; }
.rn-del:disabled { opacity: .5; }
.label { fill: #e6edf3; font: 600 0.55px system-ui; paint-order: stroke; stroke: #0e1116; stroke-width: 0.06px; }
.sublabel { fill: #9aa7b4; font: 500 0.4px system-ui; paint-order: stroke; stroke: #0e1116; stroke-width: 0.05px; }

.room-actions { margin-top: 14px; display: flex; flex-direction: column; gap: 10px; }
.sel-row { display: flex; align-items: center; justify-content: space-between; gap: 10px; }
.rename-btn { background: var(--bg-elev2); border: 1px solid var(--border); color: var(--text); border-radius: 999px; padding: 6px 12px; font-size: 12.5px; font-weight: 600; }
.rename-form { display: flex; flex-direction: column; gap: 8px; background: var(--bg); border: 1px solid var(--border); border-radius: 12px; padding: 12px; }
.rename-form input, .rename-form select { background: var(--bg-elev); border: 1px solid var(--border); border-radius: 9px; padding: 10px; color: var(--text); font-size: 14px; }
.rename-actions { display: flex; gap: 8px; justify-content: flex-end; }
.rn-cancel { background: var(--bg-elev2); color: var(--text); border-radius: 9px; padding: 9px 14px; font-weight: 600; }
.rn-save { background: var(--accent-dim); border: 1px solid var(--accent); color: #eafffb; border-radius: 9px; padding: 9px 16px; font-weight: 700; }
.rn-save:disabled { opacity: .5; }
.hint { color: var(--text-dim); font-size: 13px; text-align: center; padding: 6px; }
.spot-row { display: flex; align-items: center; justify-content: center; gap: 10px; flex-wrap: wrap; }
.spot-row .hint { padding: 0; }
.spot-btn { background: var(--bg-elev2); border: 1px solid var(--border); color: var(--text); border-radius: 999px; padding: 8px 14px; font-size: 13px; font-weight: 600; cursor: pointer; }
.spot-btn:disabled { opacity: .5; cursor: not-allowed; }
.sel { font-size: 15px; }
.seg { display: inline-flex; gap: 4px; background: var(--bg); border: 1px solid var(--border); border-radius: 12px; padding: 4px; width: fit-content; }
.seg.wet { opacity: .95; }
.seg-btn { background: transparent; color: var(--text-dim); padding: 8px 12px; border-radius: 9px; font-size: 13px; font-weight: 600; }
.seg-btn.active { background: var(--bg-elev2); color: var(--text); }
.go { background: var(--accent-dim); border: 1px solid var(--accent); color: #eafffb; padding: 13px; border-radius: 12px; font-size: 15px; font-weight: 700; }
.go:disabled { opacity: .45; cursor: not-allowed; }
</style>
