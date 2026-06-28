<script setup lang="ts">
import { computed } from 'vue'
import type { RobotState } from '../types'

const props = defineProps<{ state: RobotState; online?: boolean }>()
const emit = defineEmits<{ (e: 'setSuction', level: number): void }>()

const SUCTION = [
  { level: 1, label: 'Eco' },
  { level: 2, label: 'Standard' },
  { level: 3, label: 'Max' },
]

const battery = computed(() => props.state.batteryPct ?? 0)
const batteryColor = computed(() => {
  const b = battery.value
  if (b <= 15) return 'var(--danger)'
  if (b <= 35) return 'var(--warn)'
  return 'var(--accent)'
})

// SVG ring geometry
const R = 52
const CIRC = 2 * Math.PI * R
const dash = computed(() => `${(battery.value / 100) * CIRC} ${CIRC}`)

const statusColor = computed(() => {
  switch (props.state.status) {
    case 'Error': return 'var(--danger)'
    case 'Cleaning': return 'var(--accent)'
    case 'Charging': return 'var(--ok)'
    case 'Paused': return 'var(--warn)'
    default: return 'var(--text-dim)'
  }
})

interface Chip { label: string; value: string; tone?: 'ok' | 'warn' | 'danger' }
const chips = computed<Chip[]>(() => {
  const s = props.state
  const out: Chip[] = []
  out.push({ label: 'Dock', value: s.docked ? 'Docked' : (s.dockKnown ? 'Away' : 'Unknown'), tone: s.docked ? 'ok' : undefined })
  if (s.hasMap) out.push({ label: 'Map', value: `Created ✓${s.mapCount > 1 ? ` (${s.mapCount})` : ''}`, tone: 'ok' })
  else if (s.cycle === 'train') out.push({ label: 'Map', value: 'Building…', tone: 'warn' })
  else out.push({ label: 'Map', value: 'None' })
  out.push({ label: 'Bin', value: s.binPresent ? 'In place' : 'Missing', tone: s.binPresent ? undefined : 'danger' })
  if (s.tankPresent) out.push({ label: 'Tank', value: 'In place' })
  if (s.detectedPad && s.detectedPad !== 'invalid') out.push({ label: 'Pad', value: prettyPad(s.detectedPad) })
  if (s.errorCode > 0) out.push({ label: 'Error', value: s.errorLabel ?? `Code ${s.errorCode}`, tone: 'danger' })
  if (s.padWetness != null) out.push({ label: 'Wetness', value: `Level ${s.padWetness}` })
  if (s.volume != null) out.push({ label: 'Volume', value: `${s.volume}%` })
  return out
})

function prettyPad(p: string): string {
  if (p === 'padPlate') return 'Dry plate'
  if (p.toLowerCase().includes('wet')) return 'Wet pad'
  if (p.toLowerCase().includes('dry')) return 'Dry pad'
  return p
}
</script>

<template>
  <section class="panel">
    <div class="head">
      <div>
        <h1>{{ state.name ?? 'Roomba' }}</h1>
        <p class="sub">{{ state.model ?? '—' }} · {{ state.firmware ?? '' }}</p>
      </div>
      <span class="status-pill" :style="{ color: statusColor, borderColor: statusColor }">
        {{ state.status }}<template v-if="state.cycleLabel && state.cycleLabel !== 'Idle'"> · {{ state.cycleLabel }}</template>
      </span>
    </div>

    <div class="body">
      <div class="ring-wrap">
        <svg viewBox="0 0 120 120" class="ring">
          <circle cx="60" cy="60" :r="R" fill="none" stroke="var(--bg-elev2)" stroke-width="10" />
          <circle
            cx="60" cy="60" :r="R" fill="none"
            :stroke="batteryColor" stroke-width="10" stroke-linecap="round"
            :stroke-dasharray="dash" transform="rotate(-90 60 60)"
            style="transition: stroke-dasharray .6s ease, stroke .3s"
          />
        </svg>
        <div class="ring-label">
          <span class="pct">{{ battery }}<small>%</small></span>
          <span class="pct-sub">battery</span>
        </div>
      </div>

      <div class="meta">
        <div class="suction" v-if="state.suctionLevel != null">
          <span class="suction-label">Suction</span>
          <div class="seg">
            <button
              v-for="o in SUCTION" :key="o.level"
              class="seg-btn" :class="{ active: state.suctionLevel === o.level }"
              :disabled="online === false"
              @click="emit('setSuction', o.level)"
            >{{ o.label }}</button>
          </div>
        </div>
        <div class="meta-row" v-if="state.runtimeMinutes != null">
          <span>Lifetime runtime</span><b>{{ state.runtimeMinutes }} min</b>
        </div>
        <div class="meta-row">
          <span>Carpet boost</span><b>{{ state.carpetBoost ? 'On' : 'Off' }}</b>
        </div>
        <div class="meta-row">
          <span>Child lock</span><b>{{ state.childLock ? 'On' : 'Off' }}</b>
        </div>
      </div>
    </div>

    <div class="chips">
      <span v-for="c in chips" :key="c.label" class="chip" :class="c.tone">
        <span class="chip-k">{{ c.label }}</span>
        <span class="chip-v">{{ c.value }}</span>
      </span>
    </div>
  </section>
