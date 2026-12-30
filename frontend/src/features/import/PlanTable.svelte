<script lang="ts">
  import { ChevronLeft, ChevronRight, FileImage, FileX2, Film, Paperclip } from '@lucide/svelte'
  import type { ImportMode, PlanItem } from '../../lib/api/contracts'
  import { actionName, bytes, capturedAt, files, kindName, label, number } from '../../lib/format'
  import { isUndated, matches, summarize, type PlanFilter } from './plan'

  let { items, mode }: { items: PlanItem[]; mode: ImportMode } = $props()
  const filters: Record<PlanFilter, string> = {
    All: 'Все', New: 'Новые', Rename: 'Конфликты имён', Duplicate: 'Повторы', Skip: 'Пропуски', Undated: 'Без даты'
  }
  const names = Object.keys(filters) as PlanFilter[]
  const perPage = 50
  let page = $state(1)
  let filter = $state<PlanFilter>('All')
  let summary = $derived(summarize(items))
  let rows = $derived(items.filter(item => matches(item, filter)))
  let pages = $derived(Math.ceil(rows.length / perPage))
  let visible = $derived(rows.slice((page - 1) * perPage, page * perPage))

  function go(target: number) {
    page = target
    document.getElementById('plan-filters')?.scrollIntoView({ block: 'start' })
  }
</script>

<div class="between stats">
  <strong>{files(summary.count.All)}</strong>
  <span class="muted">{mode === 'Index' ? 'Новые файлы' : 'В архив'} · {bytes(summary.size)}</span>
</div>

<nav id="plan-filters" aria-label="Фильтр плана">
  {#each names as key (key)}
    {#if summary.count[key] || key === 'All'}
      <button class={['btn small', filter === key && 'active']} aria-pressed={filter === key}
        onclick={() => { filter = key; page = 1 }}>
        {filters[key]} <span>{number(summary.count[key])}</span>
      </button>
    {/if}
  {/each}
</nav>

{#if summary.count.All}
  <div class="table">
    <div class="head"><div>Файл</div><div>Съёмка</div><div>{mode === 'Index' ? 'Размещение' : 'Путь в архиве'}</div><div>Результат</div></div>
    {#each visible as item (item.path)}
      <div class="line">
        <div class="identity">
          {#if item.kind === 'Video'}<Film size={19} />
          {:else if item.kind === 'Xmp'}<Paperclip size={19} />
          {:else if !item.kind}<FileX2 size={19} />
          {:else}<FileImage size={19} />{/if}
          <div class="wrap"><strong>{item.path}</strong>
            <p class="quiet">{item.kind ? kindName[item.kind] + ' · ' : ''}{bytes(item.bytes)}</p>
          </div>
        </div>
        <div class="capture-date">
          <p>{capturedAt(item.captured, item.offset)}</p>
          <p class="quiet">{[item.camera, label(item.dateSource, '')].filter(Boolean).join(' · ')}</p>
        </div>
        <div class="destination">
          <p class="quiet sr-label">{mode === 'Index' ? 'Размещение' : 'Путь в архиве'}</p>
          {#if item.destination}<code>{item.destination}</code>
          {:else if item.action === 'Skip'}<span class="muted">—</span>
          {:else if mode === 'Index'}На источнике
          {:else if item.action === 'Duplicate'}В архиве
          {:else}—{/if}
        </div>
        <div class="result">
          <span class={['pill', item.action === 'New' ? 'accent' : item.action === 'Rename' ? 'warn' : 'muted']}>{actionName[item.action]}</span>
          {#if item.reason}<p class="quiet">{label(item.reason)}</p>
          {:else if isUndated(item)}<p class="quiet">Нет даты съёмки</p>{/if}
        </div>
      </div>
    {/each}
  </div>
  {#if pages > 1}
    <div class="paging row">
      <button class="icon" aria-label="Предыдущая страница" disabled={page === 1} onclick={() => go(page - 1)}><ChevronLeft size={18}/></button>
      {page} из {pages}
      <button class="icon" aria-label="Следующая страница" disabled={page === pages} onclick={() => go(page + 1)}><ChevronRight size={18}/></button>
    </div>
  {/if}
{:else}
  <p class="notice">В папке нет файлов. Проверьте другой каталог или дождитесь завершения загрузки.</p>
{/if}

<style>
  .stats { margin: 24px 0 15px; flex-wrap: wrap; }
  nav { display: flex; flex-wrap: wrap; gap: 8px; margin-bottom: 15px; scroll-margin-top: 20px; }
  nav span { opacity: .8; }
  .table { font-size: 13px; border: 1px solid var(--stroke); border-radius: 12px; overflow: hidden; }
  .line, .head { display: grid; grid-template-columns: minmax(0,1.12fr) minmax(0,1fr) minmax(0,1.35fr) minmax(126px, .7fr); gap: 16px; padding: 14px 18px; align-items: center; overflow-wrap: anywhere; }
  .head { color: var(--muted); font-size: 12px; font-weight: 700; background: var(--raised); }
  .line { border-top: 1px solid var(--stroke); background: var(--pane); }
  .line:hover { background: var(--raised); }
  .identity { display: flex; gap: 11px; align-items: center; }
  .identity :global(svg), code { color: var(--muted); }
  .sr-label { display: none; }
  .result p { margin-top: 5px; }
  .paging { margin-top: 16px; font-size: 13px; color: var(--muted); justify-content: center; gap: 16px; }
  @media (max-width: 1030px) {
    .line { grid-template-columns: minmax(0, 1fr) minmax(90px, 30%); gap: 8px; }
    .line:first-of-type, .line:nth-child(2) { border-top: 0; }
    .head { display: none; }
    .identity { grid-row: 1; grid-column: 1; }
    .result { grid-row: 1; grid-column: 2; justify-self: end; text-align: right; }
    .capture-date, .destination { grid-column: 1 / -1; }
    .capture-date { font-size: 12px; }
    .sr-label { display: block; }
  }
</style>
