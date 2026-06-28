<script setup lang="ts">
import { computed, ref } from 'vue'
import type { CleanMode, CommandVerb, RobotState, StartOptions } from '../types'

const props = defineProps<{
  state: RobotState
  online: boolean
  pending: CommandVerb | 'start' | null
}>()
const emit = defineEmits<{
  (e: 'command', verb: CommandVerb): void
  (e: 'start', opts: StartOptions): void
}>()

const phase = computed(() => props.state.phase)
const running = computed(() => phase.value === 'run')
const paused = computed(() => phase.value === 'pause')
const docked = computed(() => props.state.docked)

// --- cleaning mode selection ---
const mode = ref<CleanMode>('vac')
const wetness = ref(2)
const modes: { value: CleanMode; label: string }[] = [
  { value: 'vac', label: 'Vacuum' },
  { value: 'vacmop', label: 'Vac + Mop' },
  { value: 'mop', label: 'Mop' },
]
const wetLevels = [
  { value: 1, label: 'Eco' },
  { value: 2, label: 'Normal' },
  { value: 3, label: 'Max' },
]
const includesMop = computed(() => mode.value === 'mop' || mode.value === 'vacmop')
// The dry sweeping plate (padPlate) can't mop — warn before the robot errors out.
const padMismatch = computed(() =>
  includesMop.value && (props.state.detectedPad ?? '').toLowerCase().includes('plate'))

function clean() {
  emit('start', { mode: mode.value, wetness: wetness.value })
}

interface Btn {
  verb: CommandVerb
  label: string
  icon: string
  enabled: boolean
}
const buttons = computed<Btn[]>(() => {
  const on = props.online
  return [
    { verb: 'pause',  label: 'Pause',     icon: '❚❚', enabled: on && running.value },
    { verb: 'resume', label: 'Resume',    icon: '⏵',  enabled: on && paused.value },
    { verb: 'stop',   label: 'Stop',      icon: '■',  enabled: on && (running.value || paused.value) },
    { verb: 'dock',   label: 'Dock',      icon: '⌂',  enabled: on && !docked.value },
    { verb: 'evac',   label: 'Empty bin', icon: '⤓',  enabled: on && docked.value },
    { verb: 'train',  label: 'Map house', icon: '⊞',  enabled: on && !running.value },
    { verb: 'find',   label: 'Locate',    icon: '♪',  enabled: on },
  ]
})
</script>

<template>
  <section class="controls">
    <!-- Cleaning mode -->
    <div class="mode-card">
      <div class="seg">
        <button
          v-for="m in modes"
          :key="m.value"
          class="seg-btn"
          :class="{ active: mode === m.value }"
          :disabled="!online"
          @click="mode = m.value"
        >{{ m.label }}</button>
      </div>

      <transition name="fade">
        <div v-if="includesMop" class="wet">
          <span class="wet-label">Wetness</span>
          <div class="seg small">
            <button
              v-for="w in wetLevels"
              :key="w.value"
              class="seg-btn"
              :class="{ active: wetness === w.value }"
              :disabled="!online"
              @click="wetness = w.value"
            >{{ w.label }}</button>
          </div>
        </div>
      </transition>

      <p v-if="padMismatch" class="warn">
        ⚠️ The dry sweeping plate is attached — install the mop pad or the robot will refuse to mop.
      </p>

      <button
        class="clean-btn"
        :class="{ busy: pending === 'start' }"
        :disabled="!online || running || pending !== null"
        @click="clean"
      >
        <span class="icon">▶</span>
        <span>{{ running ? 'Cleaning…' : `Clean · ${modes.find(m => m.value === mode)!.label}` }}</span>
      </button>
    </div>

    <!-- Secondary commands -->
    <div class="grid">
      <button
        v-for="b in buttons"
        :key="b.verb"
        class="btn"
        :class="{ busy: pending === b.verb }"
        :disabled="!b.enabled || pending !== null"
        @click="emit('command', b.verb)"
      >
        <span class="icon">{{ b.icon }}</span>
        <span class="label">{{ b.label }}</span>
      </button>
    </div>
  </section>
</template>

<style scoped>
.controls { margin-top: 16px; display: flex; flex-direction: column; gap: 16px; }

.mode-card {
  background: var(--bg-elev); border: 1px solid var(--border);
  border-radius: 16px; padding: 16px; display: flex; flex-direction: column; gap: 12px;
}
.seg {
  display: grid; grid-auto-flow: column; grid-auto-columns: 1fr; gap: 4px;
  background: var(--bg); border: 1px solid var(--border); border-radius: 12px; padding: 4px;
}
.seg.small { max-width: 280px; }
.seg-btn {
  background: transparent; color: var(--text-dim);
  padding: 9px 8px; border-radius: 9px; font-size: 13px; font-weight: 600;
  transition: background .15s, color .15s;
}
.seg-btn:not(:disabled):hover { color: var(--text); }
.seg-btn.active { background: var(--bg-elev2); color: var(--text); }
.seg-btn:disabled { opacity: .4; }

.wet { display: flex; align-items: center; gap: 12px; }
.wet-label { font-size: 13px; color: var(--text-dim); min-width: 64px; }

.warn { font-size: 12.5px; color: var(--warn); margin: 0; line-height: 1.4; }

.clean-btn {
  display: flex; align-items: center; justify-content: center; gap: 10px;
  background: var(--accent-dim); border: 1px solid var(--accent); color: #eafffb;
  padding: 15px; border-radius: 13px; font-size: 15px; font-weight: 700;
  position: relative; transition: background .15s, opacity .15s, transform .08s;
}
.clean-btn .icon { font-size: 16px; }
.clean-btn:not(:disabled):hover { background: #166f66; }
.clean-btn:not(:disabled):active { transform: scale(.985); }
.clean-btn:disabled { opacity: .45; }
.clean-btn.busy { color: transparent; }
.clean-btn.busy::after {
  content: ''; position: absolute; inset: 0; margin: auto;
  width: 20px; height: 20px; border-radius: 50%;
  border: 2px solid #eafffb; border-top-color: transparent; animation: spin .7s linear infinite;
}

.grid {
  display: grid; grid-template-columns: repeat(auto-fit, minmax(96px, 1fr)); gap: 10px;
}
.btn {
  display: flex; flex-direction: column; align-items: center; gap: 8px;
  padding: 16px 10px; background: var(--bg-elev); color: var(--text);
  border: 1px solid var(--border); border-radius: 14px;
  transition: transform .08s, background .15s, border-color .15s, opacity .15s;
}
.btn .icon { font-size: 22px; line-height: 1; }
.btn .label { font-size: 13px; font-weight: 600; }
.btn:not(:disabled):hover { background: var(--bg-elev2); border-color: #3a4250; }
.btn:not(:disabled):active { transform: scale(.96); }
.btn:disabled { opacity: .38; }
.btn.busy { position: relative; color: transparent; }
.btn.busy .icon, .btn.busy .label { opacity: 0; }
.btn.busy::after {
  content: ''; position: absolute; inset: 0; margin: auto;
  width: 20px; height: 20px; border-radius: 50%;
  border: 2px solid var(--text-dim); border-top-color: transparent; animation: spin .7s linear infinite;
}
@keyframes spin { to { transform: rotate(360deg); } }

.fade-enter-active, .fade-leave-active { transition: opacity .2s; }
.fade-enter-from, .fade-leave-to { opacity: 0; }
</style>
