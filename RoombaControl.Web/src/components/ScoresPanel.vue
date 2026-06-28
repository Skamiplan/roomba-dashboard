<script setup lang="ts">
import { computed } from 'vue'
import type { RoomScore, StartOptions } from '../types'

const props = defineProps<{
  scores: RoomScore[]
  rooms: { id: string; name: string }[]
  online: boolean
  pmapId?: string
}>()
const emit = defineEmits<{ (e: 'clean', opts: StartOptions): void }>()

interface Row { id: string; name: string; score: number; pct: number }

// clean_score: 0–1, higher = cleaner. Sort dirtiest (lowest) first.
const rows = computed<Row[]>(() => {
  const nameOf = (id: string) => props.rooms.find(r => r.id === id)?.name ?? `Room ${id}`
  return props.scores
    .filter(s => s.cleanScore != null)
    .map(s => ({ id: s.regionId, name: nameOf(s.regionId), score: s.cleanScore!, pct: Math.round(s.cleanScore! * 100) }))
    .sort((a, b) => a.score - b.score)
})

const dirtiest = computed(() => rows.value[0])

function barColor(pct: number) {
  if (pct < 40) return 'var(--danger)'
  if (pct < 70) return 'var(--warn)'
  return 'var(--ok)'
}
function cleanRoom(id: string) {
  if (props.pmapId) emit('clean', { mode: 'vac', wetness: 2, pmapId: props.pmapId, regions: [id] })
}
</script>

<template>
  <section class="card" v-if="rows.length">
    <div class="head">
      <h2>Room cleanliness</h2>
      <button v-if="dirtiest && online && pmapId" class="dirtiest" @click="cleanRoom(dirtiest.id)">
        Clean dirtiest · {{ dirtiest.name }}
      </button>
    </div>

    <ul class="list">
      <li v-for="r in rows" :key="r.id" class="row">
        <span class="name">{{ r.name }}</span>
        <div class="bar"><div class="fill" :style="{ width: r.pct + '%', background: barColor(r.pct) }"></div></div>
        <span class="pct">{{ r.pct }}%</span>
        <button class="clean" :disabled="!online || !pmapId" @click="cleanRoom(r.id)">Clean</button>
      </li>
    </ul>
    <p class="note">Higher = cleaner. Updates as Escobar maps and cleans.</p>
  </section>
</template>

<style scoped>
.card { background: var(--bg-elev); border: 1px solid var(--border); border-radius: 18px; padding: 18px; margin-top: 16px; }
.head { display: flex; align-items: center; justify-content: space-between; gap: 10px; margin-bottom: 12px; flex-wrap: wrap; }
h2 { font-size: 16px; margin: 0; font-weight: 650; }
.dirtiest { background: var(--accent-dim); border: 1px solid var(--accent); color: #eafffb; border-radius: 999px; padding: 7px 14px; font-size: 12.5px; font-weight: 600; }
.list { list-style: none; margin: 0; padding: 0; display: flex; flex-direction: column; gap: 10px; }
.row { display: flex; align-items: center; gap: 12px; }
.name { width: 90px; font-size: 14px; font-weight: 600; flex: none; }
.bar { flex: 1; height: 8px; background: var(--bg); border-radius: 999px; overflow: hidden; }
.fill { height: 100%; border-radius: 999px; transition: width .4s; }
.pct { width: 40px; text-align: right; font-size: 13px; color: var(--text-dim); flex: none; }
.clean { background: var(--bg-elev2); border: 1px solid var(--border); color: var(--text); border-radius: 9px; padding: 7px 12px; font-size: 12.5px; font-weight: 600; flex: none; }
.clean:disabled { opacity: .4; }
.note { font-size: 11.5px; color: var(--text-dim); margin: 12px 0 0; }
</style>
