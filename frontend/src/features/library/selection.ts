import type { Capture } from '../../lib/api/contracts'
import { dayLabel, groupName } from '../../lib/format'

export interface Section {
  key: string
  title: string
  day: string
  items: Capture[]
}

export function organize(list: Capture[], series: boolean) {
  const groups = new Map<string, Section>()
  for (const capture of list) {
    const day = capture.captured?.slice(0, 10) ?? 'undated'
    const key = series ? String(capture.groupId ?? 'unknown') : day
    if (!groups.has(key)) {
      const title = series && capture.groupKind ? groupName[capture.groupKind] : dayLabel(capture.captured)
      groups.set(key, { key, title, day: dayLabel(capture.captured), items: [] })
    }
    groups.get(key)!.items.push(capture)
  }
  return [...groups.values()]
}

export function toggle(list: Capture[], selection: number[], id: number, anchor: number | null) {
  if (anchor !== null) {
    const a = list.findIndex(c => c.id === anchor)
    const b = list.findIndex(c => c.id === id)
    if (a !== -1 && b !== -1) {
      const range = list.slice(Math.min(a, b), Math.max(a, b) + 1).map(c => c.id)
      return [...new Set([...selection, ...range])]
    }
  }
  return selection.includes(id) ? selection.filter(saved => saved !== id) : [...selection, id]
}
