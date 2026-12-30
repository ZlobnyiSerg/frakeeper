import type { PlanItem } from '../../lib/api/contracts'

export type PlanFilter = 'All' | PlanItem['action'] | 'Undated'
export function isUndated(item: PlanItem) {
  return item.action !== 'Skip' && !item.captured
}

export function summarize(items: PlanItem[]) {
  const count = { All: items.length, New: 0, Duplicate: 0, Rename: 0, Skip: 0, Undated: 0 }
  let size = 0
  for (const row of items) {
    count[row.action]++
    if (row.action === 'New' || row.action === 'Rename') size += row.bytes
    if (isUndated(row)) count.Undated++
  }
  return { count, size, accepted: count.All - count.Skip }
}

export function matches(item: PlanItem, filter: PlanFilter) {
  if (filter === 'Undated') return isUndated(item)
  return filter === 'All' || item.action === filter
}

export function manualMode(mode?: string) {
  // A watch may have permission to move. A one-time import always needs a fresh opt-in.
  return mode === 'Index' ? 'Index' : 'Copy'
}
