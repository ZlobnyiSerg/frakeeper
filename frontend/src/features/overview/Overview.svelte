<script lang="ts">
  import { onMount } from 'svelte'
  import { Camera, CircleAlert, CopyCheck, DatabaseBackup, Focus, Gauge, HardDrive, LoaderCircle, RefreshCw, ShieldCheck } from '@lucide/svelte'
  import { bytes, failure, label, number, percent, timestamp } from '../../lib/format'
  import { getWorkspace } from '../../lib/workspace.svelte'

  const model = getWorkspace()
  let stats = $derived(model.stats)
  let backup = $derived(stats?.backup)
  let gap = $state(1)
  let previous = $state<number | null>(null)
  let settingsError = $state('')
  let busy = $state<'settings' | 'snapshot' | 'verify' | ''>('')
  let refreshTimer: ReturnType<typeof setTimeout>

  async function settings(save = false) {
    if (busy) return
    busy = 'settings'
    settingsError = ''
    try {
      const current = save ? await model.client.updateSettings(gap) : await model.client.settings()
      gap = current.burstGapSeconds
      previous = gap
      if (save) model.notify('Интервал для серий сохранён')
    } catch (reason) {
      settingsError = failure(reason)
    } finally { busy = '' }
  }

  async function maintain(action: 'verify' | 'snapshot') {
    if (busy) return
    busy = action
    try {
      await model.client[action]()
      model.notify(action === 'verify' ? 'Проверка добавлена в очередь' : 'Создание снимка каталога добавлено в очередь')
      clearTimeout(refreshTimer)
      refreshTimer = setTimeout(() => model.refresh(), 1500)
    } catch (reason) {
      model.report(reason)
    } finally { busy = '' }
  }

  onMount(() => {
    void settings()
    return () => clearTimeout(refreshTimer)
  })
</script>

