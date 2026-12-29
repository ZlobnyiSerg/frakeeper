import assert from 'node:assert/strict'
import test from 'node:test'

const base = process.env.FRAKEEPER_URL ?? 'http://127.0.0.1:5180'
const get = (path) => fetch(new URL(path, base), { signal: AbortSignal.timeout(5000) })

test('the published package serves Svelte and its bundled assets', async () => {
  const page = await get('/')
  assert.equal(page.status, 200)
  const html = await page.text()
  assert.match(html, /<title>Frakeeper<\/title>/)
  const scripts = [...html.matchAll(/src="(\/assets\/[^"]+\.js)"/g)]
  assert.ok(scripts.length > 0)
  for (const [, path] of scripts) {
    const script = await get(path)
    assert.equal(script.status, 200)
    assert.match(script.headers.get('content-type'), /javascript/)
  }
})

test('the published API responds without a photo library', async () => {
  const response = await get('/api/health')
  assert.equal(response.status, 200)
  assert.deepEqual(await response.json(), { status: 'ok' })
  assert.equal((await get('/api/unknown')).status, 404)
})
