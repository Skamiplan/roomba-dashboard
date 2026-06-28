import { defineStore } from 'pinia'
import { ref, computed } from 'vue'
import type { CommandVerb, Mission, RobotState, RoombaMap, RoomScore, Routine, RoutineInput, StartOptions, ZoneInput } from '../types'
import {
  connectLiveState, createRoutine, deleteRoutine, fetchHistory, fetchMap, fetchRoutines, fetchScores, fetchState,
  mergeRooms, refresh, renameRoom, saveZones, sendCommand, setSettings, splitRoom, spotClean, startClean, updateRoutine,
} from '../services/roomba'
import type { CleanMode } from '../types'

export const useRobotStore = defineStore('robot', () => {
  const state = ref<RobotState | null>(null)
  const map = ref<RoombaMap | null>(null)
  const routines = ref<Routine[]>([])
  const scores = ref<RoomScore[]>([])
  const history = ref<Mission[]>([])
  const loading = ref(true)
  const lastError = ref<string | null>(null)
  const pending = ref<CommandVerb | 'start' | null>(null)
  const linkUp = ref(true) // SignalR live link to the backend

  // Online only if the robot reports connected AND our live link is up — otherwise the
  // last-pushed state is stale and shouldn't read as "Connected".
  const online = computed(() => state.value?.connected === true && linkUp.value)

  async function init() {
    try {
      state.value = await fetchState()
    } catch (e) {
      lastError.value = (e as Error).message
    } finally {
      loading.value = false
    }
    fetchMap().then((m) => { map.value = m }).catch(() => {})
    fetchRoutines().then((r) => { routines.value = r }).catch(() => {})
    fetchScores().then((s) => { scores.value = s }).catch(() => {})
    fetchHistory().then((h) => { history.value = h }).catch(() => {})
    connectLiveState((s) => { state.value = s }, (up) => { linkUp.value = up })
  }

  async function send(verb: CommandVerb) {
    lastError.value = null
    pending.value = verb
    try {
      await sendCommand(verb)
      // Nudge a state refresh shortly after; live push will also arrive.
      setTimeout(() => refresh().catch(() => {}), 1500)
    } catch (e) {
      lastError.value = `"${verb}" failed: ${(e as Error).message}`
    } finally {
      setTimeout(() => { if (pending.value === verb) pending.value = null }, 600)
    }
  }

  async function start(opts: StartOptions) {
    lastError.value = null
    pending.value = 'start'
    try {
      await startClean(opts)
      setTimeout(() => refresh().catch(() => {}), 1500)
    } catch (e) {
      lastError.value = `Start failed: ${(e as Error).message}`
    } finally {
      setTimeout(() => { if (pending.value === 'start') pending.value = null }, 600)
    }
  }

  async function setSuction(level: number) {
    lastError.value = null
    const prev = state.value?.suctionLevel ?? null
    // Optimistic: reflect immediately; the robot echo will confirm/correct.
    if (state.value) state.value = { ...state.value, suctionLevel: level }
    try {
      await setSettings({ suctionLevel: level })
    } catch (e) {
      if (state.value && prev != null) state.value = { ...state.value, suctionLevel: prev }
      lastError.value = `Set suction failed: ${(e as Error).message}`
    }
  }

  async function editRoom(roomId: string, name: string, type: string) {
    lastError.value = null
    try {
      await renameRoom(roomId, name, type)
      map.value = await fetchMap() // reload to reflect the edit
    } catch (e) {
      lastError.value = `Rename failed: ${(e as Error).message}`
      throw e
    }
  }

  async function doSpotClean(payload: { x: number; y: number; mode: CleanMode }) {
    lastError.value = null
    pending.value = 'start'
    try {
      await spotClean(payload.x, payload.y, payload.mode)
      setTimeout(() => refresh().catch(() => {}), 1500)
    } catch (e) {
      lastError.value = `Spot clean failed: ${(e as Error).message}`
    } finally {
      setTimeout(() => { if (pending.value === 'start') pending.value = null }, 600)
    }
  }

  async function doSplitRoom(roomId: string, splitPoints: number[]) {
    lastError.value = null
    try {
      await splitRoom(roomId, splitPoints)
      map.value = await fetchMap()
    } catch (e) {
      lastError.value = `Split failed: ${(e as Error).message}`
      throw e
    }
  }

  async function doMergeRooms(roomIds: string[]) {
    lastError.value = null
    try {
      await mergeRooms(roomIds)
      map.value = await fetchMap()
    } catch (e) {
      lastError.value = `Merge failed: ${(e as Error).message}`
      throw e
    }
  }

  async function doSaveZones(zones: ZoneInput[]) {
    lastError.value = null
    try {
      await saveZones(zones)
      map.value = await fetchMap()
    } catch (e) {
      lastError.value = `Zones update failed: ${(e as Error).message}`
      throw e
    }
  }

  async function reloadRoutines() {
    routines.value = await fetchRoutines()
  }
  async function saveRoutine(input: RoutineInput, id?: string) {
    lastError.value = null
    try {
      if (id) await updateRoutine(id, input)
      else await createRoutine(input)
      await reloadRoutines()
    } catch (e) {
      lastError.value = `Save routine failed: ${(e as Error).message}`
      throw e
    }
  }
  async function removeRoutine(id: string) {
    lastError.value = null
    try {
      await deleteRoutine(id)
      await reloadRoutines()
    } catch (e) {
      lastError.value = `Delete routine failed: ${(e as Error).message}`
      throw e
    }
  }

  return {
    state, map, routines, scores, history, loading, lastError, pending, online,
    init, send, start, saveRoutine, removeRoutine, editRoom, setSuction,
    splitRoom: doSplitRoom, saveZones: doSaveZones, spotClean: doSpotClean, mergeRooms: doMergeRooms,
  }
})
