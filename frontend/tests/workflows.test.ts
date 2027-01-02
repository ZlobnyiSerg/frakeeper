import { describe, expect, it } from 'vitest'
import type { AlbumEdit, Capture, PlanItem } from '../src/lib/api/contracts'
import { capturedAt, dayLabel, duration, kindName, label, shots } from '../src/lib/format'
import { route } from '../src/lib/routes'
import { append, move, pin, remove } from '../src/features/albums/membership'
import { manualMode, matches, summarize } from '../src/features/import/plan'
import { toggle } from '../src/features/library/selection'
import { pageThrough } from '../src/features/library/pages'

describe('capture and import summaries', () => {
  it('distinguishes HEIF originals from skipped camera video thumbnails', () => {
    expect(kindName.Heif).toBe('HEIF')
    expect(label('cameraThumbnail')).toBe('Миниатюра видео с камеры')
  })

  it('keeps the original calendar day across midnight and preserves the camera offset', () => {
    expect(capturedAt('2023-08-12T00:01:07.250', '+03:00')).toBe('12 августа 2023 · 00:01:07 · UTC+03:00')
    expect(dayLabel(null)).toBe('Без даты')
    expect(duration(71.1)).toBe('1:11')
    expect(duration(3761)).toBe('1:02:41')
    expect([1, 3, 5, 11, 12, 21, 112].map(shots)).toEqual([
      '1 кадр', '3 кадра', '5 кадров', '11 кадров', '12 кадров', '21 кадр', '112 кадров'
    ])
  })

  it('separates duplicate receipts from new bytes, and never enables Move implicitly', () => {
    const rows = [
      { action: 'New', bytes: 11, captured: '2023-08-12T00:01:00' },
      { action: 'Rename', bytes: 6, captured: null },
      { action: 'Duplicate', bytes: 11, captured: '2023-08-12T00:01:00' },
      { action: 'Skip', bytes: 0, captured: null }
    ] as PlanItem[]
    expect(summarize(rows)).toEqual({
      count: { All: 4, New: 1, Rename: 1, Duplicate: 1, Skip: 1, Undated: 1 },
      size: 17, accepted: 3
    })
    expect(rows.filter(row => matches(row, 'Undated'))).toEqual([rows[1]])
    expect(manualMode('Index')).toBe('Index')
    expect(manualMode('Move')).toBe('Copy')
  })
})

describe('albums and navigation', () => {
  const edit: AlbumEdit = {
    name: 'One', version: 3, coverId: 10,
    items: [{ captureId: 10, assetId: 4 }, { captureId: 20, assetId: null }]
  }
  it('keeps ordering, cover identity, version, and pins scoped to the edited album', () => {
    const more = append(edit, [20, 10, 30, 30])
    const reordered = move(more, 0, 2)
    expect(reordered.items.map(i => i.captureId)).toEqual([20, 30, 10])
    expect(reordered.coverId).toBe(10)
    expect(pin(reordered, 30, 50).items[1].assetId).toBe(50)
    expect(remove(reordered, 10).coverId).toBe(20)
    expect(remove(remove(edit, 10), 20).coverId).toBeNull()
    expect(edit.items).toEqual([{ captureId: 10, assetId: 4 }, { captureId: 20, assetId: null }])
    expect(reordered.version).toBe(3)
  })

  it('allows only known hashes, positive ids and valid source encodings', () => {
    expect(route('#import/a%2Fb')).toEqual({ section: 'import', sourceId: 'a/b' })
    expect(route('#import/%fg')).toEqual({ section: 'import' })
    expect(route('#albums/43')).toEqual({ section: 'albums', id: 43 })
    expect(route('#imports/-1')).toEqual({ section: 'imports' })
    expect(route('#../../private')).toEqual({ section: 'library' })
  })
})

describe('paged library', () => {
  const shots = [7, 5, 8, 2].map(id => ({ id }) as Capture)
  const signal = new AbortController().signal

  it('extends a selection in visual order and falls back when the anchor disappears', () => {
    expect(toggle(shots, [7, 5], 2, 5)).toEqual([7, 5, 8, 2])
    expect(toggle(shots, [7, 5], 7, null)).toEqual([5])
    expect(toggle(shots, [7], 8, 77)).toEqual([7, 8])
  })

  it('refreshes the original page depth from the first cursor and removes overlaps', async () => {
    const seen: (string | undefined)[] = []
    const result = await pageThrough({
      async captures(request) {
        seen.push(request.after)
        return request.after
          ? { items: shots.slice(1, 3), next: 'new-next' }
          : { items: shots.slice(0, 2), next: 'second' }
      }
    }, 'refresh', { items: shots, next: 'stale' }, { limit: 2 }, signal)
    expect(seen).toEqual([undefined, 'second'])
    expect(result).toEqual({ items: shots.slice(0, 3), next: 'new-next' })
  })

  it('discards late data after the filters change', async () => {
    const controller = new AbortController()
    await expect(pageThrough({ async captures() {
      controller.abort()
      return { items: shots, next: null }
    } }, 'reset', { items: [], next: null }, {}, controller.signal)).rejects.toMatchObject({ name: 'AbortError' })
  })
})
