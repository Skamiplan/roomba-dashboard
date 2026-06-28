<script setup lang="ts">
import { ref } from 'vue'
import type { Routine, RoutineInput } from '../types'
import RoutineEditor from './RoutineEditor.vue'

const props = defineProps<{
  routines: Routine[]
  rooms: { id: string; name: string }[]
  // Async so the editor closes only once the save/delete actually succeeds — a rejected
  // save must keep the editor open with the user's input, not silently vanish.
  onSave: (input: RoutineInput, id?: string) => Promise<void>
  onDelete: (id: string) => Promise<void>
}>()

const DAYS = ['S', 'M', 'T', 'W', 'T', 'F', 'S']
const editorOpen = ref(false)
const editing = ref<Routine | null>(null)
const busy = ref(false)

function time(h: number, m: number) {
  return `${h.toString().padStart(2, '0')}:${m.toString().padStart(2, '0')}`
}
function daysSummary(days: number[]) {
  const set = new Set(days)
  if (set.size === 7) return 'Every day'
  if (days.length === 5 && [1, 2, 3, 4, 5].every(d => set.has(d))) return 'Weekdays'
  if (days.length === 2 && set.has(0) && set.has(6)) return 'Weekends'
  return null
}
function openNew() { editing.value = null; editorOpen.value = true }
function openEdit(r: Routine) { editing.value = r; editorOpen.value = true }
async function handleSave(input: RoutineInput, id?: string) {
  if (busy.value) return
  busy.value = true
  try { await props.onSave(input, id); editorOpen.value = false }
  catch { /* store surfaces lastError; keep the editor open so the user's edits aren't lost */ }
  finally { busy.value = false }
}
async function handleDelete(id: string) {
  if (busy.value) return
  busy.value = true
  try { await props.onDelete(id); editorOpen.value = false }
  catch { /* keep the editor open on failure */ }
  finally { busy.value = false }
}
</script>

<template>
  <section class="card">
    <div class="head">
      <h2>Routines</h2>
      <button class="new" @click="openNew">＋ New</button>
    </div>

    <div v-if="!routines.length" class="empty">No routines yet. Tap “＋ New” to add one.</div>

    <ul v-else class="list">
      <li v-for="r in routines" :key="r.scheduleId" class="routine" :class="{ off: !r.enabled }" @click="openEdit(r)">
        <div class="when">
          <span class="time">{{ time(r.hour, r.minute) }}</span>
          <span class="days-text">{{ daysSummary(r.days) ?? '' }}</span>
        </div>
        <div class="mid">
          <div class="name">{{ r.name }}</div>
          <div class="meta">{{ r.mode }} · {{ r.roomCount ? `${r.roomCount} room${r.roomCount > 1 ? 's' : ''}` : 'Whole house' }}</div>
          <div class="daystrip">
            <span v-for="(d, di) in DAYS" :key="di" class="day" :class="{ on: r.days.includes(di) }">{{ d }}</span>
          </div>
        </div>
        <span class="state" :class="{ on: r.enabled }">{{ r.enabled ? 'On' : 'Off' }}</span>
      </li>
    </ul>

    <RoutineEditor
      v-if="editorOpen"
      :routine="editing"
      :rooms="rooms"
      @save="handleSave"
      @delete="handleDelete"
      @close="editorOpen = false"
    />
  </section>
</template>

<style scoped>
.card { background: var(--bg-elev); border: 1px solid var(--border); border-radius: 18px; padding: 18px; margin-top: 16px; }
.head { display: flex; align-items: center; justify-content: space-between; margin-bottom: 12px; }
h2 { font-size: 16px; margin: 0; font-weight: 650; }
.new { background: var(--bg-elev2); border: 1px solid var(--border); color: var(--text); border-radius: 999px; padding: 6px 14px; font-size: 13px; font-weight: 600; }
.empty { color: var(--text-dim); font-size: 13px; text-align: center; padding: 16px; border: 1px dashed var(--border); border-radius: 12px; }
.list { list-style: none; margin: 0; padding: 0; display: flex; flex-direction: column; gap: 10px; }
.routine { display: flex; align-items: center; gap: 14px; background: var(--bg-elev2); border: 1px solid var(--border); border-radius: 14px; padding: 14px; cursor: pointer; transition: border-color .15s; }
.routine:hover { border-color: #3a4250; }
.routine.off { opacity: .55; }
.when { display: flex; flex-direction: column; min-width: 64px; }
.time { font-size: 20px; font-weight: 700; }
.days-text { font-size: 11px; color: var(--text-dim); }
.mid { flex: 1; }
.name { font-weight: 600; font-size: 14px; }
.meta { font-size: 12.5px; color: var(--text-dim); margin: 2px 0 6px; }
.daystrip { display: flex; gap: 4px; }
.day { width: 18px; height: 18px; border-radius: 50%; display: grid; place-items: center; font-size: 10px; font-weight: 600; background: var(--bg); color: var(--text-dim); }
.day.on { background: var(--accent-dim); color: #eafffb; }
.state { font-size: 12px; font-weight: 700; color: var(--text-dim); }
.state.on { color: var(--ok); }
</style>
