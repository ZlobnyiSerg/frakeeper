// Run only on an isolated local library as described in docs/verification.md.
import assert from 'node:assert/strict'
import { chromium } from '../../frontend/node_modules/playwright/index.mjs'

const root = new URL(process.env.FRAKEEPER_URL ?? 'http://127.0.0.1:5180')
const mode = process.argv[2]
assert.equal(root.hostname, '127.0.0.1')
assert.ok(process.env.FRAKEEPER_TEST_LIBRARY === 'isolated')
assert.ok(['import', 'resume'].includes(mode))
const browser = await chromium.launch({ channel: process.env.PLAYWRIGHT_CHANNEL ?? (process.platform === 'win32' ? 'chrome' : undefined) })
const context = await browser.newContext({ baseURL: root.href })
const http = context.request
const pause = ms => new Promise(resolve => setTimeout(resolve, ms))
let csrf
async function api(method, path, data) {
  const response = await http.fetch('/api/' + path, {
    method,
    headers: csrf ? { 'X-CSRF-Token': csrf } : {},
    data, timeout: 180_000
  })
  assert.ok(response.ok(), method + ' ' + path + ' failed ' + response.status())
  return response.status() === 204 ? undefined : response.json()
}
const get = path => api('GET', path)
const post = (path, data) => api('POST', path, data)
async function ingest(sourceId) {
  const { token } = await post('imports/preview', { sourceId, path: '', mode: 'Copy' })
  const { id } = await post('imports', { token, requestId: crypto.randomUUID() })
  const end = Date.now() + 240_000
  while (Date.now() < end) {
    const batch = await get('imports/' + id)
    if (batch.state === 'Failed') throw Error(JSON.stringify(batch.issues.map(i => i.code)))
    if (batch.state === 'Completed' && (await get('stats')).pending === 0) return batch
    await pause(500)
  }
  throw Error('Timed out waiting for batch ' + id)
}
try {
  assert.equal((await http.get('/api/captures')).status(), 401)
  csrf = (await get('session')).csrfToken
  csrf = (await post('session', { password: process.env.FRAKEEPER_TEST_PASSWORD })).csrfToken
  const previous = await get('stats')
  const sources = await get('sources')
  assert.deepEqual(sources.map(s => s.id), ['ftp', 'card'])
  if (mode === 'import') assert.equal(previous.files, 0)
  else assert.equal(previous.files, 13)
  const first = await ingest('ftp')
  const second = await ingest('card')
  assert.equal(first.added, mode === 'import' ? 11 : 0)
  assert.equal(second.added, mode === 'import' ? 2 : 0)
  const stats = await get('stats')
  assert.equal(stats.files, 13)
  assert.equal(stats.captures, 11)
  assert.equal(stats.groups, 3)
  assert.equal(stats.pending, 0)
  assert.equal(stats.failed, 0)
  assert.equal(stats.backup.verified, 13)
  const { items } = await get('captures')
  assert.ok(items.every(item => item.hasPreview))
  const ids = items.filter(c => c.leader).map(c => c.name).sort()
  assert.deepEqual(ids, ['CHART12.JPG', 'CHART21.JPG', 'CHART33.JPG'])
  const pair = items.find(c => c.name === 'PAIR.JPG')
  const detail = await get('captures/' + pair.id)
  assert.equal(detail.assets.length, 3)
  const raw = detail.assets.find(a => a.kind === 'Raw')
  const preview = await http.get('/api/media/' + raw.id + '/preview', { timeout: 60_000 })
  assert.equal(preview.status(), 200)
  assert.equal(preview.headers()['content-type'], 'image/jpeg')
  assert.ok((await preview.body()).length > 10000)
  const video = items.find(c => c.video)
  const videoPath = '/api/media/' + video.assetId + '/original'
  const videoChunk = await http.get(videoPath, { headers: { Range: 'bytes=100-199' } })
  assert.equal(videoChunk.status(), 206)
  assert.equal((await videoChunk.body()).length, 100)
  const page = await context.newPage()
  await page.goto('/#library')
  await page.getByRole('button', {name:'Открыть test.MP4'}).click({ timeout: 60_000 })
  const clip = page.locator('video')
  await clip.waitFor({ timeout: 60_000 })
  await clip.evaluate(async el => {
    el.muted = true
    await el.play()
    el.currentTime = 1.15
  })
  await page.waitForFunction(() => document.querySelector('video')?.currentTime > 1.2, undefined, {timeout: 30_000})
  if (mode === 'import') {
    await api('PUT', 'captures/' + pair.id + '/decision', { version: pair.version, stars: 4, verdict: 'Pick' })
    const { album } = await post('albums', { name: 'Proof' })
    await api('PUT', 'albums/' + album.id, {
      version: album.version, name: album.name, coverId: pair.id, items: [{captureId: pair.id, assetId: pair.assetId}]
    })
  }
  const [album] = await get('albums')
  const restored = await get('albums/' + album.id)
  assert.equal(restored.items.length, 1)
  assert.equal(restored.items[0].capture.stars, 4)
  assert.equal(restored.album.coverId, pair.id)
  await page.goto('/#albums/' + album.id)
  await page.reload()
  await page.getByRole('heading', { name: 'Proof' }).waitFor({ timeout: 60_000 })
  await page.waitForFunction(() => [...document.querySelectorAll('article img')].some(el => el.complete && el.naturalWidth))
  console.log(mode, JSON.stringify({captures:stats.captures, files:stats.files, verified:stats.backup.verified,
    added:first.added + second.added, duplicates:stats.duplicates, groups:stats.groups, album:restored.album.count, playback:true}))
} finally {
  await browser.close()
}
