import type { Page, Route } from '@playwright/test'
import type {
  AlbumDetail, AlbumEdit, Batch, Capture, CaptureDetail, Decision, PlanItem,
  Source, Stats
} from '../../src/lib/api/contracts'

const defaultDate = '2023-08-12T00:01:07.250'
const source: Source = {
  id: 'camera', name: 'Фотокамера', online: true, mode: 'Copy',
  lastScanAt: null, watching: false, issue: null, allowMove: true
}

function photo(id: number): Capture {
  return {
    id, name: `CHART_${String(id).padStart(3, '0')}.JPG`,
    captured: id < 8 ? defaultDate : '2023-08-11T21:16:08', offset: '+03:00',
    camera: 'TestCamera', lens: '20–40 mm', focalLength: 35, assetId: id,
    hasPreview: true, kinds: id % 2 ? ['Jpeg', 'Raw'] : ['Jpeg'], video: false,
    score: 97 - id * 3, verdict: id === 1 ? 'Highlight' : id % 3 === 0 ? 'Pick' : 'Review',
    manual: false, stars: id === 1 ? 5 : 0, tags: ['Зима'],
    groupId: id < 4 ? 1 : null, groupKind: id < 4 ? 'Burst' : null,
    groupSize: id < 4 ? 3 : 0, leader: id === 1, version: 1
  }
}

// Local abstract placeholders. Tests never open a real library or contact a remote service.
function preview(id: number) {
  const tones = ['teal', 'royalblue', 'peru', 'seagreen', 'slategray', 'coral', 'sienna', 'cadetblue']
  return `<svg width="640" height="420" xmlns="http://www.w3.org/2000/svg">
    <defs><linearGradient id="sky" x2="0" y2="1"><stop stop-color="${tones[id % 8]}"/><stop offset="1" stop-color="#ffe2ae"/></linearGradient></defs>
    <rect width="640" height="420" fill="url(#sky)"/>
    <circle cx="${110 + id * 67 % 420}" cy="130" r="44" fill="#fff5c3"/>
    <path d="M0 250L140 ${85 + id * 43 % 100}L360 250L510 140L640 250V420H0Z" fill="#263346" opacity=".8"/>
    <path d="M0 300L220 260L340 320L480 240L640 285V420H0Z" fill="#182635"/>
  </svg>`
}

function detail(capture: Capture, library: Capture[], canUndo: boolean): CaptureDetail {
  const assets = capture.kinds.map((kind, i) => ({
    id: capture.id + i * 1000, kind, name: i ? 'CHART.ARW' : capture.name,
    path: 'Originals/2023/2023-08-12/' + capture.name, managed: true,
    sourceId: source.id, available: true, bytes: 5804392, width: 6000, height: 4000,
    codec: null, duration: null, replica: 'Verified' as const, issue: null,
    hasPreview: true, primary: i === 0
  }))
  return {
    capture, assets, canUndo, aperture: 2.8, shutter: .004, iso: 100, dateSource: 'Exif',
    sharpness: 87, clipping: .4, reasons: ['sharpest', 'wellExposed'],
    variants: [], sources: [source.name], members: capture.groupId ? library.filter(item => item.groupId === capture.groupId) : []
  }
}

function planRow(id: number): PlanItem {
  const c = photo(id)
  return {
    path: 'Съёмка 1/' + c.name, kind: 'Jpeg', bytes: 1048283,
    captured: c.captured, offset: c.offset, dateSource: 'Exif', camera: c.camera,
    destination: 'Originals/2023/2023-08-12/' + c.name,
    action: id === 4 ? 'Duplicate' : id === 3 ? 'Skip' : id === 2 ? 'Rename' : 'New',
    reason: id === 3 ? 'unstable' : null
  }
}

