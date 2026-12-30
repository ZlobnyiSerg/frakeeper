import type { AlbumDetail, AlbumEdit } from '../../lib/api/contracts'

export function membership(detail: AlbumDetail): AlbumEdit {
  const { name, version, coverId } = detail.album
  return {
    name, version, coverId,
    items: detail.items.map(({ capture, assetId }) => ({ captureId: capture.id, assetId }))
  }
}

export function append(edit: AlbumEdit, ids: number[]): AlbumEdit {
  const existing = new Set(edit.items.map(item => item.captureId))
  const items = [...edit.items]
  for (const id of ids) {
    if (existing.has(id)) continue
    existing.add(id)
    items.push({ captureId: id, assetId: null })
  }
  return { ...edit, items, coverId: edit.coverId ?? items[0]?.captureId ?? null }
}

export function remove(edit: AlbumEdit, id: number): AlbumEdit {
  const items = edit.items.filter(item => item.captureId !== id)
  const coverId = edit.coverId === id ? items[0]?.captureId ?? null : edit.coverId
  return { ...edit, items, coverId }
}

export function move(edit: AlbumEdit, from: number, to: number): AlbumEdit {
  if (from === to || from < 0 || from >= edit.items.length || to < 0 || to >= edit.items.length) return edit
  const items = [...edit.items]
  const [picked] = items.splice(from, 1)
  items.splice(to, 0, picked)
  return { ...edit, items }
}

export function pin(edit: AlbumEdit, id: number, assetId: number | null): AlbumEdit {
  const items = edit.items.map(item => item.captureId === id ? { captureId: id, assetId } : item)
  return { ...edit, items }
}
