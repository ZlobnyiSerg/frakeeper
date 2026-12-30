export type Section = 'library' | 'series' | 'review' | 'albums' | 'import' | 'imports' | 'sources' | 'overview'

export type Route =
  | { section: 'library' | 'albums' | 'imports'; id?: number }
  | { section: 'import'; sourceId?: string }
  | { section: 'series' | 'review' | 'sources' | 'overview' }

export function route(hash: string): Route {
  const [, section, raw] = /^#([a-z]+)(?:\/([^/]+))?$/.exec(hash) ?? []
  if (section === 'import') {
    try {
      return { section, sourceId: raw ? decodeURIComponent(raw) : undefined }
    } catch { return { section } }
  }
  if (section === 'library' || section === 'albums' || section === 'imports') {
    const id = raw && /^[1-9]\d*$/.test(raw) ? Number(raw) : undefined
    return { section, id: Number.isSafeInteger(id) ? id : undefined }
  }
  if (section === 'series' || section === 'review' || section === 'sources' || section === 'overview') return { section }
  return { section: 'library' }
}