</template>

<style scoped>
.panel {
  background: var(--bg-elev);
  border: 1px solid var(--border);
  border-radius: 18px;
  padding: 22px;
}
.head { display: flex; justify-content: space-between; align-items: flex-start; gap: 12px; }
h1 { font-size: 26px; margin: 0; font-weight: 650; letter-spacing: -0.3px; }
.sub { color: var(--text-dim); font-size: 13px; margin-top: 4px; }
.status-pill {
  font-size: 13px; font-weight: 600; padding: 6px 12px;
  border: 1px solid; border-radius: 999px; white-space: nowrap;
}
.body { display: flex; align-items: center; gap: 24px; margin: 18px 0 4px; }
.ring-wrap { position: relative; width: 132px; height: 132px; flex: none; }
.ring { width: 132px; height: 132px; }
.ring-label {
  position: absolute; inset: 0; display: flex; flex-direction: column;
  align-items: center; justify-content: center;
}
.pct { font-size: 30px; font-weight: 700; }
.pct small { font-size: 15px; color: var(--text-dim); margin-left: 1px; }
.pct-sub { font-size: 11px; color: var(--text-dim); text-transform: uppercase; letter-spacing: 1px; }
.meta { flex: 1; display: flex; flex-direction: column; gap: 8px; }
.suction { display: flex; align-items: center; justify-content: space-between; gap: 10px; padding-bottom: 10px; border-bottom: 1px dashed var(--border); }
.suction-label { font-size: 14px; color: var(--text-dim); }
.seg { display: inline-flex; gap: 3px; background: var(--bg); border: 1px solid var(--border); border-radius: 10px; padding: 3px; }
.seg-btn { background: transparent; color: var(--text-dim); border: none; padding: 6px 10px; border-radius: 7px; font-size: 12.5px; font-weight: 600; cursor: pointer; }
.seg-btn.active { background: var(--accent-dim); color: #eafffb; }
.seg-btn:disabled { opacity: .5; cursor: not-allowed; }
.meta-row {
  display: flex; justify-content: space-between; font-size: 14px;
  color: var(--text-dim); border-bottom: 1px dashed var(--border); padding-bottom: 8px;
}
.meta-row b { color: var(--text); font-weight: 600; }
.chips { display: flex; flex-wrap: wrap; gap: 8px; margin-top: 16px; }
.chip {
  display: inline-flex; gap: 6px; align-items: baseline;
  background: var(--bg-elev2); border: 1px solid var(--border);
  border-radius: 10px; padding: 6px 10px; font-size: 13px;
}
.chip-k { color: var(--text-dim); }
.chip-v { font-weight: 600; }
.chip.ok .chip-v { color: var(--ok); }
.chip.warn .chip-v { color: var(--warn); }
.chip.danger .chip-v { color: var(--danger); }

@media (max-width: 480px) {
  .body { flex-direction: column; align-items: stretch; }
  .ring-wrap { align-self: center; }
}
</style>
