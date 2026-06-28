<script setup lang="ts">
import { ref, computed } from 'vue'
import type { CleanMode, Routine, RoutineInput } from '../types'

const props = defineProps<{
  routine: Routine | null               // null = create new
  rooms: { id: string; name: string }[] // available rooms from the map
}>()
const emit = defineEmits<{
  (e: 'save', input: RoutineInput, id?: string): void
  (e: 'delete', id: string): void
  (e: 'close'): void
}>()

const DAYS = ['Su', 'Mo', 'Tu', 'We', 'Th', 'Fr', 'Sa']
const MODES: { v: CleanMode; label: string }[] = [
  { v: 'vac', label: 'Vacuum' }, { v: 'vacmop', label: 'Vac+Mop' }, { v: 'mop', label: 'Mop' },
]

function labelToMode(m?: string): CleanMode {
  // Accept either the display label ("Vac+Mop") or the wire value ("vacmop").
  const s = (m ?? '').toLowerCase()
  if (s === 'mop') return 'mop'
  if (s === 'vacmop' || s === 'vac+mop') return 'vacmop'
  return 'vac'
}

const editing = computed(() => props.routine !== null)
const name = ref(props.routine?.name ?? 'New routine')
const enabled = ref(props.routine?.enabled ?? true)
const time = ref(
  `${String(props.routine?.hour ?? 9).padStart(2, '0')}:${String(props.routine?.minute ?? 0).padStart(2, '0')}`,
)
const days = ref<number[]>([...(props.routine?.days ?? [1, 2, 3, 4, 5])])
const mode = ref<CleanMode>(labelToMode(props.routine?.mode))
const roomIds = ref<string[]>(
  props.routine ? [...props.routine.roomIds] : props.rooms.map(r => r.id),
)

const busy = ref(false)
const valid = computed(() =>
  days.value.length > 0 && roomIds.value.length > 0 && /^\d{1,2}:\d{2}$/.test(time.value))

function toggleDay(d: number) {
  const i = days.value.indexOf(d)
  if (i >= 0) days.value.splice(i, 1); else days.value.push(d)
}
function toggleRoom(id: string) {
  const i = roomIds.value.indexOf(id)
  if (i >= 0) roomIds.value.splice(i, 1); else roomIds.value.push(id)
}

async function save() {
  const [h, m] = time.value.split(':').map(Number)
  busy.value = true
  try {
    emit('save', {
      name: name.value, enabled: enabled.value, hour: h, minute: m,
      days: [...days.value].sort(), mode: mode.value, roomIds: [...roomIds.value],
    }, props.routine?.scheduleId)
  } finally { busy.value = false }
}
</script>

<template>
  <div class="overlay" @click.self="emit('close')">
    <div class="sheet">
      <div class="sheet-head">
        <h3>{{ editing ? 'Edit routine' : 'New routine' }}</h3>
        <button class="x" @click="emit('close')">✕</button>
      </div>

      <label class="field">
        <span>Name</span>
        <input v-model="name" type="text" maxlength="40" />
      </label>

      <label class="field">
        <span>Time</span>
        <input v-model="time" type="time" />
      </label>

      <div class="field">
        <span>Days</span>
        <div class="pills">
          <button v-for="(d, i) in DAYS" :key="i" class="pill" :class="{ on: days.includes(i) }" @click="toggleDay(i)">{{ d }}</button>
        </div>
      </div>

      <div class="field">
        <span>Mode</span>
        <div class="seg">
          <button v-for="m in MODES" :key="m.v" class="seg-btn" :class="{ active: mode === m.v }" @click="mode = m.v">{{ m.label }}</button>
        </div>
      </div>

      <div class="field" v-if="rooms.length">
        <span>Rooms</span>
        <div class="pills">
          <button v-for="r in rooms" :key="r.id" class="room-chip" :class="{ on: roomIds.includes(r.id) }" @click="toggleRoom(r.id)">{{ r.name }}</button>
        </div>
      </div>

      <label class="row">
        <span>Enabled</span>
        <input v-model="enabled" type="checkbox" class="switch" />
      </label>

      <div class="actions">
        <button v-if="editing" class="del" @click="emit('delete', routine!.scheduleId)">Delete</button>
        <div class="spacer"></div>
        <button class="cancel" @click="emit('close')">Cancel</button>
        <button class="save" :disabled="!valid || busy" @click="save">{{ busy ? 'Saving…' : 'Save' }}</button>
      </div>
    </div>
  </div>
</template>

<style scoped>
.overlay { position: fixed; inset: 0; background: rgba(0,0,0,.6); display: flex; align-items: flex-end; justify-content: center; z-index: 50; }
.sheet { background: var(--bg-elev); border: 1px solid var(--border); border-radius: 18px 18px 0 0; width: 100%; max-width: 720px; padding: 20px; display: flex; flex-direction: column; gap: 16px; max-height: 90vh; overflow-y: auto; }
@media (min-width: 600px) { .overlay { align-items: center; } .sheet { border-radius: 18px; } }
.sheet-head { display: flex; justify-content: space-between; align-items: center; }
h3 { margin: 0; font-size: 17px; }
.x { background: none; color: var(--text-dim); font-size: 16px; }
.field { display: flex; flex-direction: column; gap: 8px; }
.field > span, .row > span { font-size: 13px; color: var(--text-dim); }
input[type=text], input[type=time] { background: var(--bg); border: 1px solid var(--border); border-radius: 10px; padding: 11px; color: var(--text); font-size: 15px; }
.pills { display: flex; flex-wrap: wrap; gap: 6px; }
.pill { width: 40px; height: 40px; border-radius: 50%; background: var(--bg); border: 1px solid var(--border); color: var(--text-dim); font-size: 12px; font-weight: 600; }
.pill.on { background: var(--accent-dim); border-color: var(--accent); color: #eafffb; }
.room-chip { padding: 9px 14px; border-radius: 999px; background: var(--bg); border: 1px solid var(--border); color: var(--text-dim); font-size: 13px; font-weight: 600; }
.room-chip.on { background: var(--accent-dim); border-color: var(--accent); color: #eafffb; }
.seg { display: inline-flex; gap: 4px; background: var(--bg); border: 1px solid var(--border); border-radius: 12px; padding: 4px; width: fit-content; }
.seg-btn { background: transparent; color: var(--text-dim); padding: 9px 14px; border-radius: 9px; font-size: 13px; font-weight: 600; }
.seg-btn.active { background: var(--bg-elev2); color: var(--text); }
.row { display: flex; justify-content: space-between; align-items: center; }
.switch { width: 44px; height: 24px; appearance: none; background: var(--bg); border: 1px solid var(--border); border-radius: 999px; position: relative; cursor: pointer; }
.switch:checked { background: var(--accent-dim); border-color: var(--accent); }
.switch::after { content: ''; position: absolute; top: 2px; left: 2px; width: 18px; height: 18px; border-radius: 50%; background: var(--text); transition: left .15s; }
.switch:checked::after { left: 22px; background: #eafffb; }
.actions { display: flex; align-items: center; gap: 10px; margin-top: 4px; }
.spacer { flex: 1; }
.del { background: none; color: var(--danger); font-weight: 600; padding: 11px 12px; }
.cancel { background: var(--bg-elev2); color: var(--text); border-radius: 10px; padding: 11px 16px; font-weight: 600; }
.save { background: var(--accent-dim); border: 1px solid var(--accent); color: #eafffb; border-radius: 10px; padding: 11px 20px; font-weight: 700; }
.save:disabled { opacity: .5; }
</style>
