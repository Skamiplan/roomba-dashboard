<script setup lang="ts">
import { computed } from 'vue'
import type { Mission } from '../types'
import { formatArea } from '../composables/useUnits'

const props = defineProps<{ history: Mission[] }>()

const rows = computed(() => props.history.slice(0, 10))

function when(ts: number) {
  const d = new Date(ts * 1000)
  return d.toLocaleString(undefined, { month: 'short', day: 'numeric', hour: '2-digit', minute: '2-digit' })
}
function title(m: Mission) {
  if (m.command === 'train') return 'Mapping run'
  return m.mode === 'vacmop' ? 'Vacuum + Mop' : m.mode === 'mop' ? 'Mop' : 'Vacuum'
}
function outcome(done: string) {
  switch (done) {
    case 'ok': return { label: 'Completed', tone: 'ok' }
    case 'cncl': return { label: 'Cancelled', tone: 'dim' }
    case 'stuck': return { label: 'Got stuck', tone: 'warn' }
    default: return { label: done || '—', tone: 'dim' }
  }
}
function icon(m: Mission) {
  if (m.command === 'train') return '⊞'
  return m.mode === 'mop' ? '💧' : m.mode === 'vacmop' ? '◑' : '◐'
}
</script>

<template>
  <section class="card" v-if="rows.length">
    <h2>Cleaning history</h2>
    <ul class="list">
      <li v-for="m in rows" :key="m.missionId" class="row">
        <span class="ico">{{ icon(m) }}</span>
        <div class="mid">
          <div class="title">{{ title(m) }}</div>
          <div class="meta">{{ when(m.startTime) }} · {{ m.durationMin ?? 0 }} min{{ m.sqft ? ` · ${formatArea(m.sqft)}` : '' }}</div>
        </div>
        <span class="outcome" :class="outcome(m.done).tone">{{ outcome(m.done).label }}</span>
      </li>
    </ul>
  </section>
</template>

<style scoped>
.card { background: var(--bg-elev); border: 1px solid var(--border); border-radius: 18px; padding: 18px; margin-top: 16px; }
h2 { font-size: 16px; margin: 0 0 12px; font-weight: 650; }
.list { list-style: none; margin: 0; padding: 0; display: flex; flex-direction: column; gap: 8px; }
.row { display: flex; align-items: center; gap: 12px; background: var(--bg-elev2); border: 1px solid var(--border); border-radius: 12px; padding: 12px 14px; }
.ico { font-size: 18px; width: 22px; text-align: center; flex: none; }
.mid { flex: 1; min-width: 0; }
.title { font-weight: 600; font-size: 14px; }
.meta { font-size: 12.5px; color: var(--text-dim); margin-top: 2px; }
.outcome { font-size: 12px; font-weight: 700; flex: none; }
.outcome.ok { color: var(--ok); }
.outcome.warn { color: var(--warn); }
.outcome.dim { color: var(--text-dim); }
</style>
