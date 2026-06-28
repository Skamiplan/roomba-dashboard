<script setup lang="ts">
import { computed, onMounted } from 'vue'
import { storeToRefs } from 'pinia'
import { useRobotStore } from './stores/robot'
import StatusPanel from './components/StatusPanel.vue'
import ControlBar from './components/ControlBar.vue'
import MapView from './components/MapView.vue'
import RoutinesPanel from './components/RoutinesPanel.vue'
import ScoresPanel from './components/ScoresPanel.vue'
import HistoryPanel from './components/HistoryPanel.vue'
import { units, setUnits } from './composables/useUnits'

const store = useRobotStore()
const { state, map, routines, scores, history, loading, lastError, pending, online } = storeToRefs(store)

// Room list (id + name) from the map, for the routine editor.
const rooms = computed(() =>
  (map.value?.rooms?.features ?? []).map((f) => ({
    id: String((f.properties as Record<string, unknown>).id ?? ''),
    name: String((f.properties as Record<string, unknown>).name ?? 'Room'),
  })).filter((r) => r.id),
)

onMounted(() => store.init())
</script>

<template>
  <header class="topbar">
    <div class="brand">
      <span class="dot" :class="{ on: online }"></span>
      <span>Roomba Control</span>
    </div>
    <div class="topbar-right">
      <div class="units" role="group" aria-label="Units">
        <button :class="{ active: units === 'imperial' }" @click="setUnits('imperial')">ft²</button>
        <button :class="{ active: units === 'metric' }" @click="setUnits('metric')">m²</button>
      </div>
      <span class="conn" :class="{ on: online }">
        {{ online ? 'Connected' : 'Disconnected' }}
      </span>
    </div>
  </header>

  <main>
    <div v-if="loading" class="placeholder">Connecting to your robot…</div>

    <div v-else-if="!state || !state.hasData" class="placeholder">
      <p>No data from the robot yet.</p>
      <p class="hint">
        The backend is {{ online ? 'connected' : 'not connected' }}. If this persists,
        check the API logs and your iRobot credentials.
      </p>
    </div>

    <template v-else>
      <StatusPanel :state="state" :online="online" @set-suction="store.setSuction" />
      <ControlBar
        :state="state"
        :online="online"
        :pending="pending"
        @command="store.send"
        @start="store.start"
      />
      <MapView
        v-if="map && map.available"
        :map="map"
        :state="state"
        :online="online"
        :pending="pending"
        @clean="store.start"
        @rename="(p) => store.editRoom(p.roomId, p.name, p.type)"
        @split="(p) => store.splitRoom(p.roomId, p.splitPoints)"
        @save-zones="store.saveZones"
        @spot="store.spotClean"
        @merge="store.mergeRooms"
      />
      <ScoresPanel
        :scores="scores"
        :rooms="rooms"
        :online="online"
        :pmap-id="map?.pmapId"
        @clean="store.start"
      />
      <RoutinesPanel
        :routines="routines"
        :rooms="rooms"
        :on-save="store.saveRoutine"
        :on-delete="store.removeRoutine"
      />
      <HistoryPanel :history="history" />
    </template>

    <transition name="fade">
      <div v-if="lastError" class="toast" @click="lastError = null">{{ lastError }}</div>
    </transition>
  </main>
</template>

<style scoped>
.topbar {
  display: flex; justify-content: space-between; align-items: center;
  margin-bottom: 18px;
}
.brand { display: flex; align-items: center; gap: 10px; font-weight: 700; font-size: 16px; }
.dot {
  width: 9px; height: 9px; border-radius: 50%; background: var(--text-dim);
  box-shadow: 0 0 0 0 transparent; transition: background .3s;
}
.dot.on { background: var(--ok); box-shadow: 0 0 10px 1px rgba(63,185,80,.6); }
.conn { font-size: 13px; color: var(--text-dim); font-weight: 600; }
.conn.on { color: var(--ok); }
.topbar-right { display: flex; align-items: center; gap: 12px; }
.units { display: inline-flex; gap: 2px; background: var(--bg); border: 1px solid var(--border); border-radius: 999px; padding: 2px; }
.units button { background: transparent; color: var(--text-dim); border: none; border-radius: 999px; padding: 4px 10px; font-size: 12px; font-weight: 700; cursor: pointer; }
.units button.active { background: var(--bg-elev2); color: var(--text); }

.placeholder {
  text-align: center; color: var(--text-dim); padding: 64px 20px;
  border: 1px dashed var(--border); border-radius: 18px;
}
.hint { font-size: 13px; margin-top: 8px; }

.toast {
  position: fixed; left: 50%; bottom: 24px; transform: translateX(-50%);
  background: var(--danger); color: #fff; font-size: 14px; font-weight: 600;
  padding: 12px 18px; border-radius: 12px; cursor: pointer; max-width: 90vw;
  box-shadow: 0 8px 24px rgba(0,0,0,.4);
}
.fade-enter-active, .fade-leave-active { transition: opacity .25s; }
.fade-enter-from, .fade-leave-to { opacity: 0; }
</style>