export async function server(page: Page, initial = 0, authenticated = false) {
  const state = {
    authenticated,
    stale: false,
    stored: Array.from({ length: initial }, (_, i) => photo(i + 1)),
    folder: { ...source },
    submissions: [] as string[],
    collection: null as AlbumDetail | null,
    requests: [] as string[],
    errors: [] as string[],
    batches: [] as Batch[]
  }
  const undo = new Map<number, Capture>()
  page.on('pageerror', e => state.errors.push(e.message))
  await page.route('**/hubs/**', route => route.fulfill({ status: 503 }))
  await page.route('**/api/**', async (route: Route) => {
    const req = route.request()
    const { pathname, searchParams } = new URL(req.url())
    const path = pathname.slice(4)
    const method = req.method()
    state.requests.push(method + ' ' + path)
    const send = (json: unknown, status = 200) => route.fulfill({ status, json })
    const ok = () => route.fulfill({ status: 204 })
    const token = () => state.authenticated ? 'owner' : 'guest'
    if (method !== 'GET' && req.headers()['x-csrf-token'] !== token()) {
      state.errors.push('Missing CSRF token for ' + method + ' ' + path)
      return send({}, 403)
    }
    if (path === '/session') {
      if (method === 'POST') {
        if (req.postDataJSON().password !== 'test-password') return send({}, 401)
        state.authenticated = true
      }
      if (method === 'DELETE') {
        state.authenticated = false
        return ok()
      }
      return send({ authenticated: state.authenticated, csrfToken: token(), generatedPassword: true })
    }
    if (!state.authenticated) return send({}, 401)
    const data = state.stored
    if (path === '/sources') return send([state.folder])
    if (path === '/sources/camera/watch') {
      const { enabled, mode } = req.postDataJSON()
      state.folder = { ...state.folder, mode, watching: enabled }
      return send(state.folder)
    }
    if (path === '/sources/camera/folders') {
      const folder = searchParams.get('path') ?? ''
      return send({ path: folder, folders: folder ? [] : ['Съёмка 1'] })
    }
    if (path === '/imports/preview') return send({ token: 'preview', items: [1,2,3,4,5,6].map(planRow) })
    if (path === '/imports' && method === 'POST') {
      state.submissions.push(req.postDataJSON().requestId)
      if (state.stale) {
        state.stale = false
        return send({}, 503)
      }
      state.stored = [1, 2, 5, 6].map(photo)
      const batch: Batch = {
        id: 21, sourceId: 'camera', path: 'Съёмка 1', mode: 'Copy', state: 'Completed',
        createdAt: defaultDate + '+03:00', total: 6, done: 6, added: 4, duplicates: 1, skipped: 1,
        failed: 0, captures: 4, issues: [{ path: photo(3).name, code: 'unstable' }], version: 3
      }
      state.batches = [batch]
      return send(batch, 202)
    }
    if (path === '/imports/21') return send(state.batches[0])
    if (path === '/imports') return send(state.batches)
    if (path === '/stats') {
      const stats: Stats = {
        captures: data.length, files: data.length * 2, bytes: 12348910, duplicates: 1, pending: 0,
        failed: 0, selected: data.filter(c => c.verdict === 'Pick' || c.verdict === 'Highlight').length,
        manual: data.filter(c => c.manual).length, groups: data.some(c => c.groupId) ? 1 : 0, undated: 0,
        cameras: [{ name: 'TestCamera', count: data.length }], focalLengths: [{ name: '35', count: data.length }],
        tags: ['Зима'], backup: { configured: true, online: true, verified: 5, issues: 0, lastSnapshotAt: null, issue: null }
      }
      return send(stats)
    }
    if (path === '/settings') return send({ burstGapSeconds: 2 })
    if (path === '/captures') {
      const text = searchParams.get('search')?.toLowerCase() ?? ''
      const items = data.filter(c => c.name.toLowerCase().includes(text) &&
        (!searchParams.has('grouped') || c.groupId) &&
        (!searchParams.has('verdict') || searchParams.get('verdict') === c.verdict))
      return send({ items, next: null })
    }
    if (path.startsWith('/captures/')) {
      const id = Number(path.split('/')[2])
      const current = data.find(c => c.id === id)!
      if (path.endsWith('/decision')) {
        const decision = req.postDataJSON() as Decision
        if (decision.version !== current.version || state.stale) {
          state.stale = false
          return send({ code: 'versionConflict' }, 409)
        }
        undo.set(id, { ...current })
        Object.assign(current, decision, { version: current.version + 1, manual: true })
      }
      if (path.endsWith('/undo')) {
        Object.assign(current, undo.get(id), { version: current.version + 1 })
        undo.delete(id)
      }
      return send(detail(current, data, undo.has(id)))
    }
    if (path.startsWith('/media/')) {
      return route.fulfill({ contentType: 'image/svg+xml', body: preview(Number(path.split('/')[2])) })
    }
    if (path === '/albums' && method === 'POST') {
      state.collection = { album: { id: 1, name: req.postDataJSON().name, version: 1, count: 0, coverId: null, coverAssetId: null }, items: [] }
      return send(state.collection, 201)
    }
    if (path === '/albums') return send(state.collection ? [state.collection.album] : [])
    if (path === '/albums/1' && state.collection) {
      if (method === 'PUT') {
        const edit = req.postDataJSON() as AlbumEdit
        const items = edit.items.map(item => ({ capture: data.find(c => c.id === item.captureId)!, assetId: item.assetId }))
        const album = state.collection.album
        state.collection = { album: { ...album, version: album.version + 1, name: edit.name, count: items.length,
          coverId: edit.coverId, coverAssetId: edit.coverId }, items }
      }
      return send(state.collection)
    }
    state.errors.push('Unexpected request ' + method + ' ' + path)
    return send({}, 404)
  })
  return state
}
