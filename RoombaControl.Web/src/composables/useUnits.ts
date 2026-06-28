import { ref } from 'vue'

export type Units = 'imperial' | 'metric'

const SQFT_PER_M2 = 10.7639
const stored = (typeof localStorage !== 'undefined' ? localStorage.getItem('units') : null) as Units | null

// Module-level singleton: shared reactive preference across every component.
export const units = ref<Units>(stored ?? 'imperial')

export function setUnits(u: Units) {
  units.value = u
  try { localStorage.setItem('units', u) } catch { /* ignore */ }
}
export function toggleUnits() {
  setUnits(units.value === 'imperial' ? 'metric' : 'imperial')
}

/**
 * Format a floor area for display in the active unit system.
 * Pass whichever value(s) you have (ft² and/or m²); the other is derived.
 */
export function formatArea(sqft?: number | null, m2?: number | null): string {
  if (units.value === 'metric') {
    const v = m2 ?? (sqft != null ? sqft / SQFT_PER_M2 : null)
    return v == null ? '' : `${v < 10 ? v.toFixed(1) : Math.round(v).toLocaleString()} m²`
  }
  const v = sqft ?? (m2 != null ? m2 * SQFT_PER_M2 : null)
  return v == null ? '' : `${Math.round(v).toLocaleString()} ft²`
}