{#snippet histogram(data: { name: string; count: number }[], unit: string)}
  {const rows = $derived(data.toSorted((a, b) => b.count - a.count))}
  <ul>
    {#each rows as row (row.name)}
      <li><div class="between"><strong class="wrap">{row.name}{unit}</strong><span>{number(row.count)}</span></div>
        <span class="meter"><i style:width={percent(row.count, rows[0].count) + '%'}></i></span>
      </li>
    {:else}<li class="muted">Данные появятся после импорта файлов с EXIF.</li>{/each}
  </ul>
{/snippet}

<div class="view">
  <div class="view-head">
    <h1>Сводка</h1>
    <button class="btn" onclick={() => model.refresh()}><RefreshCw size={15}/>Обновить</button>
  </div>
  {#if stats && backup}
    <div class="layout">
      <section class="summary panel">
        <h2 class="sr">Архив</h2>
        <dl>
          <div><dt>Кадров</dt><dd>{number(stats.captures)}</dd></div>
          <div><dt>Файлов</dt><dd>{number(stats.files)}</dd></div>
          <div><dt>Объём файлов</dt><dd>{bytes(stats.bytes)}</dd></div>
          <div><dt>Повторов</dt><dd>{number(stats.duplicates)}</dd></div>
        </dl>
        <div class="totals">
          <span>В очереди <strong>{number(stats.pending)}</strong></span>
          <span>Ошибок <strong class={stats.failed ? 'bad' : ''}>{number(stats.failed)}</strong></span>
          <span>Серий <strong>{number(stats.groups)}</strong></span>
          <span>Без даты <strong>{number(stats.undated)}</strong></span>
        </div>
      </section>

      <section class="panel">
        <h2 class="row"><CopyCheck size={19} class="accent"/>Отбор</h2>
        <div class="rates">
          {#each [{ name: 'Отобрано и отмечено лучшими', count: stats.selected }, { name: 'С ручным решением', count: stats.manual }] as rate (rate.name)}
            <div class="rate">
              <strong class="pct">{percent(rate.count, stats.captures)}%</strong>
              <p>{rate.name}</p>
              <p class="quiet">{number(rate.count)} из {number(stats.captures)}</p>
            </div>
          {/each}
        </div>
      </section>

      <section class="panel stack">
        <h2 class="row"><HardDrive size={19} class="muted"/>Резервная копия</h2>
        {#if backup.configured}
          <div class="between">
            <span class={['pill', backup.online ? 'accent' : 'warn']}>{backup.online ? 'Носитель подключён' : 'Носитель отключён'}</span>
            <span class={backup.issues > 0 ? 'warn' : 'muted'}>Проблем · {number(backup.issues)}</span>
          </div>
          <dl class="backup">
            <div><dt>Проверено файлов</dt><dd>{number(backup.verified)}</dd></div>
            <div><dt>Последний снимок каталога</dt><dd>{timestamp(backup.lastSnapshotAt)}</dd></div>
          </dl>
          {#if backup.issue}<div class="notice warn"><CircleAlert size={18}/>{label(backup.issue)}</div>{/if}
          <div class="actions">
            <button class="btn small" disabled={!!busy || !backup.online} onclick={() => maintain('verify')}>
              {#if busy === 'verify'}<LoaderCircle class="spin" size={15}/>{:else}<ShieldCheck size={15}/>{/if}Проверить копии
            </button>
            <button class="btn small" disabled={!!busy || !backup.online} onclick={() => maintain('snapshot')}>
              {#if busy === 'snapshot'}<LoaderCircle class="spin" size={15}/>{:else}<DatabaseBackup size={15}/>{/if}Создать снимок
            </button>
          </div>
        {:else}
          <p class="muted">Резервирование не настроено. Укажите отдельный носитель в конфигурации сервера, чтобы сохранять вторые копии оригиналов и снимки каталога.</p>
        {/if}
      </section>

      <section class="panel">
        <h2 class="row"><Camera size={19} class="muted"/>Камеры</h2>
        {@render histogram(stats.cameras, '')}
      </section>
      <section class="panel">
        <h2 class="row"><Focus size={19} class="muted"/>Фокусные расстояния</h2>
        {@render histogram(stats.focalLengths, ' мм')}
      </section>
      <section class="panel stack tuning">
        <h2 class="row"><Gauge size={19} class="muted"/>Поиск серий</h2>
        {#if previous !== null}
          <label for="interval">Максимальный интервал между соседними кадрами</label>
          <div class="row interval">
            <input id="interval" type="range" min="0.1" max="10" step=".1" bind:value={gap} disabled={busy !== ''}/>
            <output for="interval">{number(gap)} с</output>
            <button class="btn small" disabled={previous === gap || !!busy} onclick={() => settings(true)}>Сохранить</button>
          </div>
        {:else if !settingsError}
          <p class="muted">Загрузка настроек…</p>
        {/if}
        {#if settingsError}
          <div class="notice bad" role="alert">{settingsError}<button class="link" onclick={() => settings()}>Обновить</button></div>
        {/if}
      </section>
    </div>
  {/if}
</div>

<style>
  .layout { max-width: 1160px; display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 18px; font-size: 13px; }
  .summary, .tuning { grid-column: 1 / -1; }
  dl { display: grid; grid-template-columns: repeat(4, 1fr); gap: 14px; }
  .summary dl { margin-bottom: 20px; }
  dt { color: var(--muted); font-size: 12px; }
  dd { margin-top: 6px; font-size: clamp(20px, 2.3vw, 34px); font-weight: 720; line-height: 1.15; letter-spacing: -.03em; overflow-wrap: anywhere; }
  .backup, .rates { display: grid; gap: 16px; grid-template-columns: repeat(2, minmax(0,1fr)); }
  .backup dd { font-size: 15px; }
  .totals { display: flex; flex-wrap: wrap; gap: 14px 28px; padding-top: 16px; border-top: 1px solid var(--stroke); color: var(--muted); font-size: 12px; }
  .totals strong { color: var(--text); margin-left: 6px; }
  .totals .bad { color: var(--danger); }
  .rates { margin-top: 20px; }
  .pct { font-size: clamp(24px, 2.6vw, 39px); letter-spacing: -.04em; font-weight: 710; }
  .rate p { margin-top: 4px; }
  ul { margin: 20px 0 0; padding: 0; max-height: 255px; list-style: none; overflow-y: auto; scrollbar-width: thin; }
  li { margin-right: 8px; }
  li + li { margin-top: 15px; }
  .meter, .meter i { display: block; height: 5px; background: var(--stroke); border-radius: 12px; }
  .meter { margin-top: 6px; }
  .meter i { background: var(--accent); min-width: 2px; opacity: .84; }
  .interval { gap: 16px; flex-wrap: wrap; }
  .interval input { flex: 1; min-width: 95px; max-width: 420px; }
  output { min-width: 45px; font-weight: 750; }
  @media (max-width: 970px) { .layout { grid-template-columns: 1fr; } }
  @media (max-width: 580px) { dl { grid-template-columns: repeat(2, 1fr); } .totals { gap: 12px; } }
</style>
