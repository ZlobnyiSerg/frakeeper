import assert from 'node:assert/strict'
import { mkdir } from 'node:fs/promises'
import { chromium } from '../../frontend/node_modules/playwright/index.mjs'

// Opt-in only. This test imports files and edits the catalogue of a fresh local fixture library.
const base = new URL(process.env.FRAKEEPER_URL ?? 'http://127.0.0.1:15183')
const secret = process.env.FRAKEEPER_TEST_PASSWORD
assert.equal(base.hostname, '127.0.0.1')
assert.ok(secret && process.env.FRAKEEPER_TEST_LIBRARY === 'isolated')
const out = process.env.FRAKEEPER_SCREENSHOTS
if (out) await mkdir(out, { recursive: true })
const browser = await chromium.launch({ channel: process.env.PLAYWRIGHT_CHANNEL ?? (process.platform === 'win32' ? 'chrome' : undefined) })
const context = await browser.newContext({
  baseURL: base.href,
  locale: 'ru-RU',
  timezoneId: 'America/Los_Angeles',
  viewport: { width: 1440, height: 900 }
})
const page = await context.newPage()
page.setDefaultTimeout(12_000)
const diagnostics = []
const failures = []
let progressEvents = 0
page.on('pageerror', err => diagnostics.push(err.name))
page.on('response', res => {
  const url = new URL(res.url())
  if (res.status() >= 400) failures.push([url.pathname, res.status()])
})
page.on('websocket', ws => ws.on('framereceived', ({payload}) => {
  if (String(payload).includes('progress')) progressEvents++
}))
const button = name => page.getByRole('button', { name, exact: true })
const snap = async name => {
  await page.evaluate(() => document.fonts.ready)
  const overflow = await page.evaluate(() => document.documentElement.scrollWidth - innerWidth)
  assert.ok(overflow <= 1, name + ' overflow')
  if (out) await page.screenshot({path: out + '/' + name + '.png'})
}
const read = async path => {
  const result = await context.request.get('/api/' + path)
  assert.equal(result.status(), 200, path)
  return result.json()
}
const until = async check => {
  const end = Date.now() + 60_000
  while (!(await check())) {
    if (Date.now() > end) throw new Error('Timed out waiting for the local catalogue')
    await new Promise(resolve => setTimeout(resolve, 200))
  }
}
try {
  await page.goto('/')
  const password = page.getByLabel('Пароль владельца')
  await password.waitFor()
  await snap('login')
  await password.fill(secret)
  await button('Открыть архив').click()
  await page.getByText('Добавьте первую съёмку').waitFor()
  assert.equal((await read('stats')).captures, 0)
  await snap('empty')
  await page.getByRole('main').getByRole('link', {name:'Импортировать'}).click()
  await button('Показать план импорта').click()
  await button('Начать импорт').waitFor()
  await snap('preview')
  await button('Начать импорт').click()
  const show = page.getByRole('link', {name:'Показать кадры'})
  await show.waitFor()
  await until(async () => {
    const stats = await read('stats')
    return stats.pending === 0 && stats.captures === 13
  })
  const stats = await read('stats')
  assert.equal(stats.failed, 0)
  assert.equal(stats.duplicates, 1)
  assert.equal(stats.groups, 3)
  await snap('history')
  await show.click()
  await until(async () => await page.getByRole('article').count() === 13)
  await page.mouse.wheel(0, 1000)
  await page.mouse.wheel(0, -1000)
  await page.waitForFunction(() => [...document.querySelectorAll('article img')].filter(i => i.complete && i.naturalWidth).length >= 6)
  await snap('grid')
  for (const id of ['11','12']) await button('Отметить CHART' + id + '.JPG').click()
  await button('Сравнить').click()
  await page.getByRole('dialog').waitFor()
  await button('Увеличить').click()
  await button('Оценка 4').click()
  await until(async () => (await button('Оценка 4').getAttribute('aria-pressed')) === 'true')
  await page.getByText('Сохранение…').waitFor({state:'hidden'})
  await snap('compare')
  await button('Отменить').click()
  await until(async () => (await button('Оценка 4').getAttribute('aria-pressed')) === 'false')
  // The other side of a comparison refreshes after the updated rating appears.
  await until(() => button('Закрыть просмотр').isEnabled())
  await page.keyboard.press('Escape')
  await page.getByRole('dialog').waitFor({state:'hidden'})
  for (const id of ['11','12']) await button('Отметить CHART' + id + '.JPG').click()
  await button('В альбом').click()
  await page.getByLabel('Название нового альбома').fill('Отбор')
  await button('Создать и добавить').click()
  await page.getByRole('link', {name:'Открыть',exact:true}).click()
  await page.getByRole('heading', {name:'Отбор'}).waitFor()
  const albums = await read('albums')
  const album = await read('albums/' + albums[0].id)
  assert.equal(album.items.length, 2)
  const second = album.items[1].capture
  await button('Переместить раньше · ' + second.name).click()
  await until(async () => (await read('albums/' + album.album.id)).items[0].capture.id === second.id)
  await snap('album')
  await page.setViewportSize({width:390,height:844})
  await page.reload()
  await page.getByRole('heading', {name:'Отбор'}).waitFor()
  await page.waitForFunction(() => [...document.querySelectorAll('article img')].some(i => i.complete && i.naturalWidth))
  await snap('album-mobile')
  await page.setViewportSize({width:1440,height:900})
  // Start the card while connected, then close the tab. Return to the persisted batch
  // with the hub unavailable so the UI must obtain current progress over HTTP.
  await page.goto('/#import/card')
  await page.reload()
  assert.equal(await page.getByRole('main').getByRole('combobox').inputValue(), 'card')
  await button('Показать план импорта').click()
  await button('Начать импорт').click()
  await show.waitFor()
  const resumeUrl = page.url()
  await context.setOffline(true)
  await page.close()
  await context.setOffline(false)
  const reconnected = await context.newPage()
  await reconnected.route('**/hubs/progress/negotiate*', route => route.abort())
  reconnected.on('pageerror', err => diagnostics.push(err.name))
  await reconnected.goto(resumeUrl)
  await until(async () => {
    const current = await read('stats')
    return current.pending === 0 && current.files === 21
  })
  await reconnected.getByRole('link', {name:'Показать кадры'}).click()
  await until(async () => await reconnected.getByRole('article').count() === 7)
  const paired = (await read('captures?search=PAIR')).items
  assert.equal(paired.length, 1)
  assert.deepEqual(paired[0].kinds, ['Jpeg', 'Raw', 'Xmp'])
  await reconnected.getByRole('button', {name:'Выйти из архива'}).click()
  await reconnected.getByLabel('Пароль владельца').waitFor()
  assert.equal((await context.request.get('/api/albums')).status(), 401)
  assert.equal(diagnostics.length, 0)
  assert.deepEqual(failures, [])
  assert.ok(progressEvents > 0, 'No authenticated progress events observed')
  console.log('Verified login, preview, import, progress, thumbnails, comparison, undo, albums, mobile reload, late RAW, HTTP recovery and logout.')
} catch (error) {
  console.error(JSON.stringify({route: new URL(page.url()).hash, failures, diagnostics, progressEvents}))
  if (out) await context.pages().at(-1)?.screenshot({path: out + '/error.png'})
  throw error
} finally {
  await browser.close()
}
